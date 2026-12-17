using System;
using UnityEngine;

namespace OCLive
{
    // Only the head is tracked. Distribute a filtered fraction of that
    // rotation along the existing spine, then restore the head's world pose.
    internal sealed class UpperBodyFollow
    {
        readonly Transform avatar, spine, chest, neck, head;
        readonly Quaternion spineRest, chestRest, neckRest, headRest;
        readonly Vector3 chestOrigin, neckOrigin;
        readonly Matrix4x4 portraitFromChest;
        readonly bool motionReview;
        Vector3 filtered, velocity;
        Vector2 leanRate, lean;
        public Vector2 Lean => lean;
        public Vector3 Angles { get; private set; }
        public Matrix4x4 WorldToChest { get; private set; }
        public float HeadError { get; private set; }

        public UpperBodyFollow(Transform avatar, Transform head, bool motionReview)
        {
            this.avatar=avatar;
            this.head=head;
            this.motionReview=motionReview;
            Transform Ancestor(string name)
            {
                for (var t=head.parent;t;t=t.parent) if (t.name==name) return t;
                throw new InvalidOperationException("A-Original is missing "+name);
            }
            spine=Ancestor("上半身3");
            chest=Ancestor("上半身2");
            neck=Ancestor("首");
            spineRest=spine.rotation;
            chestRest=chest.rotation;
            neckRest=neck.rotation;
            headRest=head.rotation;
            chestOrigin=chest.localPosition;
            neckOrigin=neck.localPosition;
            portraitFromChest=Matrix4x4.Translate(-avatar.position)*chest.localToWorldMatrix;
            WorldToChest=portraitFromChest*chest.worldToLocalMatrix;
        }

        static float Deadzone(float degrees)
        {
            return Mathf.Sign(degrees)*Mathf.Max(0,Mathf.Abs(degrees)-.8f);
        }

        public void Apply(Vector3 input, float gain, float dt, float breath=0, Vector2 displacement=default)
        {
            Vector3 target=new Vector3(Deadzone(input.x),Deadzone(input.y),Deadzone(input.z));
            filtered=Vector3.SmoothDamp(filtered,target,ref velocity,.17f,160f,Mathf.Min(dt,.1f));
            Angles=Vector3.Scale(filtered,new Vector3(.13f,.29f,.155f))*gain;
            lean=Vector2.SmoothDamp(lean,displacement*gain,ref leanRate,.19f,8f,Mathf.Min(dt,.1f));
            Angles+=new Vector3(3.4f*lean.y,0,-1.8f*lean.x);
            Quaternion basis=avatar.rotation, inverse=Quaternion.Inverse(basis);
            Quaternion Pose(Vector3 a) => basis*Quaternion.Euler(a)*inverse;
            // Absolute amounts, not additive Euler rotations at each joint.
            spine.rotation=Pose(Angles*.32f)*spineRest;
            // Reset before applying the chest rise. The neck absorbs most
            // of it, leaving a subtle lift at the chin, never a head pitch.
            chest.localPosition=chestOrigin;
            chest.position+=new Vector3(.014f*lean.x,breath+.001f*lean.y,-.008f*lean.y);
            chest.rotation=Pose(Angles)*chestRest;
            neck.localPosition=neckOrigin;
            neck.position-=Vector3.up*(breath*.72f);
            neck.rotation=Pose(Angles+(input-Angles)*(.17f*gain))*neckRest;
            Quaternion desired=Pose(input)*headRest;
            head.rotation=desired;
            // Hair and lighting consume this same pose before the next Apply.
            WorldToChest=portraitFromChest*chest.worldToLocalMatrix;
            if (motionReview) HeadError=Quaternion.Angle(desired,head.rotation);
        }
    }
}
