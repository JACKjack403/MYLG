using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCLive
{
    // Only the offscreen portrait camera may skip work. The display camera
    // still presents every frame, and tracking and springs run at full rate.
    internal sealed class IdleRedraw
    {
        readonly Camera camera;
        readonly int height;
        float drawnAt=float.NegativeInfinity, breath;
        Vector3 angles;
        Vector2 gaze;

        public IdleRedraw(Camera camera,int height)
        {
            this.camera=camera;
            this.height=height;
        }

        public void Update(float faceAge,Vector3 pose,PortraitExpression expression,PortraitMotion motion)
        {
            // A real packet immediately restores drawing, including during
            // the release and return-to-idle transitions.
            if (faceAge<3 || expression.IdleBlinkActive)
            {
                drawnAt=float.NegativeInfinity;
                if (!camera.enabled) camera.enabled=true;
                return;
            }
            // Compare with the last drawn pose, never with the last tick.
            // Estimate subpixel motion using the rig's head radius and eye travel.
            float tolerance=.35f*(2*camera.orthographicSize/height);
            float now=Time.unscaledTime;
            bool redraw=now-drawnAt>=.125f || !camera.targetTexture.IsCreated() ||
                Mathf.Abs(expression.Breath-breath)>tolerance ||
                (pose-angles).magnitude*(.18f*Mathf.Deg2Rad)>tolerance ||
                (expression.Eyes-gaze).magnitude*.006f>tolerance ||
                motion.HairMoved(tolerance);
            if (redraw)
            {
                drawnAt=now;
                angles=pose;
                breath=expression.Breath;
                gaze=expression.Eyes;
                motion.RememberHair();
            }
            if (camera.enabled!=redraw) camera.enabled=redraw;
        }
    }

    // One production camera feeds both the window and deterministic reviews.
    [RequireComponent(typeof(Camera))]
    public sealed class PortraitOutput : MonoBehaviour
    {
        static PortraitOutput active;
        static readonly int Window = Shader.PropertyToID("_Window");
        RenderTexture portrait, reviewTarget;
        Camera source, display;
        CommandBuffer present, review;
        Material material;
        int windowWidth, windowHeight;
        float nearClip, farClip;

        public static void Attach(Camera source, PerformanceMode mode, bool compact)
        {
            int height=mode.Height;
            int width=mode.PortraitWidth*2;
            // The built-in portrait is centred at z=0, viewed from z=-2.
            // With a 74 cm depth range D16 resolves about 11 microns. Keep
            // the full range for custom cameras and the offline stage export.
            bool shallow=compact && source.orthographic &&
                Mathf.Approximately(source.transform.position.z,-2f) &&
                source.transform.forward.z>.999f &&
                Mathf.Approximately(source.nearClipPlane,.001f) &&
                Mathf.Approximately(source.farClipPlane,5f);
            var target=new RenderTexture(width,height*2,shallow ? 16 : 24,RenderTextureFormat.ARGB32)
            {
                name="Portrait detail",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
            };
            if (!target.Create()) { Destroy(target); return; }
            var display=new GameObject("Portrait Resolve").AddComponent<Camera>();
            display.depth=source.depth+1;
            display.cullingMask=display.eventMask=0;
            display.useOcclusionCulling=false;
            if (compact)
            {
                // The avatar stage has no input colliders or baked occluders.
                source.eventMask=0;
                source.useOcclusionCulling=false;
            }
            display.clearFlags=CameraClearFlags.Nothing;
            display.allowHDR=display.allowMSAA=false;
            var resolve=display.gameObject.AddComponent<PortraitOutput>();
            resolve.source=source;
            resolve.nearClip=source.nearClipPlane;
            resolve.farClip=source.farClipPlane;
            if (shallow)
            {
                source.nearClipPlane=1.63f;
                source.farClipPlane=2.37f;
            }
            resolve.display=display;
            resolve.portrait=target;
            source.targetTexture=target;
            source.aspect=(float)width/target.height;
            active=resolve;

            var api=SystemInfo.graphicsDeviceType;
            if ((api==GraphicsDeviceType.Direct3D11 || api==GraphicsDeviceType.Direct3D12)
                && QualitySettings.activeColorSpace==ColorSpace.Gamma
                && Array.IndexOf(Environment.GetCommandLineArgs(),"--full-resolve")<0)
            {
                var shader=Resources.Load<Shader>("MYLGResolve");
                if (shader && shader.isSupported)
                    resolve.material=new Material(shader) { mainTexture=target };
            }
            resolve.present=new CommandBuffer { name="MYLG portrait resolve" };
            display.AddCommandBuffer(CameraEvent.AfterEverything,resolve.present);
            Debug.Log($"MYLG 1.4.8 portrait={width}x{target.height} resolve={(resolve.material ? "center" : "full")} depth={target.depth}");
            if (Array.IndexOf(Environment.GetCommandLineArgs(),"--verify-window")>=0)
                resolve.StartCoroutine(resolve.VerifyWindow());
        }

        // Explicit validation runs only. Read the actual back buffer before
        // Present and compare it to 1.2's full-screen Blit of this same pose.
        System.Collections.IEnumerator VerifyWindow()
        {
            var wait=new WaitForEndOfFrame();
            for(int i=0;i<3;i++)
            {
                for(int j=0;j<40;j++) yield return wait;
                int w=Screen.width,h=Screen.height;
                var actual=new Texture2D(w,h,TextureFormat.RGB24,false);
                var expected=new Texture2D(w,h,TextureFormat.RGB24,false);
                var args=Environment.GetCommandLineArgs();
                var mode=PerformanceMode.FromArgs(args);
                if(w!=mode.WindowWidth(args) || h!=mode.Height)
                {
                    Debug.LogError($"Window size mismatch {w}x{h}");
                    Application.Quit(1);
                    yield break;
                }
                // Compare narrow output to a centered crop of the standard 16:9 frame.
                int full=mode.Width;
                var rt=RenderTexture.GetTemporary(full,h,0,RenderTextureFormat.ARGB32);
                var prev=RenderTexture.active;
                try
                {
                    RenderTexture.active=null;
                    actual.ReadPixels(new Rect(0,0,w,h),0,0,false);
                    float ratio=(float)full/h*portrait.height/portrait.width;
                    Graphics.Blit(portrait,rt,new Vector2(ratio,1),new Vector2((1-ratio)*.5f,0));
                    RenderTexture.active=rt;
                    expected.ReadPixels(new Rect((full-w)/2,0,w,h),0,0,false);
                    byte[] a=actual.GetRawTextureData(), b=expected.GetRawTextureData();
                    int changed=0;
                    for(int k=0;k<a.Length;k++) if(a[k]!=b[k]) changed++;
                    var center=actual.GetPixel(w/2,h/2);
                    Debug.Log($"MYLG window check {w}x{h} changedBytes={changed} center={center}");
                    if (changed!=0 || center.r<.2f || center.b<.1f)
                    {
                        int inverted=0;
                        for (int y=0;y<h;y++)
                            for(int x=0;x<3*w;x++)
                                if (a[3*w*y+x]!=b[3*w*(h-1-y)+x]) inverted++;
                        Debug.LogError($"Back buffer mismatch, flipped delta={inverted}, reference center={expected.GetPixel(w/2,h/2)}");
                        Application.Quit(1);
                        yield break;
                    }
                }
                finally
                {
                    RenderTexture.active=prev;
                    RenderTexture.ReleaseTemporary(rt);
                    Destroy(actual);
                    Destroy(expected);
                }
            }
            Application.Quit();
        }

        void Record(CommandBuffer cmd,RenderTargetIdentifier target,int width,int height,bool screen=false)
        {
            cmd.Clear();
            int center=portrait.width/2;
            if (!material || height*2!=portrait.height || width<center || ((width-center)&1)!=0)
            {
                float scale=(float)width/height*portrait.height/portrait.width;
                cmd.Blit(portrait,target,new Vector2(scale,1),new Vector2((1-scale)*.5f,0));
                return;
            }
            int left=(width-center)/2;
            cmd.SetRenderTarget(target);
            // Pass 0 overwrites every pixel when there are no margins.
            if (left!=0) cmd.ClearRenderTarget(false,true,Color.green);
            var parameters=new MaterialPropertyBlock();
            parameters.SetVector(Window,new Vector4(width,height,left,center));
            // On D3D a procedural triangle bypasses Unity's target-dependent
            // projection flip. Keep screen and texture resolves aligned.
            parameters.SetFloat("_ScreenTarget",screen ? 1 : 0);
            if (left!=0) cmd.SetViewport(new Rect(left,0,center,height));
            cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,parameters);
            if (left==0) return;
            cmd.SetViewport(new Rect(0,0,width,height));
            // Keep Clamp even when extreme movement or a custom background
            // touches either edge. The common green rows emit no fragments.
            cmd.DrawProcedural(Matrix4x4.identity,material,1,MeshTopology.Triangles,12*height,1,parameters);
        }

        void OnPreCull()
        {
            int width=display.pixelWidth,height=display.pixelHeight;
            if (width<=0 || height<=0 || (width==windowWidth && height==windowHeight)) return;
            Record(present,BuiltinRenderTextureType.CameraTarget,width,height,!display.targetTexture);
            windowWidth=width;
            windowHeight=height;
        }

        internal static void Resolve(RenderTexture src,RenderTexture output)
        {
            if (!active || active.portrait!=src)
            {
                float scale=(float)output.width/output.height*src.height/src.width;
                Graphics.Blit(src,output,new Vector2(scale,1),new Vector2((1-scale)*.5f,0));
                return;
            }
            if (active.review==null) active.review=new CommandBuffer { name="MYLG offscreen resolve" };
            if (active.reviewTarget!=output)
            {
                active.reviewTarget=output;
                active.Record(active.review,output,output.width,output.height);
            }
            Graphics.ExecuteCommandBuffer(active.review);
        }

        void OnDestroy()
        {
            if (active==this) active=null;
            if (display && present!=null) display.RemoveCommandBuffer(CameraEvent.AfterEverything,present);
            present?.Release();
            review?.Release();
            if (material) Destroy(material);
            if (source)
            {
                source.targetTexture=null;
                source.ResetAspect();
                source.nearClipPlane=nearClip;
                source.farClipPlane=farClip;
            }
            if (portrait) { portrait.Release(); Destroy(portrait); }
        }
    }
}
