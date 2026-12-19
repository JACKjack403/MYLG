using System;
using UnityEngine;

namespace OCLive
{
    // Operates on the tracked pose before torso, hair and lighting are solved.
    internal sealed class PortraitExpression
    {
        readonly bool breathing, idle, gaze;
        readonly Transform head, left, right;
        readonly Quaternion leftRest, rightRest, headRest;
        readonly System.Random random;
        float time, nextLook, nextBlink, nextShift, blinkStart = -1;
        Vector2 look, targetLook;
        Vector3 shift, targetShift;
        public float Blend { get; private set; }
        public float Breath { get; private set; }
        public Vector2 Eyes { get; private set; }
        public float LeftBlink { get; private set; }
        public float RightBlink { get; private set; }
        public bool IdleBlinkActive { get; private set; }
        public float Both { get; private set; }

        public PortraitExpression(Transform head, bool breathing, bool idle, bool gaze, bool review)
        {
            this.head=head;
            this.breathing=breathing;
            this.idle=idle;
            this.gaze=gaze;
            random=review ? new System.Random(117) : new System.Random();
            nextBlink=Range(1.6f,3.2f);
            if (!gaze && !idle) return;
            foreach (var t in head.GetComponentsInChildren<Transform>(true))
            {
                if (t.name=="左目") left=t;
                if (t.name=="右目") right=t;
            }
            if (!left || !right) throw new InvalidOperationException("Missing A-Original eye bones");
            headRest=head.rotation;
            leftRest=left.rotation;
            rightRest=right.rotation;
            Debug.Log($"OC eyes left={left.position:F5} right={right.position:F5}");
        }

        float Range(float min,float max) => Mathf.Lerp(min,max,(float)random.NextDouble());

        public Vector3 Solve(Vector3 pose, Vector2 trackedEyes, float blinkL, float blinkR,
                             float faceAge, float dt)
        {
            time+=dt;
            // 1.6 mm peak-to-peak, with a slightly shorter inhalation.
            float phase=time*(2*Mathf.PI/4.8f);
            Breath=breathing ? .0008f*Mathf.Sin(phase+.14f*Mathf.Sin(phase)) : 0;
            bool resting=idle && faceAge>=3;
            Blend=Mathf.MoveTowards(Blend,resting ? 1 : 0,dt/(resting ? .6f : .3f));
            if (resting)
            {
                if (time>=nextLook)
                {
                    targetLook=nextLook>0 && random.Next(3)==0 ? Vector2.zero :
                        new Vector2(Range(-.44f,.44f),Range(-.32f,.25f));
                    nextLook=time+Range(1.7f,4.1f);
                }
                if (time>=nextShift)
                {
                    targetShift=new Vector3(Range(-1.1f,1.1f),Range(-2.6f,2.6f),Range(-1.7f,1.7f));
                    nextShift=time+Range(4.2f,7.4f);
                }
                if (time>=nextBlink)
                {
                    blinkStart=time;
                    nextBlink=time+Range(2.6f,6.2f);
                }
                look=Vector2.Lerp(look,targetLook,1-Mathf.Exp(-11*dt));
                shift=Vector3.Lerp(shift,targetShift,1-Mathf.Exp(-1.45f*dt));
            }
            else if (Blend==0)
            {
                look=Vector2.zero;
                shift=Vector3.zero;
                nextBlink=Mathf.Max(nextBlink,time+.75f);
            }
            float t=time-blinkStart;
            float blink=Mathf.SmoothStep(0,1,t/.065f)*Mathf.SmoothStep(1,0,(t-.095f)/.125f);
            IdleBlinkActive=blink>0;
            float w=Mathf.SmoothStep(0,1,Blend);
            Eyes=gaze ? Vector2.Lerp(trackedEyes,look,w) : Vector2.zero;
            // A downward glance lowers the upper lids slightly. Never add
            // the idle blink on top of a real blink.
            float lid=Mathf.Max(0,-Eyes.y)*.085f;
            LeftBlink=Mathf.Max(lid,Mathf.Lerp(blinkL,blink,w));
            RightBlink=Mathf.Max(lid,Mathf.Lerp(blinkR,blink,w));
            // The original wink leaves a thin slit. Use the authored full
            // closure for the common part, retaining each unilateral wink.
            Both=gaze ? Mathf.Min(LeftBlink,RightBlink) : blink*w;
            return Vector3.Lerp(pose,shift,w);
        }

        public void ApplyEyes()
        {
            if (!gaze && !idle) return;
            // Rest-space forward points toward the camera (-Z). Rotate each
            // iris about its own imported pivot, even during a head roll.
            Quaternion rotation=head.rotation*Quaternion.Inverse(headRest)
                *Quaternion.Euler(5*Eyes.y,-8*Eyes.x,0);
            left.rotation=rotation*leftRest;
            right.rotation=rotation*rightRest;
        }
    }
}
