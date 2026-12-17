using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace OCLive
{
    // Build the envelope at import time, with no need to retain readable FBX buffers in the player.
    static class BuildHairBounds
    {
        public static void Write(GameObject model)
        {
            var all=new Dictionary<Transform,Dictionary<Vector3Int,Bounds>>();
            int vertices=0,parts=0,boxCount=0;
            foreach (var hair in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!ExtremeHairBounds.IsHair(hair.name)) continue;
                var mesh=hair.sharedMesh;
                if (mesh.blendShapeCount!=0) throw new InvalidOperationException("Update hair bounds for blendshapes");
                var v=mesh.vertices;
                var bind=mesh.bindposes;
                var bones=hair.bones;
                var weights=mesh.GetAllBoneWeights();
                var counts=mesh.GetBonesPerVertex();
                if (v.Length==0 || counts.Length!=v.Length) throw new InvalidOperationException(hair.name);
                int index=0;
                for(int i=0;i<v.Length;i++)
                {
                    // The grid only partitions points. Stored bounds are in local bone space.
                    var cell=Vector3Int.FloorToInt(hair.transform.TransformPoint(v[i])/.029f);
                    if (counts[i]==0) throw new InvalidOperationException("Unweighted hair");
                    for (int j=0;j<counts[i];j++)
                    {
                        var w=weights[index++];
                        if (w.weight<=0) continue;
                        var bone=bones[w.boneIndex];
                        if (!all.TryGetValue(bone,out var cells))
                            all.Add(bone,cells=new Dictionary<Vector3Int,Bounds>());
                        var p=bind[w.boneIndex].MultiplyPoint3x4(v[i]);
                        if (cells.TryGetValue(cell,out var box)) box.Encapsulate(p);
                        else box=new Bounds(p,Vector3.zero);
                        cells[cell]=box;
                    }
                }
                vertices+=v.Length;
                parts++;
            }
            if (parts!=2 || all.Count==0) throw new InvalidOperationException("Missing portrait hair layers");
            const string path="Assets/OCLive/Resources/"+ExtremeHairBounds.Key+".asset";
            var asset=AssetDatabase.LoadAssetAtPath<ExtremeHairBounds>(path);
            if (!asset) asset=ScriptableObject.CreateInstance<ExtremeHairBounds>();
            var unique=new HashSet<string>();
            var result=new List<ExtremeHairBounds.Cluster>();
            foreach (var entry in all)
            {
                if (!unique.Add(entry.Key.name)) throw new InvalidOperationException("Duplicate hair bone");
                var boxes=new Bounds[entry.Value.Count];
                entry.Value.Values.CopyTo(boxes,0);
                result.Add(new ExtremeHairBounds.Cluster {bone=entry.Key.name, boxes=boxes});
                boxCount+=boxes.Length;
            }
            asset.clusters=result.ToArray();
            if (!AssetDatabase.Contains(asset)) AssetDatabase.CreateAsset(asset,path);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log($"MYLG hair coverage {parts} meshes, {vertices} vertices, {all.Count} bones, {boxCount} boxes");
        }
    }
}
