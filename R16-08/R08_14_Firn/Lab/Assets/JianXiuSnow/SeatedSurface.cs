using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;
namespace JianXiu.Snow {
    // Additional topology reads the published inventory. It has no precipitation inlet.
    internal sealed class SeatedSurface : IDisposable {
        ComputeShader cs;
        Mesh mesh;
        ComputeBuffer rings,faces,roof,quads,rawDepth,arcDepth;
        int arcs,fair,publish;
        int junction;
        GraphicsBuffer vertices,indices,args;
        int nr,nf,nv,nq,build,normal,roofShape,select,clear;
        bool[] replaced;
        public bool[] Replaced=>replaced;
        public void ReleaseClaims(){replaced=null;}
        public static SeatedSurface Open(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds){
            if(!File.Exists(path))return null;
            var instance=new SeatedSurface();
            try{instance.Init(path,digest,n,bed,bounds);return instance;}
            catch{instance.Dispose();throw;}
        }
        void Init(string path,Lazy<byte[]> digest,int n,ComputeBuffer bed,Bounds bounds){
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.ReadUInt32()!=0x3253584a||r.ReadInt32()!=3||r.ReadInt32()!=n)throw new InvalidDataException("Invalid seat header");
            int claims=r.ReadInt32();
            nr=r.ReadInt32();nf=r.ReadInt32();nv=r.ReadInt32();nq=r.ReadInt32();
            if(claims<1||claims>n||nr<1||nr>2000000||nr%(53*168)!=0||nv<1||nv>n||nf<1||nf>4000000||nq<1||nq>5000000||
               r.BaseStream.Length!=64L+4L*(claims+20L*nr+3L*nf+nv+6L*nq))throw new InvalidDataException("Invalid seat dimensions");
            var signature=r.ReadBytes(32);
            for(int i=0;i<32;i++)if(signature[i]!=digest.Value[i])throw new InvalidDataException("Rebake profile bindings");
            replaced=new bool[n];
            for(int j=0;j<claims;j++)replaced[r.ReadInt32()]=true;
            rings=SnowInput.Load(r,20*nr);faces=SnowInput.Load(r,3*nf);roof=SnowInput.Load(r,nv);quads=SnowInput.Load(r,6*nq);
            mesh=new Mesh{name="Supported snow · eaves and plinths",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;mesh.indexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(nr+nv,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            int capacity=3*nf+6*nq;
            mesh.SetIndexBufferParams(capacity,IndexFormat.UInt32);
            mesh.subMeshCount=1;
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,capacity){bounds=bounds,vertexCount=nr+nv},MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices);
            mesh.bounds=bounds;mesh.UploadMeshData(true);
            vertices=mesh.GetVertexBuffer(0);indices=mesh.GetIndexBuffer();
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,2,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            cs=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/Seated"));
            cs.SetFloat("FilmDepth",PowderContactMaterial.JoinDepth+.00001f);
            build=cs.FindKernel("Collar");normal=cs.FindKernel("Tangents");roofShape=cs.FindKernel("Roof");
            select=cs.FindKernel("Select");clear=cs.FindKernel("Clear");
            cs.SetInt("RingCount",nr);cs.SetInt("FaceCount",nf);cs.SetInt("RoofCount",nv);cs.SetInt("QuadCount",nq);
            rawDepth=new ComputeBuffer(nr,4);junction=cs.FindKernel("Join");
            fair=cs.FindKernel("Fair");publish=cs.FindKernel("Publish");
            foreach(int k in new[]{fair,publish}){
                cs.SetBuffer(k,"Vertex",vertices);cs.SetBuffer(k,"RawDepth",rawDepth);cs.SetBuffer(k,"Rings",rings);
            }
            arcs=cs.FindKernel("SmoothArcs");
            arcDepth=new ComputeBuffer(nr,4);
            cs.SetBuffer(build,"Bed",bed);cs.SetBuffer(build,"RawDepth",rawDepth);cs.SetBuffer(arcs,"RawDepth",rawDepth);
            cs.SetBuffer(arcs,"Rings",rings);
            cs.SetBuffer(arcs,"ArcDepth",arcDepth);cs.SetBuffer(junction,"ArcDepth",arcDepth);
            foreach(int k in new[]{junction,normal,roofShape,select})cs.SetBuffer(k,"Vertex",vertices);
            foreach(int k in new[]{build,junction,normal,select})cs.SetBuffer(k,"Rings",rings);
            cs.SetBuffer(select,"Faces",faces);
            cs.SetBuffer(roofShape,"RoofIds",roof);cs.SetBuffer(roofShape,"Bed",bed);
            cs.SetBuffer(select,"Quads",quads);cs.SetBuffer(select,"RoofIds",roof);
            cs.SetBuffer(select,"Indices",indices);cs.SetBuffer(select,"Args",args);cs.SetBuffer(clear,"Args",args);
            cs.Dispatch(clear,1,1,1);
            Debug.Log($"JX_SEATS {claims} plinth nodes {nr} vertices {nf} triangles {nv} tile vertices {nq} surveyed quads");
        }
        internal void BindStock(BuildingTransport transport,float pitch)=>transport.BindReceiver(cs,build,pitch);
        public void Form(ComputeBuffer stock,GraphicsBuffer main,ComputeBuffer included,bool limited,float blend,int photoMask,bool wide){
            cs.SetInt("QuadCount",wide?0:nq);
            cs.SetInt("Limited",limited?1:0);cs.SetInt("PhotoMask",photoMask);cs.SetFloat("Blend",blend);
            cs.SetBuffer(build,"Stock",stock);cs.SetBuffer(roofShape,"Stock",stock);
            cs.SetBuffer(roofShape,"MainVertices",main);cs.SetBuffer(roofShape,"Included",included);
            cs.SetBuffer(select,"Included",included);
            cs.Dispatch(clear,1,1,1);
            cs.Dispatch(build,(nr+127)/128,1,1);
            cs.Dispatch(arcs,(nr+127)/128,1,1);
            cs.Dispatch(junction,(nr+127)/128,1,1);
            cs.Dispatch(fair,(nr+127)/128,1,1);
            cs.Dispatch(publish,(nr+127)/128,1,1);
            cs.Dispatch(normal,(nr+127)/128,1,1);
            if(!wide)cs.Dispatch(roofShape,(nv+127)/128,1,1);
            cs.Dispatch(select,(nf+(wide?0:nq)+127)/128,1,1);
        }
        public void Submit(RenderParams rp){
            rp.worldBounds=mesh.bounds;
            Graphics.RenderMeshIndirect(rp,mesh,args,rp.shadowCastingMode==ShadowCastingMode.Off?1:2);
        }
        public void Dispose(){
            rings?.Dispose();faces?.Dispose();roof?.Dispose();quads?.Dispose();
            rawDepth?.Dispose();arcDepth?.Dispose();
            vertices?.Dispose();indices?.Dispose();args?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
            if(cs)UnityEngine.Object.Destroy(cs);
        }
    }
}