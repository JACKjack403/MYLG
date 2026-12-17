using UnityEngine;

namespace OCLive
{
    // The FBX is authored facing the portrait camera after scene rotation.
    // Store the measured jaw contour in head space once, then follow the
    // animated bone without baking the skinned mesh or rendering a shadow map.
    internal sealed class PortraitLighting
    {
        static readonly int Chin = Shader.PropertyToID("_Chin");
        static readonly int Sides = Shader.PropertyToID("_JawSides");
        static readonly int WorldToPortrait = Shader.PropertyToID("_WorldToPortrait");
        static readonly int WorldToRest = Shader.PropertyToID("_WorldToRest");
        static readonly int Catchlight=Shader.PropertyToID("_Catchlight");
        static readonly int Fringe=Shader.PropertyToID("_Fringe");
        const float FringeShadowStrength = .12f;
        static readonly int Shade=Shader.PropertyToID("_FringeStrength");
        readonly Transform head;
        readonly UpperBodyFollow body;
        readonly Renderer neck, face, jaw;
        readonly MaterialPropertyBlock neckProperties = new MaterialPropertyBlock();
        readonly MaterialPropertyBlock faceProperties;
        readonly bool stock;
        readonly Matrix4x4 restFromHead;
        readonly Vector3 chin, left, right;
        Matrix4x4 lastChest, lastHead, lastInverseHead;
        Vector4 lastCatchlight, lastFringe;
        bool initialized, lastShadow;

        public PortraitLighting(Transform root, Transform head, Renderer neck, Renderer face, Renderer jaw, UpperBodyFollow body)
        {
            this.body = body;
            this.head = head;
            this.neck = neck;
            this.face = face;
            this.jaw = jaw;
            stock = Application.isEditor ||
                System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"--stock-render") >= 0;
            faceProperties = stock ? neckProperties : new MaterialPropertyBlock();
            // Keep the original shaders and stencil state. Caching has no material side effects.
            Debug.Log($"MYLG render stock={stock} shader=original");
            var worldToPortrait = Matrix4x4.Translate(-root.position);
            restFromHead = worldToPortrait * head.localToWorldMatrix;
            var headFromRest = restFromHead.inverse;
            chin = headFromRest.MultiplyPoint3x4(new Vector3(0,.33105f,-.09385f));
            left = headFromRest.MultiplyPoint3x4(new Vector3(-.047f,.3592f,-.0682f));
            right = headFromRest.MultiplyPoint3x4(new Vector3(.047f,.3592f,-.0682f));
            Apply();
        }

        public void Apply(Vector2 gaze=default, Vector4 fringe=default, bool eyes=false, bool shadow=false)
        {
            // Equals compares components exactly. Approximate Unity == tests
            // would swallow small changes from breathing or eye tracking.
            bool full=stock || !initialized;
            var chest=body.WorldToChest;
            var pose=head.localToWorldMatrix;
            var inverse=head.worldToLocalMatrix;
            bool chestChanged=full || !chest.Equals(lastChest);
            bool neckChanged=chestChanged || !pose.Equals(lastHead);
            bool restChanged=full || !inverse.Equals(lastInverseHead);
            if (neckChanged)
            {
                var relative=chest*pose;
                var tip=relative.MultiplyPoint3x4(chin);
                var l=relative.MultiplyPoint3x4(left);
                var r=relative.MultiplyPoint3x4(right);
                float lift=Mathf.InverseLerp(.304f,.367f,tip.y);
                if (chestChanged) neckProperties.SetMatrix(WorldToPortrait,chest);
                neckProperties.SetVector(Chin,new Vector4(tip.x,tip.y,lift,0));
                neckProperties.SetVector(Sides,new Vector4(l.x,l.y,r.x,r.y));
                lastChest=chest;
                lastHead=pose;
            }
            if (restChanged)
            {
                faceProperties.SetMatrix(WorldToRest,restFromHead*inverse);
                lastInverseHead=inverse;
            }
            if (neckChanged) neck.SetPropertyBlock(neckProperties);

            var light=Vector4.zero;
            if (eyes)
            {
                var direction=restFromHead.MultiplyVector(head.InverseTransformDirection(Vector3.back));
                light=new Vector4(Mathf.Clamp(direction.x*.0042f-gaze.x*.0016f,-.0032f,.0032f),
                                  Mathf.Clamp(direction.y*.0036f-gaze.y*.0012f,-.0026f,.0026f),1,0);
            }
            bool eyeChanged=full || !light.Equals(lastCatchlight);
            bool fringeChanged=full || !fringe.Equals(lastFringe);
            bool shadowChanged=full || shadow!=lastShadow;
            if (eyeChanged) faceProperties.SetVector(Catchlight,light);
            if (fringeChanged) faceProperties.SetVector(Fringe,fringe);
            if (shadowChanged) faceProperties.SetFloat(Shade,shadow ? FringeShadowStrength : 0);
            if (restChanged || eyeChanged || fringeChanged || shadowChanged)
            {
                face.SetPropertyBlock(faceProperties);
                if (jaw) jaw.SetPropertyBlock(faceProperties);
                lastCatchlight=light;
                lastFringe=fringe;
                lastShadow=shadow;
            }
            initialized=true;
        }
    }
}
