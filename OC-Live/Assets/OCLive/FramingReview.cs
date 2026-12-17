using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace OCLive
{
    // Offline stress test. No camera hardware or UDP, and no BakeMesh on the live path.
    internal sealed class FramingReview : IDisposable
    {
        readonly List<SkinnedMeshRenderer> layers=new List<SkinnedMeshRenderer>();
        readonly List<Vector3> points=new List<Vector3>(16000);
        readonly Mesh baked=new Mesh();
        readonly Camera camera;
        readonly string folder;
        readonly int step;
        public readonly float Dt;
        public readonly int Count;

        public FramingReview(Transform avatar,Camera output,int rate)
        {
            camera=output;
            step=rate/30;
            Dt=1f/rate;
            Count=600*step;
            folder="Framing"+rate;
            Directory.CreateDirectory(Path.Combine(Application.dataPath,folder));
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (ExtremeHairBounds.IsHair(r.name)) layers.Add(r);
            if (layers.Count!=2) throw new InvalidOperationException("Missing hair layer");
        }

        public void Save(PortraitReview review,int frame) => review.Capture(folder,frame);

        // Traverse all 32 corners of the receiver range, then reverse rapidly.
        public Vector3 Pose(int frame,out Vector2 lean)
        {
            float f=frame/(float)step;
            if (f>=512)
            {
                float wave=Mathf.Sin((f-512)*.47f);
                float amp=1-Mathf.SmoothStep(0,1,(f-575)/12);
                lean=new Vector2(wave,-wave)*amp;
                return new Vector3(Mathf.Cos(f*.43f),-wave,wave)*25*amp;
            }
            int block=(int)f/16;
            float Sign(int n,int mask) => n<0 ? 0 : ((n*13)&mask)==0 ? -1 : 1;
            float Axis(int mask) => Mathf.SmoothStep(Sign(block-1,mask),Sign(block,mask),(f%16)/6f);
            lean=new Vector2(Axis(8),Axis(16));
            return new Vector3(Axis(1),Axis(2),Axis(4))*25;
        }

        // Independent oracle. Project every deformed vertex from both layers with
        // the actual camera. Check all four edges including curls over the shirt.
        public void Check(int frame)
        {
            float left=2,right=2,top=2,bottom=2;
            foreach(var layer in layers)
            {
                // Include the import scale, as in PortraitReview.Sample.
                layer.BakeMesh(baked,true);
                baked.GetVertices(points);
                var m=layer.transform.localToWorldMatrix;
                foreach(var v in points)
                {
                    var p=camera.WorldToViewportPoint(m.MultiplyPoint3x4(v));
                    if (p.x<left) left=p.x;
                    if (1-p.x<right) right=1-p.x;
                    if (p.y<bottom) bottom=p.y;
                    if (1-p.y<top) top=1-p.y;
                }
            }
            var rt=camera.targetTexture;
            int w=rt.width/2,h=rt.height/2;
            var c=camera.transform.position;
            Debug.Log(FormattableString.Invariant($"MYLG safe {frame} {left*w:F4} {right*w:F4} {top*h:F4} {bottom*h:F4} {camera.orthographicSize:F7} {c.x:F7} {c.y:F7}"));
            if (!(left*w>=8 && right*w>=8 && top*h>=8 && bottom*h>=8))
            {
                Debug.LogError("Insufficient hair clearance on "+frame);
                Application.Quit(1);
            }
        }

        public void Dispose() => UnityEngine.Object.Destroy(baked);
    }
}
