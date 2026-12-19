// Offline scene driver. Compiled in place of EcoAvatar only in a disposable player.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace OCLive
{
    public sealed class EcoAvatar : MonoBehaviour
    {
        public Transform avatar,head;
        public Camera output;
        public Vector3 rotationGain;
        public float bodyFollow;
        public bool swapBlinks;
        public Color background;

        void Start()
        {
            try
            {
                var mode=PerformanceMode.FromArgs(Environment.GetCommandLineArgs());
                Test(mode,mode.OutputFps(Environment.GetCommandLineArgs()));
                Application.Quit();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Application.Quit(1);
            }
        }

        void Test(PerformanceMode mode,int rate)
        {
            var renderers=avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            head=avatar.GetComponentsInChildren<Transform>(true).First(t=>t.name=="頭");
            bool extreme=mode==PerformanceMode.Extreme;
            var framing=extreme ? new ExtremeFraming(output,avatar) : null;
            var body=new UpperBodyFollow(avatar,head,false);
            var clothing=new GarmentMotion(avatar,false);
            var hair=new PortraitMotion(avatar,head,body,true,true,false);
            var baked=new Mesh();
            var points=new List<Vector3>();
            int[] Read(SkinnedMeshRenderer r) { r.BakeMesh(baked,true); return baked.triangles; }
            var before=renderers.Where(r=>r.sharedMesh && r.sharedMesh.subMeshCount==1)
                .ToDictionary(r=>r,Read);
            var crop=PortraitCrop.Create(output,renderers,extreme);
            if (crop==null) throw new Exception("Garment crop unavailable");
            var skipped=new Dictionary<SkinnedMeshRenderer,int[]>();
            int saved=0;
            foreach (var pair in before)
            {
                var range=pair.Key.sharedMesh.GetSubMesh(0);
                int from=range.indexStart,to=from+range.indexCount;
                if (from==0 && to==pair.Value.Length) continue;
                if (from%3!=0 || to%3!=0 || !Read(pair.Key).SequenceEqual(pair.Value.Skip(from).Take(to-from)))
                    throw new Exception("Index order changed in "+pair.Key.name);
                skipped[pair.Key]=pair.Value.Take(from).Concat(pair.Value.Skip(to)).Distinct().ToArray();
                saved+=(pair.Value.Length-range.indexCount)/3;
            }
            if (saved==0) throw new Exception("No active draw ranges");
            void CheckRestored()
            {
                foreach (var r in skipped.Keys)
                    if (!Read(r).SequenceEqual(before[r])) throw new Exception("Did not restore "+r.name);
            }
            // Move the lens far enough to expose the removed geometry and then return.
            var home=output.transform.position;
            output.transform.position-=Vector3.up*.25f;
            crop.Update();
            CheckRestored();
            output.transform.position=home;
            crop.Update();
            int active=0;
            float closest=float.PositiveInfinity;
            using (var path=new FramingReview(avatar,output,rate))
            {
                for (int i=0;i<path.Count;i++)
                {
                    var pose=path.Pose(i,out var lean);
                    body.Apply(pose,1.4f,path.Dt,.0008f*Mathf.Sin(i*path.Dt*1.3f),lean);
                    clothing.Apply(path.Dt);
                    hair.Apply(path.Dt);
                    framing?.Apply(path.Dt);
                    crop.Update();
                    bool clipped=false;
                    foreach (var pair in skipped)
                    {
                        var r=pair.Key;
                        if (r.sharedMesh.GetIndexCount(0)==before[r].Length) continue;
                        clipped=true;
                        // Independent CPU skinning and direct projection of every removed
                        // vertex. This deliberately bypasses the runtime bone boxes.
                        r.BakeMesh(baked,true);
                        baked.GetVertices(points);
                        var localToWorld=r.transform.localToWorldMatrix;
                        foreach (var v in pair.Value)
                        {
                            var p=output.WorldToViewportPoint(localToWorld.MultiplyPoint3x4(points[v]));
                            float gap=-p.y*2*output.orthographicSize;
                            if (!(gap>.004f)) throw new Exception($"Unsafe crop: {r.name} frame={i} v={v} gap={gap}");
                            closest=Mathf.Min(closest,gap);
                        }
                    }
                    if (clipped) active++;
                }
                if (active==0) throw new Exception("Crop failed to recover");
                crop.Restore();
                CheckRestored();
                Debug.Log($"PASS crop {mode.Id} {rate} Hz: active={active}/{path.Count}, triangles={saved}, minGapMm={closest*1000:F2}, restore=OK");
            }
            Destroy(baked);
        }
    }
}
