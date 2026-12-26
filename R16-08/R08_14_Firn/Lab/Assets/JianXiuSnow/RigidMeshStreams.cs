using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow
{
    // Opt-in for opaque, constant-colour, isotropic objects only. Textured
    // finishes, normal mapping, UV animation and skinned meshes bypass it.
    internal static class RigidMeshStreams
    {
        // Reuse a single table while importing a gallery. The tangent basis
        // is an input to equality, never regenerated on the compact mesh.
        internal sealed class MappedIndexer
        {
            int[] buckets=System.Array.Empty<int>(), remap=System.Array.Empty<int>();
            public long vertexBytes, indexBytes;
            public int compacted;
            static int Bits(float f)=>System.BitConverter.SingleToInt32Bits(f);
            static bool Same(Vector3 a,Vector3 b)=>Bits(a.x)==Bits(b.x)&&Bits(a.y)==Bits(b.y)&&Bits(a.z)==Bits(b.z);
            static bool Same(Vector2 a,Vector2 b)=>Bits(a.x)==Bits(b.x)&&Bits(a.y)==Bits(b.y);
            static bool Same(Vector4 a,Vector4 b)=>Bits(a.x)==Bits(b.x)&&Bits(a.y)==Bits(b.y)&&Bits(a.z)==Bits(b.z)&&Bits(a.w)==Bits(b.w);
            static uint Key(Vector3 p,Vector3 n,Vector2 u,Vector4 t){
                unchecked {
                    uint x=(uint)Bits(p.x)*0x9e3779b9u^(uint)Bits(p.y)*0x85ebca6bu^(uint)Bits(p.z)*0xc2b2ae35u;
                    x^=(uint)Bits(n.x)*0x27d4eb2du^(uint)Bits(u.x)*0x165667b1u^(uint)Bits(t.x)*0x846ca68bu;
                    x^=x>>16;x*=0x7feb352du;return x^(x>>15);
                }
            }
            internal int Compact(Vector3[] p,Vector3[] n,Vector2[] uv,Vector4[] tangents,int[][] groups){
                int count=p.Length,capacity=8;
                if(count!=n.Length||count!=uv.Length||count!=tangents.Length)
                    throw new System.IO.InvalidDataException("Incompatible rigid mesh streams");
                while(capacity<count+count/2)capacity=checked(capacity*2);
                if(buckets.Length<capacity)buckets=new int[capacity];
                else System.Array.Clear(buckets,0,capacity);
                if(remap.Length<count)remap=new int[capacity];
                int unique=0,mask=capacity-1;
                for(int i=0;i<count;i++){
                    int h=(int)(Key(p[i],n[i],uv[i],tangents[i])&(uint)mask);
                    int j;
                    while((j=buckets[h]-1)>=0){
                        if(Same(p[i],p[j])&&Same(n[i],n[j])&&Same(uv[i],uv[j])&&Same(tangents[i],tangents[j]))break;
                        h=(h+1)&mask;
                    }
                    if(j<0){
                        j=unique++;buckets[h]=j+1;
                        if(i!=j){p[j]=p[i];n[j]=n[i];uv[j]=uv[i];tangents[j]=tangents[i];}
                    }
                    remap[i]=j;
                }
                if(unique<count)foreach(var part in groups)
                    for(int i=0;i<part.Length;i++)part[i]=remap[part[i]];
                return unique;
            }
            // Called after UV repair, carving and creation of independent
            // distance geometry. No face reordering or per-instance cost.
            public void Upload(Mesh mesh,Vector3[] p,Vector3[] n,Vector2[] uv,Vector4[] tangents,int[][] groups){
                if(tangents.Length!=p.Length || mesh.vertexCount!=p.Length)return;
                int count=Compact(p,n,uv,tangents,groups);
                if(count==p.Length)return;
                compacted++;
                vertexBytes+=(long)(p.Length-count)*mesh.GetVertexBufferStride(0);
                var format=count<65535?IndexFormat.UInt16:IndexFormat.UInt32;
                if(mesh.indexFormat==IndexFormat.UInt32&&format==IndexFormat.UInt16)
                    foreach(var part in groups)indexBytes+=2L*part.Length;
                var bounds=mesh.bounds;
                mesh.Clear(false);mesh.indexFormat=format;
                mesh.SetVertices(p,0,count);mesh.SetNormals(n,0,count);
                mesh.SetUVs(0,uv,0,count);mesh.SetTangents(tangents,0,count);
                mesh.subMeshCount=groups.Length;
                for(int k=0;k<groups.Length;k++)mesh.SetTriangles(groups[k],k,false);
                mesh.bounds=bounds;
            }
        }
        internal static int IndexSolid(Mesh mesh,Vector3[] positions,Vector3[] normals,int[][] triangles)
        {
            var index=new Dictionary<(Vector3,Vector3),int>(positions.Length);
            var p=new List<Vector3>();var n=new List<Vector3>();
            var remap=new int[positions.Length];
            for(int i=0;i<positions.Length;i++){
                var key=(positions[i],normals[i]);
                // ValueTuple uses Vector3.Equals, never the approximate == test.
                if(!index.TryGetValue(key,out int j)){
                    j=p.Count;index.Add(key,j);p.Add(key.Item1);n.Add(key.Item2);
                }
                remap[i]=j;
            }
            mesh.Clear(false);
            mesh.indexFormat=p.Count<65535?IndexFormat.UInt16:IndexFormat.UInt32;
            mesh.SetVertices(p);mesh.SetNormals(n);mesh.subMeshCount=triangles.Length;
            for(int k=0;k<triangles.Length;k++){
                var src=triangles[k];var ids=new int[src.Length];
                for(int j=0;j<ids.Length;j++){
                    int v=src[j];ids[j]=remap[v];
#if UNITY_EDITOR
                    if(!positions[v].Equals(p[ids[j]])||!normals[v].Equals(n[ids[j]]))
                        throw new System.IO.InvalidDataException("Attribute remap changed a triangle");
#endif
                }
                mesh.SetTriangles(ids,k,false);
            }
            mesh.RecalculateBounds();
            // Reorder complete triangles within each material to reuse the GPU
            // post-transform cache. Attribute data and face winding stay intact.
            mesh.OptimizeIndexBuffers();
            return positions.Length-p.Count;
        }
    }
}
