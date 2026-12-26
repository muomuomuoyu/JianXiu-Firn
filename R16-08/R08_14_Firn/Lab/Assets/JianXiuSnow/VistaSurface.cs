using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace JianXiu.Snow {
    internal sealed class VistaSurface : IDisposable {
        ComputeShader cs;
        Mesh mesh;
        ComputeBuffer data,faces,sections;
        int sectionCount,fillet,joinNormals;
        GraphicsBuffer vertices,indices,args;
        int wideStart,wideFaces;
        int nf,nv,build,normal,select,clear;
        internal GraphicsBuffer Envelope=>vertices;
        internal int RoofCount {get;private set;}
        public byte[] Coverage {get; private set;}
        public float ApproachHeight {get; private set;}
        public float LandingHeight {get; private set;}
        public void ReleaseClaims()=>Coverage=null;

        public static VistaSurface Open(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds){
            if(!File.Exists(path))return null;
            var instance=new VistaSurface();
            try{instance.Init(path,digest,n,bed,bounds);return instance;}
            catch{instance.Dispose();throw;}
        }
        void Init(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds){
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.ReadUInt32()!=0x3856584au||r.ReadInt32()!=n)throw new InvalidDataException("Invalid vista header");
            nv=r.ReadInt32();nf=r.ReadInt32();
            int nr=r.ReadInt32(),rf=r.ReadInt32();RoofCount=nr;
            int floor=r.ReadInt32(),fo=r.ReadInt32();
            wideStart=floor;wideFaces=fo;
            if(floor<nr||floor>nv||fo<rf||fo>nf||nv<1||nv>n||nf<1||nf>6000000||nr<1||nr>nv||rf<1||rf>nf||
                r.BaseStream.Length!=64L+n+32L*nv+12L*nf)throw new InvalidDataException("Invalid vista dimensions");
            var signature=r.ReadBytes(32);
            for(int i=0;i<32;i++)if(signature[i]!=digest.Value[i])throw new InvalidDataException("Rebake vista bindings");
            Coverage=r.ReadBytes(n);
            // The continuous solid consumes ownership and the two elevations.
            // There is no Vista draw or vertex consumer on these routes.
            bool rolesOnly=MeshCatchment.LiveHall||MeshCatchment.ClimateOnly;
            if(!rolesOnly){data=SnowInput.Load(r,8*nv);faces=SnowInput.Load(r,3*nf);}
            using(var f=new BinaryReader(File.OpenRead(path+".steps"))){
                if(f.ReadUInt32()!=0x3950584au||f.ReadInt32()!=nv)throw new InvalidDataException("Stale step binding");
                sectionCount=f.ReadInt32();
                if(sectionCount<1||sectionCount>floor/6||f.ReadInt32()!=floor||f.BaseStream.Length!=80L+52L*sectionCount)
                    throw new InvalidDataException("Invalid section table");
                for(int i=0;i<32;i++)if(f.ReadByte()!=signature[i])throw new InvalidDataException("Rebake step sections");
                f.ReadBytes(32); // model hash checked by the scene adapter
                // The first cross-section reports the approach elevation in world metres.
                // Include cells under the overlap strip as well as exposed paving.
                long begin=f.BaseStream.Position;f.BaseStream.Position=begin+24;
                ApproachHeight=f.ReadSingle();
                if(float.IsNaN(ApproachHeight)||float.IsInfinity(ApproachHeight))throw new InvalidDataException("Invalid approach");
                f.BaseStream.Position=begin+52L*(sectionCount-1)+24;
                LandingHeight=f.ReadSingle()+f.ReadSingle();
                if(!(LandingHeight>ApproachHeight)||float.IsInfinity(LandingHeight))throw new InvalidDataException("Invalid landing");
                if(rolesOnly){
                    Debug.Log($"SNOW_VISTA_ROLES_ONLY bytes={64L*nv+24L*nf}");
                    return;
                }
                f.BaseStream.Position=begin;
                sections=SnowInput.Load(f,sectionCount*13);
            }
            mesh=new Mesh{name="Live roof courses and apron",indexFormat=IndexFormat.UInt32};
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
            cs=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/Vista"));
            build=cs.FindKernel("Build");normal=cs.FindKernel("Shade");select=cs.FindKernel("Compact");clear=cs.FindKernel("Zero");
            joinNormals=cs.FindKernel("JoinedTangents");
            cs.SetBuffer(joinNormals,"Section",sections);cs.SetBuffer(joinNormals,"Data",data);cs.SetBuffer(joinNormals,"Vertex",vertices);
            fillet=cs.FindKernel("Nosing");
            cs.SetBuffer(fillet,"Section",sections);cs.SetBuffer(fillet,"Data",data);cs.SetBuffer(fillet,"Vertex",vertices);
            cs.SetInt("SectionCount",sectionCount);
            cs.SetInt("Count",nv);cs.SetInt("FaceCount",nf);
            cs.SetInt("FloorStart",floor);cs.SetInt("FloorFaces",fo);
            cs.SetInt("RoofCount",nr);cs.SetFloat("Join",PowderContactMaterial.JoinDepth);
            foreach(int k in new[]{build,normal,select})cs.SetBuffer(k,"Vertex",vertices);
            cs.SetBuffer(build,"Data",data);cs.SetBuffer(normal,"Data",data);
            cs.SetBuffer(select,"Faces",faces);cs.SetBuffer(select,"Indices",indices);
            cs.SetBuffer(clear,"Args",args);cs.SetBuffer(select,"Args",args);
            Debug.Log($"VISTA {nv} vertices {nf} triangles {nr} roof bindings");
        }
        public void Form(ComputeBuffer stock,ComputeBuffer included,bool limited,float blend,bool wide){
            cs.SetInt("Limited",limited?1:0);cs.SetInt("Wide",wide?1:0);cs.SetFloat("Blend",blend);
            cs.SetBuffer(build,"Included",included);
            cs.SetBuffer(build,"Stock",stock);
            cs.Dispatch(clear,1,1,1);
            cs.Dispatch(build,((wide?nv:wideStart)+127)/128,1,1);
            cs.SetBuffer(fillet,"Stock",stock);cs.SetBuffer(fillet,"Included",included);
            cs.Dispatch(fillet,(sectionCount+63)/64,1,1);
            cs.Dispatch(normal,(wideStart+127)/128,1,1);
            cs.Dispatch(joinNormals,(sectionCount+63)/64,1,1);
            cs.Dispatch(select,((wide?nf:wideFaces)+127)/128,1,1);
        }
#if UNITY_EDITOR
        internal void InspectProfile(string file){
            var read=AsyncGPUReadback.Request(vertices,wideStart*32,0);
            read.WaitForCompletion();
            if(read.hasError)throw new IOException("Unable to read snow section");
            File.WriteAllBytes(file,read.GetData<byte>().ToArray());
        }
#endif
        public void Submit(RenderParams rp,bool film=false){
            Graphics.RenderMeshIndirect(rp,mesh,args,film?1:2);
        }
        public void Dispose(){
            sections?.Dispose();data?.Dispose();faces?.Dispose();
            vertices?.Dispose();indices?.Dispose();args?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
            if(cs)UnityEngine.Object.Destroy(cs);
        }
    }
}