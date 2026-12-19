using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OCLive
{
    // In the standalone portrait scene these garments have a single draw range.
    // Keep its visible middle intact, including index order, vertex data and bounds.
    // Only change the range in memory. The imported FBX stays read-only.
    internal sealed class PortraitCrop
    {
        struct Part
        {
            public Mesh mesh;
            public SubMeshDescriptor whole, middle;
        }

        readonly Camera camera;
        readonly List<Part> parts=new List<Part>();
        readonly Dictionary<Transform,Bounds> boxes=new Dictionary<Transform,Bounds>();
        bool cropped;

        PortraitCrop(Camera camera) { this.camera=camera; }

        public static PortraitCrop Create(Camera camera,SkinnedMeshRenderer[] renderers,bool extreme)
        {
            if (!camera.orthographic || SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)
                return null;
            var crop=new PortraitCrop(camera);
            try
            {
                // These heights just pick candidates in the initial pose. The actual
                // current view, including the close-up's moving lens, decides every draw.
                int count=0;
                foreach (var renderer in renderers)
                    count+=crop.FindRange(renderer,extreme ? .17f : .072f);
                if (count==0) return null;
                crop.Update();
                Debug.Log($"MYLG garment crop: {crop.parts.Count} ranges, {count} candidate triangles, {crop.boxes.Count} bones, active={crop.cropped}");
                return crop;
            }
            catch (Exception e)
            {
                crop.Restore();
                Debug.LogWarning("MYLG using full garment geometry: "+e.Message);
                return null;
            }
        }

        int FindRange(SkinnedMeshRenderer renderer,float limit)
        {
            var mesh=renderer.sharedMesh;
            if (!mesh || !renderer.enabled || mesh.blendShapeCount!=0 || mesh.subMeshCount!=1) return 0;
            switch (renderer.name)
            {
                case "02  珍珠白圆领内搭":
                case "01  蓝皮肩带":
                case "02  肩带深色包边":
                case "03  皮革压线":
                case "门襟横向针脚":
                case "门襟横向针脚.001":
                case "门襟滚条  L":
                case "门襟滚条  R": break;
                default: return 0;
            }
            var mat=renderer.sharedMaterial;
            if (!mat || (mat.shader.name!="OCLive/Matte" &&
                (mat.shader.name!="OCLive/PortraitCloth" || Mathf.Abs(mat.GetFloat("_Width"))>.002f))) return 0;
            var all=mesh.GetSubMesh(0);
            if (all.topology!=MeshTopology.Triangles || all.indexCount%3!=0 ||
                all.baseVertex!=0 || all.indexStart!=0 || mesh.indexFormat!=IndexFormat.UInt16 ||
                mesh.GetVertexAttributeFormat(VertexAttribute.Position)!=VertexAttributeFormat.Float32 ||
                mesh.GetVertexAttributeDimension(VertexAttribute.Position)!=3 ||
                mesh.GetVertexAttributeOffset(VertexAttribute.Position)!=0 ||
                mesh.GetVertexAttributeStream(VertexAttribute.Position)!=0 ||
                mesh.GetVertexBufferStride(0)!=24) return 0;

            // Read the exact input positions and indices once. The player does not
            // retain readable CPU copies, and no buffers are read back in Update.
            var vertices=new Vector3[mesh.vertexCount*2];
            var indices=new ushort[all.indexCount];
            using (var vb=mesh.GetVertexBuffer(0)) vb.GetData(vertices);
            using (var ib=mesh.GetIndexBuffer()) ib.GetData(indices);
            var world=renderer.localToWorldMatrix;
            bool Below(int i) => world.MultiplyPoint3x4(vertices[2*indices[i]]).y<limit;
            int start=0,end=indices.Length;
            while (start<end && Below(start) && Below(start+1) && Below(start+2)) start+=3;
            while (end>start && Below(end-1) && Below(end-2) && Below(end-3)) end-=3;
            int removed=(indices.Length-end+start)/3;
            if (end==start || removed<100) return 0;

            var bones=renderer.bones;
            var bind=mesh.bindposes;
            var weights=mesh.boneWeights;
            var counts=mesh.GetBonesPerVertex();
            if (weights.Length!=mesh.vertexCount || counts.Length!=mesh.vertexCount) return 0;
            var seen=new bool[mesh.vertexCount];
            for (int i=0;i<indices.Length;i++)
            {
                if (i>=start && i<end) continue;
                int v=indices[i];
                if (seen[v]) continue;
                seen[v]=true;
                if (counts[v]<1 || counts[v]>4) return 0;
                var w=weights[v];
                var p=vertices[2*v];
                Include(p,bones,bind,w.boneIndex0,w.weight0);
                Include(p,bones,bind,w.boneIndex1,w.weight1);
                Include(p,bones,bind,w.boneIndex2,w.weight2);
                Include(p,bones,bind,w.boneIndex3,w.weight3);
            }
            var middle=all;
            middle.indexStart=start;
            middle.indexCount=end-start;
            parts.Add(new Part { mesh=mesh,whole=all,middle=middle });
            return removed;
        }

        void Include(Vector3 p,Transform[] bones,Matrix4x4[] bind,int index,float weight)
        {
            if (weight==0) return;
            var bone=bones[index];
            var local=bind[index].MultiplyPoint3x4(p);
            if (boxes.TryGetValue(bone,out var box)) box.Encapsulate(local);
            else box=new Bounds(local,Vector3.zero);
            boxes[bone]=box;
        }

        // Linear skinning forms a convex combination of the bone contributions.
        // All of them must be below the bottom plane with room for the up-to-2 mm
        // expanded contour, pixel coverage and roundoff. Otherwise draw everything.
        public void Update()
        {
            if (!camera.orthographic) { Restore(); return; }
            var view=camera.worldToCameraMatrix;
            float bottom=-camera.orthographicSize-.005f;
            foreach (var item in boxes)
            {
                var m=view*item.Key.localToWorldMatrix;
                var b=item.Value;
                var e=b.extents;
                float top=m.MultiplyPoint3x4(b.center).y+
                    Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z;
                if (!(top<bottom)) { Restore(); return; }
            }
            SetRange(true);
        }

        public void Restore() => SetRange(false);

        void SetRange(bool trim)
        {
            if (cropped==trim) return;
            cropped=trim;
            foreach (var part in parts)
                if (part.mesh) part.mesh.SetSubMesh(0,trim ? part.middle : part.whole,
                    MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        }
    }
}
