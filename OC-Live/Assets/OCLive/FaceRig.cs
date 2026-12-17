using System;
using UnityEngine;

namespace OCLive
{
    // The sender sends continuous features, not labels. Keep one set of weights
    // per frame and mix mouth, eyebrow and eyelid regions independently.
    internal sealed class FaceRig
    {
        static readonly string[] Keys = { "あ","い１","う","え","お","にやり",
            "ウィンク","ウィンク右","まばたき","上左","上右","下左","下右",
            "困る左","困る右","怒り左","怒り右","笑い","びっくり","瞳小" };
        readonly int[] indices = new int[Keys.Length];
        readonly float[] previous = new float[Keys.Length];
        public readonly float[] Weight = new float[Keys.Length];
        readonly SkinnedMeshRenderer mesh;
        readonly bool visemes, brows, micro, eyes;
        float surpriseTime, surprise;
        public int Count => indices.Length;

        public FaceRig(SkinnedMeshRenderer renderer, bool visemes, bool brows, bool micro, bool eyes)
        {
            mesh=renderer;
            this.visemes=visemes;
            this.brows=brows;
            this.micro=micro;
            this.eyes=eyes;
            var data=mesh.sharedMesh;
            for (int k=0;k<Keys.Length;k++)
            {
                int i=0;
                for (;i<data.blendShapeCount;i++)
                {
                    var name=data.GetBlendShapeName(i);
                    if (name==Keys[k] || name.EndsWith("."+Keys[k],StringComparison.Ordinal)) break;
                }
                if (i==data.blendShapeCount) throw new InvalidOperationException("Missing MYLG 1.2 shape "+Keys[k]);
                indices[k]=i;
                previous[k]=-1;
            }
        }

        static float Ramp(float x, float a, float b) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));

        public void Apply(float jaw,float smile,PortraitExpression pose,bool swap,float[] input,float dt)
        {
            var w=Weight;
            float round=visemes ? Mathf.Max(input[0],input[1]) : 0;
            float stretch=visemes ? input[2]*(1-.52f*smile) : 0;
            float closed=visemes ? Ramp(input[3],.1f,.85f) : 0;
            float open=jaw*(1-closed);
            float radius=Ramp(round,.045f,.77f);
            float spread=Ramp(stretch,.04f,.68f)*(1-radius);
            float seal=1-closed;
            // Allow a small rounded opening even at low jawOpen. Suppress a
            // horizontal vowel during a silent smile. Never stack full vowels.
            float r=radius*Mathf.Max(open,.82f*round*seal);
            float s=spread*Mathf.Max(open,.94f*stretch*Ramp(open,.015f,.20f)*seal);
            w[0]=open*(1-radius-spread);
            w[4]=r*Ramp(open+.13f*(input[0]-input[1]),.30f,.79f);
            w[2]=r-w[4];
            w[3]=s*Ramp(open,.36f,.80f);
            float narrow=s-w[3];
            // Full authored I exposes a solid row of teeth. Retain the wide
            // contour but blend a small open-mouth contribution into the vowel.
            w[1]=.36f*narrow;
            w[3]+=.27f*narrow;
            w[5]=.17f*narrow+.65f*smile*(1-.6f*open)*(1-.68f*radius);

            float left=swap ? pose.RightBlink : pose.LeftBlink;
            float right=swap ? pose.LeftBlink : pose.RightBlink;
            float both=micro ? Mathf.Min(left,right) : pose.Both;
            w[6]=left-both;
            w[7]=right-both;
            w[8]=both;
            float raised=Mathf.Max(input[4],.5f*(input[5]+input[6]));
            if (brows)
            {
                for (int i=0;i<2;i++)
                {
                    float outer=input[5+i], down=input[7+i];
                    float lift=Mathf.Max(outer,.76f*input[4])-down;
                    w[9+i]=.95f*Mathf.Max(0,lift);
                    w[11+i]=.32f*Mathf.Max(0,-lift);
                    w[13+i]=.48f*Mathf.Max(0,input[4]-outer)*(1-down);
                    w[15+i]=.49f*Mathf.Max(0,-lift);
                }
            }
            float ready=micro ? Ramp(input[10],.08f,.66f)*Ramp(raised,.15f,.64f) : 0;
            surpriseTime=ready>.08f ? Mathf.Min(.2f,surpriseTime+dt) : 0;
            surprise=Mathf.MoveTowards(surprise,surpriseTime>=.09f ? ready : 0,dt*6);
            float lids=1-Ramp(Mathf.Max(left,right),.045f,.60f);
            w[17]=micro ? .27f*Ramp(smile,.14f,.94f)*(.46f+.54f*input[9])*lids*(1-surprise) : 0;
            w[18]=.45f*surprise*lids;
            w[19]=eyes ? .15f*surprise*lids : 0;
            for (int k=0;k<w.Length;k++)
            {
                float weight=w[k]*100;
                if (weight<.5f) weight=0;
                if (Mathf.Abs(weight-previous[k])<.4f) continue;
                mesh.SetBlendShapeWeight(indices[k],weight);
                previous[k]=weight;
            }
        }
    }
}
