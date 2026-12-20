using System;
using System.Net.Sockets;
using UnityEngine;

namespace OCLive
{
    // One instance in a dedicated standalone capture scene.
    public sealed class EcoAvatar : MonoBehaviour
    {
        public Transform avatar, head;
        public Camera output;
        public Vector3 rotationGain = new Vector3(1, 1, 1);
        [Range(0,1.4f)] public float bodyFollow = 1f;
        public bool swapBlinks;
        public Color background = Color.green;

        readonly float[] offline=new float[13], testSignals=new float[7];
        FaceRig faceRig;
        GarmentMotion garment;
        bool studioReview, lean, shadow, glints;
        Vector2 displacement;
        EcoReceiver receiver;
        PortraitLighting lighting;
        PortraitMotion motion;
        PortraitExpression expression;
        IdleRedraw idleRedraw;
        PortraitCrop crop;
        PortraitReview review;
        bool expressionReview;
        bool stageReview;
        float stageRise;
        float[] mouthSamples;
        bool motionReview;
        UpperBodyFollow body;
        ExtremeFraming framing;
        FramingReview framingReview;
        bool benchmark;
        bool profileTest;
        bool snapshot;
        bool lightingReview;
        static readonly Vector3[] ReviewAngles = {
            Vector3.zero, new Vector3(18,0,0), new Vector3(-18,0,0),
            new Vector3(0,0,17), new Vector3(0,23,0), new Vector3(0,-23,-12)
        };
        int sampledFrames;
        float sampledAt;

        void Start()
        {
            var args = Environment.GetCommandLineArgs();
            var mode = PerformanceMode.FromArgs(args);
            bool original=Array.IndexOf(args,"--original-render")>=0;
            profileTest = !Application.isEditor && Array.IndexOf(args, "--profile-test") >= 0;
            benchmark = profileTest || (!Application.isEditor && Array.IndexOf(args, "--test") >= 0);
            snapshot = !Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(), "--snapshot") >= 0;
            lightingReview = !Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(), "--lighting-review") >= 0;
            motionReview = !Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(), "--motion-review") >= 0;
            expressionReview = !Application.isEditor && Array.IndexOf(args,"--expression-review") >= 0;
            stageReview = !Application.isEditor && Array.IndexOf(args,"--stage-review") >= 0;
            if (stageReview) expressionReview=true;
            studioReview=!Application.isEditor && Array.IndexOf(args,"--studio-review")>=0;
            if (studioReview)
            {
                expressionReview=true;
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Application.dataPath,"Studio"));
            }
            int mouthArg=Array.IndexOf(args,"--mouth-review");
            if (!Application.isEditor && mouthArg>=0 && mouthArg+1<args.Length)
            {
                // Explicit, normalized mouth weights for paired offline renders.
                mouthSamples=Array.ConvertAll(args[mouthArg+1].Split(','),
                    x=>Mathf.Clamp01(float.Parse(x,System.Globalization.CultureInfo.InvariantCulture)));
                expressionReview=true;
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Application.dataPath,"Mouth"));
            }
            if (!Application.isEditor)
            {
                int width=mode.WindowWidth(args);
                Screen.SetResolution(width, mode.Height, FullScreenMode.Windowed);
                Application.runInBackground = true;
                QualitySettings.vSyncCount = 0;
                // Bound outstanding work when a busy foreground renderer stalls Present.
                if (!original && SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
                    QualitySettings.maxQueuedFrames=1;
                Application.targetFrameRate = mode.OutputFps(args);
                Debug.Log($"OC mode={mode.Id} size={width}x{mode.Height} target={Application.targetFrameRate}");
                QualitySettings.shadows = ShadowQuality.Disable;
                QualitySettings.antiAliasing = 0;
            }
            output.clearFlags = CameraClearFlags.SolidColor;
            output.backgroundColor = lightingReview || motionReview || expressionReview ? new Color(.35f,.415f,.52f) : background;
            if (stageReview) output.backgroundColor=Color.clear;
            output.allowHDR = output.allowMSAA = false;
            if (!Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(),"--native-540") < 0)
                PortraitOutput.Attach(output, mode, !original && !stageReview);
            if (!avatar) return;
            if (mode==PerformanceMode.Extreme) framing=new ExtremeFraming(output,avatar);
            if (framing!=null && Array.IndexOf(args,"--framing-review")>=0)
            {
                framingReview=new FramingReview(avatar,output,mode.OutputFps(args));
                expressionReview=true;
                output.backgroundColor=new Color(.35f,.415f,.52f);
            }
            if (!head)
                foreach (var bone in avatar.GetComponentsInChildren<Transform>(true))
                    if (bone.name == "頭" || bone.name == "Head") { head = bone; break; }
            if (head) body = new UpperBodyFollow(avatar,head,motionReview);
            else Debug.LogWarning("MYLG: 未找到頭骨，请手动指定 Head。");
            Renderer face = null, neck = null, jaw = null;
            var renderers=avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var r in renderers)
            {
                if (!r.sharedMesh) continue;
                if (!Application.isEditor && !original)
                {
                    // The unlit portrait shaders have no motion or probe passes.
                    r.skinnedMotionVectors=false;
                    r.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
                    r.lightProbeUsage=UnityEngine.Rendering.LightProbeUsage.Off;
                    r.reflectionProbeUsage=UnityEngine.Rendering.ReflectionProbeUsage.Off;
                }
                if (r.name.Contains("肩颈与锁骨")) neck = r;
                if (r.name.StartsWith("01 • 面部")) face = r;
                if (r.name.StartsWith("03 • 耳与")) jaw = r;
                // The portrait camera cannot see the original hands or cuffs.
                if (output.orthographicSize<=.256f && output.transform.position.y>=.388f &&
                    (r.name.StartsWith("04 • 双手") || r.name.StartsWith("07  袖口") || r.name.StartsWith("袖口收边")))
                    r.enabled=false;
            }
            if (!Application.isEditor && !original && !stageReview && Array.IndexOf(args,"--full-geometry")<0)
                crop=PortraitCrop.Create(output,renderers,mode==PerformanceMode.Extreme);
            if (head && neck && face)
                lighting = new PortraitLighting(avatar, head, neck, face, jaw, body);
            else Debug.LogError("MYLG: 未找到头部或肩颈网格，无法更新下颌光影。");
            bool Enabled(string flag) => Array.IndexOf(args,"--no-"+flag)<0;
            if (head)
            {
                bool live = !motionReview && !lightingReview && !snapshot && mouthSamples==null;
                lean=Enabled("lean");
                shadow=Enabled("fringe-shadow");
                glints=Enabled("eyes");
                faceRig=new FaceRig((SkinnedMeshRenderer)face,Enabled("visemes"),Enabled("brows"),Enabled("micro"),glints);
                if (Enabled("cloth")) garment=new GarmentMotion(avatar,studioReview);
                motion=new PortraitMotion(avatar,head,body,Enabled("upper-hair"),live && Enabled("wind"),motionReview);
                expression = new PortraitExpression(head, live && Enabled("breath"),
                    live && Enabled("idle"), Enabled("gaze"), expressionReview);
            }
            if (expressionReview || motionReview || lightingReview || snapshot)
                review = new PortraitReview(avatar,head,output,motionReview,mode,stageReview);
            if (expressionReview) return;
            if (motionReview)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(Application.dataPath,"Motion"));
                return;
            }
            if (lightingReview) return;
            if (!Application.isEditor && !original && !snapshot && output.targetTexture &&
                Array.IndexOf(args,"--always-render")<0 && Array.IndexOf(args,"--draw-test")<0)
                idleRedraw=new IdleRedraw(output, mode.Height);

            if (benchmark)
            {
                sampledAt = Time.realtimeSinceStartup;
                Debug.Log($"OC test: head={head}, channels={faceRig.Count}, GPU={SystemInfo.graphicsDeviceName}");
            }
            try
            {
                receiver = new EcoReceiver(39540,Array.IndexOf(args,"--capture-feedback") >= 0);
            }
            catch (SocketException e)
            {
                Debug.LogError("MYLG 面捕端口不可用: " + e.Message);
            }
        }

        void LateUpdate()
        {
            if (motionReview)
            {
                int frame=Time.frameCount-20;
                if (frame>0 && frame<=330) review.Capture("Motion",frame-1);
                if (frame>=340) { Application.Quit(); return; }
                if (frame<0 || frame>=330) return;
                RotateHead(MotionReviewPose(frame));
                review.CheckHair(frame);
                var a=body.Angles;
                Debug.Log($"OC body {frame} pitch={a.x:F3} yaw={a.y:F3} roll={a.z:F3} headError={body.HeadError:F3}");
                Debug.Log($"OC dynamics {frame} gap={motion.Gap*1000:F4} swing={motion.Swing:F3} fringe={motion.Fringe*1000:F3} ends={motion.Ends*1000:F3} contact={motion.Correction*1000:F3}");
                return;
            }
            if (expressionReview)
            {
                int frame=Time.frameCount-20;
                if (stageReview)
                {
                    // Offline only. Sample the rig after skinning settles, with a fixed camera.
                    int key=Mathf.Max(0,frame/8);
                    if (key>14) { Application.Quit(); return; }
                    stageRise=key<=10 ? Mathf.Lerp(-.0016f,.0016f,key*.1f) : -.0016f;
                    testSignals[3]=testSignals[4]=Mathf.Max(0,key-10)*.25f;
                    Animate(testSignals,Vector2.zero,0,1f/30);
                    if (frame>=0 && frame%8==7) review.Save("Stage-"+key+".png");
                    return;
                }
                if (framingReview!=null)
                {
                    if (frame>0 && frame<=framingReview.Count) framingReview.Save(review,frame-1);
                    if (frame>=framingReview.Count) { Application.Quit(); return; }
                    if (frame<0) return;
                    var angles=framingReview.Pose(frame,out displacement);
                    RotateHead(angles);
                    framingReview.Check(frame);
                    return;
                }
                if (studioReview)
                {
                    if (frame>0 && frame<=PortraitReview.StudioCount) review.Capture("Studio",frame-1);
                    if (frame>=PortraitReview.StudioCount) { Application.Quit(); return; }
                    if (frame<0) return;
                    review.Studio(frame,testSignals,offline,out var gaze);
                    Animate(testSignals,gaze,0,1f/30);
                    var values=Array.ConvertAll(faceRig.Weight,v=>v.ToString("F4",System.Globalization.CultureInfo.InvariantCulture));
                    Debug.Log($"MYLG studio {frame} {string.Join(",",values)} {body.Lean.x:F4},{body.Lean.y:F4},{motion.Breeze*1000:F4},{(garment?.Travel ?? 0)*1000:F4},{motion.Shadow.x*1000:F4}");
                    return;
                }
                if (mouthSamples!=null)
                {
                    if (frame>0 && frame<=mouthSamples.Length) review.Capture("Mouth",frame-1);
                    if (frame>=mouthSamples.Length) { Application.Quit(); return; }
                    if (frame>=0) Animate(new float[] {0,0,0,0,0,mouthSamples[frame],0},Vector2.zero,0,1f/30);
                    return;
                }
                if (frame>0 && frame<=PortraitReview.Count) review.Capture("Expressions",frame-1);
                if (frame>=PortraitReview.Count+5) Application.Quit();
                if (frame<0 || frame>=PortraitReview.Count) return;
                review.Input(frame,out var signals,out var eyes,out float age);
                Animate(signals,eyes,age,1f/30);
                review.Log(frame,expression);
                return;
            }
            if (snapshot)
            {
                if (Time.frameCount == 90) review.Save("MYLG.png");
                if (Time.frameCount == 110) Application.Quit();
            }
            if (lightingReview)
            {
                int pose = Mathf.Max(0, Time.frameCount-30) / 16;
                if (pose >= ReviewAngles.Length) { Application.Quit(); return; }
                RotateHead(ReviewAngles[pose]);
                if (Time.frameCount == 40 + pose*16)
                    review.Save("Portrait-" + pose + ".png");
                return;
            }
            if (!avatar || receiver == null) return;
            if (benchmark)
            {
                float now = Time.realtimeSinceStartup;
                sampledFrames++;
                if (now - sampledAt >= 3f)
                {
                    Debug.Log($"OC test: t={now:F2} fps={sampledFrames / (now - sampledAt):F2} udp={receiver.Frames} size={Screen.width}x{Screen.height}");
                    sampledAt = now;
                    sampledFrames = 0;
                }
                if (now > (profileTest ? 7f : 100f)) Application.Quit();
            }
            try { receiver.Tick(Time.unscaledTime, Time.unscaledDeltaTime); }
            catch (SocketException e)
            {
                receiver.Dispose();
                Debug.LogWarning("MYLG 面捕中断: " + e.Message);
            }
            Animate(receiver.Smooth,new Vector2(receiver.GazeX,receiver.GazeY),receiver.FaceAge,Time.unscaledDeltaTime);
        }

        void Animate(float[] smooth, Vector2 eyes, float age, float dt)
        {
            float[] features=receiver==null ? offline : receiver.Studio;
            displacement=lean ? new Vector2(features[11],features[12]) : Vector2.zero;
            var pose=Vector3.Scale(rotationGain,new Vector3(smooth[0],smooth[1],smooth[2]));
            var angles=expression.Solve(pose,eyes,smooth[3],smooth[4],age,dt);
            RotateHead(angles);
            faceRig.Apply(smooth[5],smooth[6],expression,swapBlinks,features,dt);
            idleRedraw?.Update(age,angles,expression,motion);
        }

        static Vector3 MotionReviewPose(int frame)
        {
            float Ease(int first,int last) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(first,last,frame));
            float yaw=24*Ease(12,23)-48*Ease(37,51)+24*Ease(66,77);
            float roll=23*Ease(82,96)-46*Ease(116,131)+23*Ease(148,160);
            float pitch=22*Ease(161,173)-42*Ease(180,191)+20*Ease(197,207);
            Vector3 diagonal = new Vector3(21,24,-22)*Ease(226,241);
            diagonal += new Vector3(-36,-48,44)*Ease(253,273);
            diagonal += new Vector3(15,24,-22)*Ease(281,295);
            return new Vector3(pitch,yaw,roll)+diagonal;
        }

        void RotateHead(Vector3 angles)
        {
            if (!head) return;
            float dt=framingReview!=null ? framingReview.Dt :
                motionReview || lightingReview || expressionReview ? 1f/30 : Time.unscaledDeltaTime;
            body.Apply(angles,bodyFollow,dt,stageReview ? stageRise : expression.Breath,displacement);
            garment?.Apply(dt);
            expression.ApplyEyes();
            motion?.Apply(dt);
            framing?.Apply(dt);
            crop?.Update();
            lighting?.Apply(expression.Eyes,motion.Shadow,glints,shadow);
        }

        void OnDestroy() { crop?.Dispose(); receiver?.Dispose(); review?.Dispose(); framingReview?.Dispose(); }
    }
}
