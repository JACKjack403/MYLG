using System;
using UnityEngine;

namespace OCLive
{
    // Inertial offset at six weighted anchors. Seam and trim share the same
    // helper bones as their fabric. Base pose is restored before each sample.
    internal sealed class GarmentMotion
    {
        sealed class Anchor
        {
            readonly Transform bone;
            readonly Vector3 rest;
            readonly float spring, limit;
            Vector3 last, offset, rate, lastVelocity;
            public Anchor(Transform bone,float spring,float limit)
            {
                this.bone=bone;
                rest=bone.localPosition;
                last=bone.position;
                this.spring=spring;
                this.limit=limit;
            }
            public void Step(float dt)
            {
                bone.localPosition=rest;
                Vector3 pivot=bone.position;
                if (dt<.0001f || dt>.12f)
                {
                    last=pivot;
                    offset=rate=lastVelocity=Vector3.zero;
                    return;
                }
                var v=Vector3.ClampMagnitude((pivot-last)/dt,.38f);
                rate-=.38f*(v-lastVelocity);
                last=pivot;
                lastVelocity=v;
                int count=Mathf.CeilToInt(dt*120);
                float h=dt/count;
                for (int i=0;i<count;i++)
                {
                    rate-=(offset*(spring*spring)+rate*(1.43f*spring))*h;
                    offset=Vector3.ClampMagnitude(offset+rate*h,limit);
                }
                // Reduce normal displacement to keep the binding on the knit.
                bone.position=pivot+new Vector3(offset.x,offset.y,.18f*offset.z);
            }
            public float Travel => offset.magnitude;
        }

        readonly Anchor[] anchors=new Anchor[6];
        readonly bool studioReview;
        public float Travel { get; private set; }
        public GarmentMotion(Transform root, bool studioReview)
        {
            this.studioReview=studioReview;
            var all=root.GetComponentsInChildren<Transform>(true);
            int i=0;
            foreach (string name in new[]{"Collar","Strap","SleeveL","SleeveR","CuffL","CuffR"})
            {
                var t=Array.Find(all,x=>x.name=="A_"+name);
                if (!t) throw new InvalidOperationException("Missing clothing bone "+name);
                anchors[i]=new Anchor(t,i==0 ? 32 : i==1 ? 23 : 18,i==0 ? .00055f : i==1 ? .00125f : .0024f);
                ++i;
            }
        }
        public void Apply(float dt)
        {
            foreach (var a in anchors) a.Step(dt);
            if (!studioReview) return;
            Travel=0;
            foreach (var a in anchors) Travel=Mathf.Max(Travel,a.Travel);
        }
    }
}
