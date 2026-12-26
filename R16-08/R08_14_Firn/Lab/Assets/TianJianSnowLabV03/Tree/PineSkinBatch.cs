using System;
using System.Collections.Generic;
using UnityEngine;

namespace TianJian.SnowLabV3
{
    // Merge rigid shoot meshes once. The existing hinge transforms drive a single bone per vertex on the GPU.
    // Quiescent and flexing boughs use the same positions, normals, triangles and materials as separate draws.
    internal sealed class PineSkinBatch
    {
        readonly PineMesh merged=new PineMesh();
        readonly List<BoneWeight> weights=new List<BoneWeight>();
        readonly List<Matrix4x4> binds=new List<Matrix4x4>();
        readonly List<Transform> bones=new List<Transform>();
        internal void Append(PineMesh source,Transform hinge,Transform root)
        {
            var toRoot=root.worldToLocalMatrix*hinge.localToWorldMatrix;
            var normalToRoot=toRoot.inverse.transpose;
            var bone=new BoneWeight{boneIndex0=bones.Count,weight0=1f};
            int offset=merged.pos.Count;
            for(int i=0;i<source.pos.Count;i++){
                merged.Vertex(toRoot.MultiplyPoint3x4(source.pos[i]),normalToRoot.MultiplyVector(source.normals[i]).normalized,source.uv[i]);
                weights.Add(bone);
            }
            foreach(int i in source.indices)merged.indices.Add(offset+i);
            binds.Add(hinge.worldToLocalMatrix*root.localToWorldMatrix);bones.Add(hinge);
        }
        internal GameObject Create(string label,Transform root,Material material,Action<UnityEngine.Object> own,float canopyHeight)
        {
            var mesh=new Mesh{name=label};merged.Write(mesh);mesh.bindposes=binds.ToArray();mesh.boneWeights=weights.ToArray();own(mesh);
            var go=new GameObject(label);go.transform.SetParent(root,false);
            var r=go.AddComponent<SkinnedMeshRenderer>();r.rootBone=root;r.bones=bones.ToArray();
            r.quality=SkinQuality.Bone1;r.sharedMesh=mesh;r.sharedMaterial=material;r.updateWhenOffscreen=false;
            var bound=mesh.bounds;bound.Expand(new Vector3(canopyHeight*.43f,canopyHeight*.40f,canopyHeight*.43f));
            r.localBounds=bound;return go;
        }
    }
}
