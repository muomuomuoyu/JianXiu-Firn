using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace JianXiu.Snow {
    internal sealed class EaveSurface : IDisposable {
        ComputeShader cs;
        Mesh mesh;
        ComputeBuffer data,faces,vg,fg,links;
        int match;
        internal void BindStock(BuildingTransport transport,float pitch)=>transport.BindReceiver(cs,build,pitch);
        internal void BindEnvelope(string path,Lazy<byte[]> digest,VistaSurface surface){
            if(surface==null||!File.Exists(path))return;
            using var f=new BinaryReader(File.OpenRead(path));
            if(f.ReadUInt32()!=0x31475253u||f.ReadInt32()!=nv||f.ReadInt32()!=surface.RoofCount||
               f.ReadInt32()!=1||f.BaseStream.Length!=48L+16L*nv)
                throw new InvalidDataException("Stale roof contact dimensions");
            var signature=f.ReadBytes(32);
            for(int j=0;j<32;j++)if(signature[j]!=digest.Value[j])throw new InvalidDataException("Stale roof graph");
            links=SnowInput.Load(f,nv*4);
            match=cs.FindKernel("MatchEnvelope");
            cs.SetBuffer(match,"SupportMap",links);cs.SetBuffer(match,"Envelope",surface.Envelope);
            cs.SetBuffer(match,"Vertex",vertices);cs.SetBuffer(match,"Groups",vg);
            cs.SetInt("SurfaceCount",surface.RoofCount);
        }
        GraphicsBuffer vertices,indices,args;
        int nf,nv,build,normal,select,clear;
        bool ready,deck;
        Bounds[] chunks;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] clips=new Vector4[6];
        public static EaveSurface Open(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds,GraphicsBuffer parent=null){
            if(!File.Exists(path))return null;
            var instance=new EaveSurface();
            try{instance.Init(path,digest,n,bed,bounds,parent);return instance;}
            catch{instance.Dispose();throw;}
        }
        void Init(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds,GraphicsBuffer parent){
            using var r=new BinaryReader(File.OpenRead(path));
            deck=parent!=null;
            bool backing=path.EndsWith(".under",StringComparison.Ordinal);
            if(r.ReadUInt32()!=(deck?0x3652584au:backing?0x3552584au:0x3452584au)||r.ReadInt32()!=n)throw new InvalidDataException("Invalid eave header");
            nv=r.ReadInt32();nf=r.ReadInt32();
            if(nv<1||nv>n||nf<1||nf>4000000||r.BaseStream.Length!=48L+56L*nv+12L*nf+16L*((nv+127)/128+(nf+127)/128))
                throw new InvalidDataException("Invalid eave dimensions");
            var signature=r.ReadBytes(32);
            for(int i=0;i<32;i++)if(signature[i]!=digest.Value[i])throw new InvalidDataException("Rebake rim bindings");
            data=SnowInput.Load(r,14*nv);faces=SnowInput.Load(r,3*nf);
            // The .rim file is ordered by roof and spatial block. Aggregate
            // the existing conservative 128-sample spheres at load time.
            long mark=r.BaseStream.Position;
            int blocks=(nv+127)/128;
            chunks=new Bounds[(blocks+15)/16];
            for(int i=0;i<blocks;i++){
                var c=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                float radius=r.ReadSingle();
                var box=new Bounds(c+Vector3.up*.60f,Vector3.one*(radius*2)+Vector3.up*1.2f);
                if((i&15)==0)chunks[i>>4]=box;else chunks[i>>4].Encapsulate(box);
            }
            r.BaseStream.Position=mark;
            vg=SnowInput.Load(r,4*((nv+127)/128));fg=SnowInput.Load(r,4*((nf+127)/128));
            mesh=new Mesh{name=deck?"Supported snow · gallery edge":"Supported snow · surveyed tile ends",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;mesh.indexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(nv,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            int capacity=3*nf;
            mesh.SetIndexBufferParams(capacity,IndexFormat.UInt32);
            mesh.subMeshCount=1;
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,capacity){bounds=bounds,vertexCount=nv},MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices);
            mesh.bounds=bounds;mesh.UploadMeshData(true);
            vertices=mesh.GetVertexBuffer(0);indices=mesh.GetIndexBuffer();
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,2,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            cs=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/Eave"));
            build=cs.FindKernel(deck?"Deck":"Build");normal=cs.FindKernel("Shade");select=cs.FindKernel("Compact");clear=cs.FindKernel("Zero");
            cs.SetInt("Count",nv);cs.SetInt("FaceCount",nf);
            cs.SetInt("Backing",backing?1:0);
            cs.SetFloat("Join",PowderContactMaterial.JoinDepth);
            foreach(int k in new[]{build,normal,select})cs.SetBuffer(k,"Vertex",vertices);
            cs.SetBuffer(build,"Data",data);cs.SetBuffer(normal,"Data",data);if(deck)cs.SetBuffer(build,"Parent",parent);
            else cs.SetBuffer(build,"Bed",bed);
            cs.SetBuffer(select,"Faces",faces);cs.SetBuffer(select,"Indices",indices);
            cs.SetBuffer(build,"Groups",vg);cs.SetBuffer(normal,"Groups",vg);cs.SetBuffer(select,"Groups",fg);
            cs.SetBuffer(clear,"Args",args);cs.SetBuffer(select,"Args",args);
            Debug.Log($"EAVE {nv} vertices {nf} triangles");
        }
        public void Form(ComputeBuffer stock,ComputeBuffer included,bool limited,float blend,Camera eye,ComputeBuffer owners,int mask,float guard){
            ready=false;
            if(!eye)return;
            GeometryUtility.CalculateFrustumPlanes(eye.cullingMatrix,planes);
            Vector3 p=eye.transform.position;
            foreach(var box in chunks){
                var expanded=box;expanded.Expand(2f*guard);
                if(box.SqrDistance(p)<=13.5f*13.5f&&GeometryUtility.TestPlanesAABB(planes,expanded)){ready=true;break;}
            }
            if(!ready)return;
            for(int i=0;i<6;i++){
                var n=planes[i].normal;
                clips[i]=new Vector4(n.x,n.y,n.z,planes[i].distance+guard);
            }
            cs.SetVectorArray("ClipPlanes",clips);
            cs.SetVector("Eye",eye.transform.position);cs.SetInt("Limited",limited?1:0);cs.SetFloat("Blend",blend);
            if(!deck)cs.SetBuffer(build,"Stock",stock);
            cs.SetBuffer(build,"Included",included);
            if(!deck)cs.SetBuffer(build,"Owners",owners);
            cs.SetInt("Active",mask);
            cs.Dispatch(clear,1,1,1);
            cs.Dispatch(build,(nv+127)/128,1,1);
            if(!deck)cs.Dispatch(normal,(nv+127)/128,1,1);
            if(links!=null)cs.Dispatch(match,(nv+127)/128,1,1);
            cs.Dispatch(select,(nf+127)/128,1,1);
        }
#if UNITY_EDITOR
        internal void InspectReturns(string file){
            if(!ready)return;
            var req=AsyncGPUReadback.Request(vertices,nv*32,0);
            req.WaitForCompletion();
            if(req.hasError)throw new IOException("Unable to read eave geometry");
            File.WriteAllBytes(file,req.GetData<byte>().ToArray());
        }
#endif
        public void Submit(RenderParams rp,bool film=false){
            if(!ready)return;
            rp.worldBounds=mesh.bounds;rp.shadowCastingMode=ShadowCastingMode.Off;
            Graphics.RenderMeshIndirect(rp,mesh,args,film?1:2);
        }
        public void Dispose(){
            links?.Dispose();data?.Dispose();faces?.Dispose();vg?.Dispose();fg?.Dispose();
            vertices?.Dispose();indices?.Dispose();args?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
            if(cs)UnityEngine.Object.Destroy(cs);
        }
    }
}