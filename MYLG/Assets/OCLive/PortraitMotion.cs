using System;
using System.Collections.Generic;
using UnityEngine;

namespace OCLive
{
    // All dimensions below are metres in the A-Original portrait scene.
    // Sample the motion of each attachment in world space after head tracking.
    internal sealed class PortraitMotion
    {
        readonly Transform head, stud, drop;
        readonly UpperBodyFollow body;
        readonly Quaternion inverseHeadRest, pendantRest;
        readonly List<Lock> hair = new List<Lock>(19);
        readonly Pendulum pendant = new Pendulum();
        readonly bool wind, motionReview;
        float clock;
        Quaternion lastTilt=Quaternion.identity;
        public Vector4 Shadow { get; private set; }
        public float Breeze { get; private set; }
        const float Length = .0295f;
        public float Swing => Vector3.Angle(Vector3.down, pendant.Direction);
        public float Gap => Vector3.Distance(stud.position,drop.position);
        public float Fringe { get; private set; }
        public float Ends { get; private set; }
        public float Correction { get; private set; }

        // A base-accelerated damped spring. Work relative to the undeflected
        // endpoint, so uniform translation does not create a permanent bend.
        sealed class Spring
        {
            Vector3 previous, baseVelocity, velocity, offset;
            bool initialized;
            public Vector3 Step(Vector3 anchor, Vector3 gravity, float dt, float omega,
                                float damping, float inertia, float limit)
            {
                if (!initialized || dt > .15f || dt < .0001f)
                {
                    initialized = true;
                    previous = anchor;
                    baseVelocity = velocity = Vector3.zero;
                    return offset = gravity;
                }
                Vector3 speed = Vector3.ClampMagnitude((anchor-previous)/dt, .65f);
                previous = anchor;
                velocity -= (speed-baseVelocity)*inertia;
                baseVelocity = speed;
                int n = Mathf.CeilToInt(dt*120);
                float h = dt/n;
                for (int i=0; i<n; ++i)
                {
                    velocity += ((gravity-offset)*(omega*omega) - velocity*(2*damping*omega))*h;
                    offset += velocity*h;
                    if (offset.sqrMagnitude > limit*limit)
                    {
                        Vector3 normal = offset.normalized;
                        offset = normal*limit;
                        velocity -= normal*Mathf.Max(0, Vector3.Dot(velocity,normal));
                    }
                }
                return offset;
            }

        }

        sealed class Pendulum
        {
            Vector3 previous, baseVelocity, rate;
            public Vector3 Direction { get; private set; } = Vector3.down;

            // Project gravity and the moving pivot's acceleration onto the
            // sphere tangent. The link is rigid even during a fast nod.
            public void Hang(Vector3 pivot, Quaternion tilt, float dt)
            {
                if (dt > .15f || dt < .0001f)
                {
                    previous=pivot;
                    rate=baseVelocity=Vector3.zero;
                    Direction=Vector3.down;
                    return;
                }
                Vector3 speed=Vector3.ClampMagnitude((pivot-previous)/dt,.65f);
                Vector3 acceleration=Vector3.down*7.6f - (speed-baseVelocity)*(.92f/dt);
                previous=pivot;
                baseVelocity=speed;
                int n=Mathf.CeilToInt(dt*120);
                float h=dt/n;
                var inverseTilt=Quaternion.Inverse(tilt);
                for (int i=0;i<n;i++)
                {
                    rate += (Vector3.ProjectOnPlane(acceleration,Direction)/Length-rate*8.6f)*h;
                    Vector3 next=(Direction+rate*h).normalized;
                    // Keep even tiny substep angles. Clamp only when the
                    // proposed direction exceeds the cone, never at rest.
                    Direction=next.y < -.86782f ? next :
                        new Vector3(next.x,0,next.z).normalized*.49688f+Vector3.down*.86782f;
                    // The stud is on +X. Stop the diamond before it swings
                    // through the cheek, even if the tracked head is tilted.
                    Vector3 local=inverseTilt*Direction;
                    if (local.x < -.39f)
                    {
                        local.x=0;
                        Direction=tilt*(local.normalized*.920815f-Vector3.right*.39f);
                    }
                    if ((next-Direction).sqrMagnitude > 1e-9f)
                        rate=Vector3.ProjectOnPlane(rate,next-Direction);
                    rate=Vector3.ProjectOnPlane(rate,Direction);
                }
            }
        }

        enum Part { Fringe, Curl, End, Side, Nape, Back, Bangs, Temple, Mantle }
        enum Strand { Other, FringeWisp, FringeCenter, FringeBrow, FringeLeft, EndP, EndM }

        sealed class Lock
        {
            readonly Transform bone;
            public readonly Part part;
            readonly Quaternion rest;
            readonly Vector3 localPoint, localPosition, restPoint;
            readonly float omega, damping, inertia, pull, limit, side;
            readonly bool freeTip;
            readonly Spring spring = new Spring();
            public readonly Strand strand;
            public Vector3 Deflection { get; private set; }
            public float Motion { get; private set; }
            public Vector3 Tip => bone.TransformPoint(localPoint);
            public Vector3 LastDrawnTip;

            public Lock(Transform bone, Part part, Vector3 point, Transform head,
                        float frequency, float damping, float inertia, float pull, float limit)
            {
                this.bone=bone;
                string name=bone.name;
                strand=name switch
                {
                    "A_FringeWisp" => Strand.FringeWisp,
                    "A_FringeCenter" => Strand.FringeCenter,
                    "A_FringeBrow" => Strand.FringeBrow,
                    "A_FringeLeft" => Strand.FringeLeft,
                    "A_EndP" => Strand.EndP,
                    "A_EndM" => Strand.EndM,
                    _ => Strand.Other
                };
                this.part=part;
                freeTip=part==Part.Fringe && name!="A_Fringe";
                rest=bone.localRotation;
                localPosition=bone.localPosition;
                localPoint=bone.InverseTransformPoint(point);
                restPoint=head.InverseTransformPoint(point);
                omega=frequency*2*Mathf.PI;
                this.damping=damping;
                this.inertia=inertia;
                this.pull=pull;
                this.limit=limit;
                side=Mathf.Sign(point.x-head.position.x);
            }

            public float Apply(Transform head, Quaternion tilt, Quaternion inverseTilt, Vector3 gravity, float dt,
                               in Matrix4x4 toChest, in Matrix4x4 toWorld, Quaternion relativeTilt,float breeze,
                               bool motionReview)
            {
                // Parents are solved first. Reset only this joint, never the
                // tracked head or the animated upstream part of a long curl.
                bone.SetLocalPositionAndRotation(localPosition,rest);
                Vector3 anchor = bone.TransformPoint(localPoint);
                Vector3 pivot=bone.position;
                Vector3 lever = anchor-pivot;
                Vector3 bias = gravity*pull;
                if (breeze!=0) bias+=tilt*new Vector3(breeze,.13f*breeze,0);
                Vector3 delta = spring.Step(anchor,bias,dt,omega,damping,inertia,limit);
                if (freeTip)
                {
                    // The painted falloff bends the free end. Let a lateral swing
                    // lift it slightly and limit inward travel near the eyes.
                    var d=inverseTilt*delta;
                    d.y=.68f*d.y + d.x*d.x/(2*Mathf.Max(.08f,lever.magnitude));
                    d.z=Mathf.Clamp(.18f*d.z,-.003f,.0012f);
                    Deflection=d;
                    bone.position=pivot+tilt*d;
                    if (motionReview) Motion=d.magnitude;
                    return 0;
                }
                if (part==Part.Bangs || part==Part.Temple || part==Part.Mantle)
                {
                    // The painted gradient pins the roots. Slide the outer
                    // fibres tangentially, keeping displacement into the scalp small.
                    Vector3 normal = tilt * (part==Part.Temple ? Vector3.right : Vector3.forward);
                    delta -= normal * (.83f * Vector3.Dot(normal,delta));
                    bone.position=pivot+delta;
                    return 0;
                }
                Vector3 target = pivot+(lever+delta).normalized*lever.magnitude;
                Vector3 reference = head.TransformPoint(restPoint);
                // Shoulder and collar colliders follow the chest. Inertia
                // and gravity remain in world space, even during a lean.
                Vector3 safe = toWorld.MultiplyPoint3x4(Constrain(toChest.MultiplyPoint3x4(target),
                    toChest.MultiplyPoint3x4(reference),relativeTilt));
                bone.rotation = Quaternion.FromToRotation(lever,safe-pivot)*bone.rotation;
                // The weight gradient blends this contact offset out at the
                // roots. Only the lower two groups can slide along the shirt.
                if (part==Part.End || part==Part.Nape || part==Part.Side)
                    bone.position += safe-bone.TransformPoint(localPoint);
                if (!motionReview) return 0;
                if (part==Part.End || part==Part.Fringe)
                    Motion=Vector3.Distance(bone.TransformPoint(localPoint),reference);
                return Vector3.Distance(safe,target);
            }

            Vector3 Constrain(Vector3 p, Vector3 reference, Quaternion tilt)
            {
                if (part==Part.Fringe)
                {
                    Vector3 d = Quaternion.Inverse(tilt)*(p-reference);
                    // Tangential motion over the forehead, with little room
                    // in depth between the bang and the bridge of the nose.
                    d.z = Mathf.Min(d.z,.0015f);
                    return reference+tilt*d;
                }
                if (part==Part.Curl || part==Part.Side)
                {
                    Vector3 d = Quaternion.Inverse(tilt)*(p-reference);
                    // Keep a head-relative clearance at each cheek.
                    d.x = side*Mathf.Max(side*d.x,-.003f);
                    p = reference+tilt*d;
                }
                if (part!=Part.End && part!=Part.Side && part!=Part.Nape) return p;

                // Vertical capsule around the neck, padded by the strand radius.
                Vector3 axis = new Vector3(0,Mathf.Clamp(p.y,.29f,.353f),-.01f);
                Vector3 radial = p-axis;
                float radius = part==Part.End ? .063f : .054f;
                if (radial.sqrMagnitude < radius*radius)
                    p = axis + radial.normalized*radius;

                // Front curls slide over the collar. Rear curls sit above
                // the sloping shoulder, with a smooth falloff beyond its edge.
                if (part==Part.End)
                {
                    float front = -.073f + .54f*(p.y-.277f)
                                + .18f*(Mathf.Abs(p.x)-.055f);
                    if (p.z>front)
                    {
                        Vector3 normal=new Vector3(.18f*Mathf.Sign(p.x),.54f,-1);
                        p+=normal*((p.z-front)/normal.sqrMagnitude);
                    }
                }
                else
                {
                    float edge = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.087f,Mathf.Abs(p.z)));
                    float shoulder = .317f - .23f*Mathf.Max(0,Mathf.Abs(p.x)-.055f);
                    p.y = Mathf.Max(p.y,shoulder-.085f*edge);
                }
                return p;
            }
        }

        public PortraitMotion(Transform root, Transform head, UpperBodyFollow body, bool upperHair, bool wind,
                              bool motionReview)
        {
            this.wind=wind;
            this.motionReview=motionReview;
            this.body=body;
            this.head=head;
            inverseHeadRest=Quaternion.Inverse(head.rotation);
            var nodes = root.GetComponentsInChildren<Transform>(true);
            Transform Find(string prefix)
            {
                foreach (var t in nodes)
                    if (t.name.StartsWith(prefix,StringComparison.Ordinal)) return t;
                throw new InvalidOperationException("Missing A-Original attachment "+prefix);
            }
            stud=Find("OC • 耳钉");
            drop=Find("OC • 银框菱形耳坠");
            if (!stud.IsChildOf(head)) throw new InvalidOperationException("Ear stud lost head binding");
            pendantRest=drop.rotation;
            void Add(Part part, string side, float x, float y, float z,
                     float hz,float damping,float inertia,float pull,float limit)
            {
                var bone=Find("A_"+part+side);
                if (!bone.IsChildOf(head)) throw new InvalidOperationException("Unbound "+bone.name);
                hair.Add(new Lock(bone,part,root.position+new Vector3(x,y,z),head,
                                  hz,damping,inertia,pull,limit));
            }
            // Five independent anchors, each with its own velocity and damping.
            // The longer centre strand trails the short brow and raised sweep.
            if (upperHair)
            {
                Add(Part.Fringe,"Center",.030f,.394f,-.112f, 1.72f,.40f,1.20f,.010f,.015f);
                Add(Part.Fringe,"Left",-.113f,.410f,-.077f, 2.28f,.39f,1.15f,.009f,.012f);
                Add(Part.Fringe,"Brow",.084f,.434f,-.105f, 2.94f,.34f,1.32f,.007f,.010f);
                Add(Part.Fringe,"Sweep",.133f,.468f,-.071f, 2.03f,.33f,1.44f,.012f,.018f);
                Add(Part.Fringe,"Wisp",.102f,.468f,-.101f, 2.58f,.27f,1.57f,.011f,.019f);
                Add(Part.Bangs,"",.024f,.503f,-.118f, 4.4f,.59f,.43f,.0018f,.0026f);
                Add(Part.Mantle,"",0,.495f,.100f, 3.8f,.63f,.39f,.0016f,.0023f);
            }
            else
                Add(Part.Fringe,"",.030f,.395f,-.112f, 4.1f,.60f,.30f,.004f,.006f);
            foreach (int s in new[]{1,-1})
            {
                string id=s>0?"P":"M";
                if (upperHair)
                    Add(Part.Temple,id,s*.117f,.497f,.019f, 4.1f,.58f,.42f,.0018f,.0028f);
                Add(Part.Curl,id,s*.076f,.347f,-.052f, 3.5f,.56f,.33f,.012f,.008f);
                Add(Part.End,id,s*.056f,.277f,s>0?-.082f:-.088f, 2.55f,.43f,.48f,.025f,.017f);
                Add(Part.Side,id,s*.113f,.335f,-.025f, 3.1f,.49f,.46f,.018f,.012f);
                Add(Part.Nape,id,s*.081f,.319f,.022f, 2.8f,.53f,.40f,.015f,.012f);
                Add(Part.Back,id,s*.072f,.356f,.069f, 3.7f,.62f,.29f,.009f,.007f);
            }
            Debug.Log($"OC motion: joints={hair.Count} stud={stud.position:F5} pivot={drop.position:F5} curl={Find("A_CurlP").position:F5}");
            Apply(0);
        }

        // Only sampled in idle mode. Test the actual spring endpoints so the
        // hair can trigger a redraw independently of the head and breathing.
        public bool HairMoved(float tolerance)
        {
            foreach (var joint in hair)
                if ((joint.Tip-joint.LastDrawnTip).sqrMagnitude > tolerance*tolerance) return true;
            return false;
        }

        public void RememberHair()
        {
            foreach (var joint in hair) joint.LastDrawnTip=joint.Tip;
        }

        public void Apply(float dt)
        {
            Quaternion tilt=head.rotation*inverseHeadRest;
            Vector3 forward=Vector3.ProjectOnPlane(tilt*Vector3.forward,Vector3.up);
            var pivot=stud.position;
            pendant.Hang(pivot,tilt,dt);
            Quaternion heading=Quaternion.LookRotation(forward,Vector3.up);
            drop.SetPositionAndRotation(pivot,
                Quaternion.FromToRotation(Vector3.down,pendant.Direction)*heading*pendantRest);
            if (motionReview) Correction=Ends=Fringe=0;
            var toChest=body.WorldToChest;
            var toWorld=toChest.inverse;
            var relativeTilt=toChest.rotation*tilt;
            var inverseTilt=Quaternion.Inverse(tilt);
            var gravity=Vector3.down-tilt*Vector3.down;
            var shade=Vector4.zero;
            clock=(clock+dt)%10000;
            float still=wind && dt>0 ? 1-Mathf.Clamp01(Quaternion.Angle(lastTilt,tilt)/(dt*72f)) : 0;
            lastTilt=tilt;
            float air=.0009f*still*(Mathf.Sin(2.14f*clock)+.43f*Mathf.Sin(3.76f*clock));
            Breeze=air;
            foreach (var joint in hair)
            {
                float push=0;
                if (wind)
                {
                    switch(joint.strand)
                    {
                        case Strand.FringeWisp: push=air; break;
                        case Strand.FringeCenter: push=.37f*air; break;
                        case Strand.FringeBrow: push=.55f*air; break;
                        case Strand.EndP: push=.86f*air; break;
                        case Strand.EndM: push=still*.00093f*Mathf.Sin(2.06f*clock+.89f); break;
                    }
                }
                float correction=joint.Apply(head,tilt,inverseTilt,gravity,dt,toChest,toWorld,relativeTilt,push,motionReview);
                if (joint.strand==Strand.FringeCenter) { shade.x=joint.Deflection.x; shade.y=joint.Deflection.y; }
                else if (joint.strand==Strand.FringeLeft) shade.z=joint.Deflection.x;
                else if (joint.strand==Strand.FringeBrow) shade.w=joint.Deflection.x;
                if (!motionReview) continue;
                Correction=Mathf.Max(Correction,correction);
                if (joint.part==Part.Fringe) Fringe=Mathf.Max(Fringe,joint.Motion);
                if (joint.part==Part.End) Ends=Mathf.Max(Ends,joint.Motion);
            }
            Shadow=shade;
        }
    }
}
