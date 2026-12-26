using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104 {
    // Render-only index sets. The snow supports, camera controls, near mesh
    // and material assignments stay on the original production geometry.
    internal sealed class GalleryDistance : IDisposable {
        readonly BinaryReader reader;
        readonly Dictionary<Mesh,Mesh> lower=new();
        readonly List<(MeshFilter filter,Mesh high,Mesh low,Bounds bounds)> visible=new();
        readonly List<Object> owned;
        readonly bool enabled;
        bool[] coarse;
        bool initialized,wholeFar;
        public bool Cut { get; private set; }
        Vector3 lastEye;
        public GalleryDistance(List<Object> objects,TextAsset source,int templates){
            owned=objects;
            string path=Path.Combine(Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets"),"SnowLayers/Gallery.bin.far");
            enabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-full104")<0&&File.Exists(path);
            if(!enabled)return;
            using var sha=SHA256.Create();
            using var packed=new Abb104.PackedMeshStream(source);
            var hash=sha.ComputeHash(packed);
            reader=new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
            if(reader.ReadUInt32()!=0x3446584a||reader.ReadInt32()!=templates)throw new InvalidDataException("LOD layout");
            foreach(byte b in hash)if(b!=reader.ReadByte())throw new InvalidDataException("LOD geometry mismatch");
        }
        public int[][] Read(int[][] faces,int vertices){
            if(!enabled)return null;
            if(reader.ReadInt32()!=faces.Length)throw new InvalidDataException("LOD materials");
            int[][] result=null;
            for(int i=0;i<faces.Length;i++){
                int count=reader.ReadInt32();
                if(count==0)continue;
                if(count<=0||count%3!=0||count>faces[i].Length)throw new InvalidDataException("LOD count");
                result??=(int[][])faces.Clone();
                int[] part=new int[count];
                Buffer.BlockCopy(reader.ReadBytes(count*4),0,part,0,count*4);
                foreach(int v in part)if((uint)v>=(uint)vertices)throw new InvalidDataException("LOD index");
                result[i]=part;
            }
            return result;
        }
        public void Add(Mesh original,int[][] groups,IList<Vector3> pos,IList<Vector3> normals,IList<Vector2> uv,IList<Vector4> tangents){
            if(groups==null||!enabled)return;
            var map=new int[pos.Count];
            var p=new List<Vector3>();var n=new List<Vector3>();var st=new List<Vector2>();var basis=new List<Vector4>();
            var dst=new Mesh{name=original.name+" · 远",hideFlags=HideFlags.HideAndDontSave};
            var reduced=new int[groups.Length][];
            for(int g=0;g<groups.Length;g++){
                var src=groups[g];var idx=new int[src.Length];
                for(int j=0;j<src.Length;j++){
                    int k=src[j];
                    if(map[k]==0){
                        p.Add(pos[k]);n.Add(normals[k]);map[k]=p.Count;
                        if(uv!=null)st.Add(uv[k]);
                        if(tangents!=null)basis.Add(tangents[k]);
                    }
                    idx[j]=map[k]-1;
                }
                reduced[g]=idx;
            }
            dst.indexFormat=p.Count<65535?IndexFormat.UInt16:IndexFormat.UInt32;
            dst.SetVertices(p);dst.SetNormals(n);
            if(st.Count>0)dst.SetUVs(0,st);
            if(basis.Count>0)dst.SetTangents(basis);
            dst.subMeshCount=groups.Length;
            for(int g=0;g<groups.Length;g++)dst.SetTriangles(reduced[g],g,false);
            dst.bounds=original.bounds;dst.OptimizeIndexBuffers();dst.UploadMeshData(true);
            owned.Add(dst);lower.Add(original,dst);
        }
        public void Register(Transform parent){
            if(!enabled)return;
            if(reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException("Trailing LOD data");
            reader.Dispose();
            foreach(var filter in parent.GetComponentsInChildren<MeshFilter>(true)){
                var high=filter.sharedMesh;
                if(high&&lower.TryGetValue(high,out var low)&&filter.TryGetComponent<Renderer>(out var renderer))
                    visible.Add((filter,high,low,renderer.bounds));
            }
            Debug.Log($"DISTANCE {visible.Count} renderers, {lower.Count} shared meshes");
            lower.Clear();
            coarse=new bool[visible.Count];
        }
        public bool Update(Camera eye,Bounds hall){
            if(!enabled||coarse==null)return false;
            Vector3 p=eye.transform.position;
            bool far=hall.SqrDistance(p)>17f*17f;
            if(initialized&&((wholeFar&&far)||(lastEye-p).sqrMagnitude<.25f))return false;
            Cut=!initialized||(p-lastEye).sqrMagnitude>9;
            initialized=true;lastEye=p;wholeFar=far;
            // Static architecture. Restore the actual components around
            // the lens, leaving distant facades and hidden rafters resident
            // at their cheaper level. The overlap prevents boundary chatter.
            int swaps=0;
            for(int i=0;i<visible.Count;i++){
                var e=visible[i];
                float radius=coarse[i]?13.5f:16f;
                bool next=far||e.bounds.SqrDistance(p)>radius*radius;
                if(next==coarse[i])continue;
                coarse[i]=next;
                e.filter.sharedMesh=next?e.low:e.high;
                swaps++;
            }
            Cut|=swaps>256;
            return swaps!=0;
        }
        public void Dispose()=>reader?.Dispose();
    }
}