using System;
using System.IO;
using UnityEngine;

namespace OCLive
{
    // Offline only. Neither review mode opens a camera or binds the UDP port.
    internal sealed class PortraitReview : IDisposable
    {
        public const int Count=450;
        readonly SkinnedMeshRenderer hair;
        readonly Mesh baked;
        readonly Matrix4x4 headAtRest;
        readonly Transform head;
        readonly Camera camera;
        readonly RenderTexture output;
        readonly Texture2D pixels;
        readonly Vector3[] rest;
        readonly int[] tips=new int[4];
        readonly float[] channels=new float[7];
        static readonly Vector2[] directions={
            Vector2.zero, Vector2.left, Vector2.right, Vector2.up, Vector2.down,
            new Vector2(-1,1), new Vector2(1,1), new Vector2(1,-1), new Vector2(-1,-1), Vector2.zero
        };

        public PortraitReview(Transform avatar, Transform head, Camera camera, bool motion, PerformanceMode mode,bool transparent=false)
        {
            this.head=head;
            this.camera=camera;
            // Screen.SetResolution takes effect after Start. Use the requested
            // dimensions even when the previous launch used another mode.
            output=new RenderTexture(mode.WindowWidth(Environment.GetCommandLineArgs()),mode.Height,24,RenderTextureFormat.ARGB32);
            pixels=new Texture2D(output.width,output.height,transparent ? TextureFormat.RGBA32 : TextureFormat.RGB24,false);
            if (!motion)
            {
                Directory.CreateDirectory(Path.Combine(Application.dataPath,"Expressions"));
                return;
            }
            foreach (var mesh in avatar.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (mesh.name.StartsWith("02 • 短发")) { hair=mesh; break; }
            if (!hair) throw new InvalidOperationException("Missing main hair mesh");
            baked=new Mesh();
            headAtRest=head.localToWorldMatrix;
            rest=Sample();
            // Locate the most strongly bound point on each visible mesh strip.
            var weights=hair.sharedMesh.boneWeights;
            int tipIndex=0;
            foreach (var suffix in new[]{"Center","Left","Brow","Sweep"})
            {
                int bone=Array.FindIndex(hair.bones,t=>t && t.name=="A_Fringe"+suffix);
                float best=0;
                for (int i=0;i<weights.Length;++i)
                {
                    var w=weights[i];
                    float share=w.boneIndex0==bone ? w.weight0 : w.boneIndex1==bone ? w.weight1 :
                        w.boneIndex2==bone ? w.weight2 : w.boneIndex3==bone ? w.weight3 : 0;
                    if (share>best) { best=share; tips[tipIndex]=i; }
                }
                if (best<.25f) throw new InvalidOperationException("Unbound fringe "+suffix);
                ++tipIndex;
            }
            int top=Array.FindAll(rest,v=>v.y>=.518f).Length;
            int roots=Array.FindAll(rest,v=>v.y>=.563f).Length;
            Debug.Log($"OC sample top={top} roots={roots} rest={rest[0]:F5}");
            if (roots==0 || top<=roots || Array.Exists(rest,v=>v.y>.61f))
                throw new InvalidOperationException("Unexpected hair scale");
        }

        Vector3[] Sample()
        {
            hair.BakeMesh(baked,true);
            var vertices=baked.vertices;
            var matrix=headAtRest*head.worldToLocalMatrix*hair.transform.localToWorldMatrix;
            for (int i=0;i<vertices.Length;++i) vertices[i]=matrix.MultiplyPoint3x4(vertices[i]);
            return vertices;
        }

        public void CheckHair(int frame)
        {
            var vertices=Sample();
            float upper=0, root=0, fringe=0;
            for (int i=0;i<vertices.Length;++i)
            {
                // Track the visible central tip relative to the head, excluding
                // the upper layer and the curls on either side of the face.
                if (rest[i].y<.41f && rest[i].z<-.1f && Mathf.Abs(rest[i].x)<.045f)
                    fringe=Mathf.Max(fringe,1000*Vector3.Distance(vertices[i],rest[i]));
                if (rest[i].y<.518f) continue;
                float mm=1000*Vector3.Distance(vertices[i],rest[i]);
                upper=Mathf.Max(upper,mm);
                if (rest[i].y>=.563f) root=Mathf.Max(root,mm);
            }
            Debug.Log($"OC hair {frame} upper={upper:F4} root={root:F4}");
            Debug.Log($"OC fringe {frame} tip={fringe:F4}");
            float X(int index) => 1000*(vertices[tips[index]].x-rest[tips[index]].x);
            Debug.Log($"MYLG tufts {frame} center={X(0):F4} left={X(1):F4} brow={X(2):F4} sweep={X(3):F4}");
        }

        public const int StudioCount=330;
        public void Studio(int f, float[] a, float[] b, out Vector2 eyes)
        {
            Array.Clear(a,0,a.Length);
            Array.Clear(b,0,b.Length);
            float Pulse(int start,int n) => Mathf.SmoothStep(0,1,(f-start)/5f)*Mathf.SmoothStep(0,1,(start+n-f)/5f);
            int k=Mathf.Min(4,f/27);
            float t=Pulse(k*27,26);
            a[5]=(k==0 ? .94f : k==1 ? .28f : k==2 ? .19f : k==3 ? .85f : .92f)*t;
            b[2]=k==1 || k==3 ? t : 0;
            b[1]=k==2 ? t : 0;
            b[0]=k==4 ? t : 0;
            b[5]=Pulse(134,22);
            b[6]=Pulse(156,22);
            b[7]=b[8]=Pulse(178,22);
            b[9]=a[6]=Pulse(200,32);
            a[5]+=.66f*Pulse(207,15);
            a[3]=a[4]=Pulse(218,12)+Pulse(247,11);
            b[4]=b[10]=Pulse(232,28);
            a[5]+=.58f*b[4];
            float left=Pulse(260,27), right=Pulse(287,25);
            b[11]=left-right;
            b[12]=left-.85f*right;
            a[1]=19*b[11];
            a[2]=-12*b[11];
            a[0]=12*b[12];
            eyes=new Vector2(.69f*(b[5]-b[6]+b[11]),.45f*b[12]);
        }

        public void Input(int frame, out float[] signals, out Vector2 eyes, out float age)
        {
            signals=channels;
            int step=Mathf.Min(9,frame/18);
            eyes=Vector2.Lerp(directions[Mathf.Max(0,step-1)],directions[step],
                Mathf.SmoothStep(0,1,(frame-step*18)/5f));
            float blink=Mathf.Clamp01(1-Mathf.Min(Mathf.Abs(frame-174),Mathf.Abs(frame-105))/3f);
            signals[3]=signals[4]=blink;
            age=frame>=240 && frame<414 ? (frame-239)/30f : 0;
            float turn=Mathf.Clamp01((frame-180)/15f)*Mathf.Clamp01((236-frame)/15f);
            if (frame>=414) turn=Mathf.Clamp01((frame-414)/10f)*Mathf.Clamp01((449-frame)/12f);
            signals[1]=18*turn;
            signals[2]=-8*turn;
            eyes.x+=.85f*turn;
        }

        public void Log(int frame,PortraitExpression pose)
        {
            Debug.Log($"OC expression {frame} breath={pose.Breath*1000:F4} idle={pose.Blend:F4} x={pose.Eyes.x:F4} y={pose.Eyes.y:F4} blink={pose.LeftBlink:F4}");
        }

        public void Capture(string directory,int frame) => Save(Path.Combine(directory,$"frame-{frame:D3}.png"));

        public void Save(string path)
        {
            // Unity finishes GPU skinning after LateUpdate. Read the completed
            // pose before advancing to the next input, even in a hidden window.
            var previous=RenderTexture.active;
            var source=camera.targetTexture;
            if (!source) camera.targetTexture=output;
            camera.Render();
            if (source) PortraitOutput.Resolve(source,output);
            camera.targetTexture=source;
            RenderTexture.active=output;
            pixels.ReadPixels(new Rect(0,0,output.width,output.height),0,0,false);
            RenderTexture.active=previous;
            File.WriteAllBytes(Path.Combine(Application.dataPath,path),pixels.EncodeToPNG());
        }

        public void Dispose()
        {
            if (baked) UnityEngine.Object.Destroy(baked);
            UnityEngine.Object.Destroy(pixels);
            output.Release();
            UnityEngine.Object.Destroy(output);
        }
    }
}
