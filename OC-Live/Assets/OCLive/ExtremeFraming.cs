using System;
using System.Collections.Generic;
using UnityEngine;

namespace OCLive
{
    internal sealed class ExtremeFraming
    {
        // Keep the Eco pixel pitch, lens angle and 2x supersampling. The shot starts
        // 22 pixels below the old top edge and ends just below the two curls.
        const float Pitch=.5104f/540;
        const float Guard=10;
        readonly Camera camera;
        readonly Vector3 home;
        readonly Quaternion orientation;
        readonly Matrix4x4 plane;
        readonly Transform[] bones;
        readonly ExtremeHairBounds.Cluster[] clusters;
        readonly float width=PerformanceMode.Extreme.Width, height=PerformanceMode.Extreme.Height;
        Vector2 shift,velocity;
        float pitch=Pitch;

        public ExtremeFraming(Camera output,Transform avatar)
        {
            camera=output;
            orientation=output.transform.rotation;
            home=output.transform.position+output.transform.up*((540-height-44)*.5f*Pitch);
            plane=Matrix4x4.TRS(home,orientation,Vector3.one).inverse;
            var bounds=Resources.Load<ExtremeHairBounds>(ExtremeHairBounds.Key);
            if (!bounds) throw new InvalidOperationException("Rebuild the extreme framing bounds");
            clusters=bounds.clusters;
            bones=new Transform[clusters.Length];
            var rig=new Dictionary<string,Transform>();
            foreach (var renderer in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!ExtremeHairBounds.IsHair(renderer.name)) continue;
                foreach (var t in renderer.bones)
                    if (t) rig[t.name]=t;
            }
            for (int i=0;i<clusters.Length;i++) bones[i]=rig[clusters[i].bone];
            Apply(0);
        }

        public void Apply(float dt)
        {
            float l=float.MaxValue,r=float.MinValue,b=l,t=r;
            // Each skinned point is a convex combination of its bone contributions.
            // Project all contributing boxes, including low weights, after the springs.
            for (int i=0;i<bones.Length;i++)
            {
                var m=plane*bones[i].localToWorldMatrix;
                float ax=Mathf.Abs(m.m00),ay=Mathf.Abs(m.m01),az=Mathf.Abs(m.m02);
                float bx=Mathf.Abs(m.m10),by=Mathf.Abs(m.m11),bz=Mathf.Abs(m.m12);
                foreach (var box in clusters[i].boxes)
                {
                    var c=box.center;
                    var e=box.extents;
                    float x=m.m00*c.x+m.m01*c.y+m.m02*c.z+m.m03;
                    float y=m.m10*c.x+m.m11*c.y+m.m12*c.z+m.m13;
                    float sx=ax*e.x+ay*e.y+az*e.z, sy=bx*e.x+by*e.y+bz*e.z;
                    if (x-sx<l) l=x-sx;
                    if (x+sx>r) r=x+sx;
                    if (y-sy<b) b=y-sy;
                    if (y+sy>t) t=y+sy;
                }
            }
            // Normally the lens stays fixed. Expand only if the entire envelope
            // cannot fit by translation, and ease the return, never the guard.
            float required=Mathf.Max((r-l)/(width-2*Guard),(t-b)/(height-2*Guard));
            pitch=Mathf.Max(required,Mathf.Lerp(pitch,Pitch,1-Mathf.Exp(-4*dt)));
            var room=new Vector2(width*.5f-Guard,height*.5f-Guard)*pitch;
            var lower=new Vector2(r,t)-room;
            var upper=new Vector2(l,b)+room;
            // A soft zone steers the lens before the hard limit. Do not follow
            // idle movement, or recenter the model during every tiny nod.
            var soft=Vector2.Min((upper-lower)*.5f,Vector2.one*(9*Pitch));
            var target=Vector2.Max(lower+soft,Vector2.Min(upper-soft,Vector2.zero));
            if (dt>0)
                shift=Vector2.SmoothDamp(shift,target,ref velocity,.085f,2f,Mathf.Min(dt,.1f));
            else shift=target;
            var safe=Vector2.Max(lower,Vector2.Min(upper,shift));
            if (safe.x!=shift.x) velocity.x=0;
            if (safe.y!=shift.y) velocity.y=0;
            shift=safe;
            camera.transform.position=home+orientation*(Vector3)shift;
            camera.orthographicSize=pitch*height*.5f;
        }
    }
}
