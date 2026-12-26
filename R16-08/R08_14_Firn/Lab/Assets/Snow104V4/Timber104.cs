using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104{
    // Bake each existing renderer's UV translation into UV0. Preserve every
    // indexed triangle, authored normal, tangent sign and material. Stream
    // bounded groups so Play Mode does not need another full model in RAM.
    internal sealed class Timber104{
        const int Capacity=64000;
        readonly List<Vector3> p=new(Capacity),n=new(Capacity);
        readonly List<Vector4> t=new(Capacity);
        readonly List<Vector2> uv=new(Capacity);
        readonly List<int> indices=new(Capacity*2);
        readonly List<int> reduced=new();
        GalleryDistance distance;
        readonly List<Object> owned;
        readonly Transform parent;
        readonly Material material;
        public int draws,triangles;
        public Timber104(Transform tr,Material mat,List<Object> objects){parent=tr;material=mat;owned=objects;}
        public void Append(Matrix4x4 m,Vector4 offset,Vector3[] pos,Vector3[] normal,Vector4[] tangent,
            Vector2[] tex,int[] faces,int[] remap,GalleryDistance range,int[] coarse){
            if(p.Count+pos.Length>Capacity)Flush();
            distance=range;
            var it=m.inverse.transpose;
            var shift=new Vector2(offset.z,offset.w);
            System.Array.Fill(remap,-1);
            foreach(int j in faces){
                if(remap[j]==-1){
                    remap[j]=p.Count;p.Add(m.MultiplyPoint3x4(pos[j]));
                    n.Add(it.MultiplyVector(normal[j]).normalized);
                    Vector3 dir=m.MultiplyVector(tangent[j]).normalized;
                    t.Add(new Vector4(dir.x,dir.y,dir.z,tangent[j].w));uv.Add(tex[j]+shift);
                }
                indices.Add(remap[j]);
            }
            if(distance!=null)foreach(int j in coarse??faces)reduced.Add(remap[j]);
        }
        public void Flush(){
            if(indices.Count==0)return;
#if UNITY_EDITOR_WIN
            JianXiu.R16.StormAir.BeforeStormAllocation?.Invoke(2304);
#endif
            var mesh=new Mesh{name="104 "+material.name+" "+draws,hideFlags=HideFlags.HideAndDontSave,
                indexFormat=p.Count>=65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(p);mesh.SetNormals(n);mesh.SetTangents(t);mesh.SetUVs(0,uv);
            mesh.SetTriangles(indices,0,true);mesh.UploadMeshData(true);owned.Add(mesh);
            if(distance!=null&&reduced.Count<indices.Count)
                distance.Add(mesh,new[]{reduced.ToArray()},p,n,uv,t);
            reduced.Clear();
            var go=new GameObject(mesh.name){layer=Opaque104.Layer,hideFlags=HideFlags.HideAndDontSave};
            go.transform.SetParent(parent,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mr=go.AddComponent<MeshRenderer>();mr.sharedMaterial=material;
            mr.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
            triangles+=indices.Count/3;draws++;
            p.Clear();n.Clear();t.Clear();uv.Clear();indices.Clear();
        }
    }
}