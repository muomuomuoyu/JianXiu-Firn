using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow
{
    // Supplemental draw geometry only. Every fragment is clipped from a source face
    // and points at one of the primary solver's existing inventory nodes.
    internal sealed class DetailCatchment : IDisposable
    {
        const uint Magic = 0x4a584431;
        const int WordsPerFace = 13;
        const int PackedWords = WordsPerFace+1;
        int originalCount;
        const int BatchFaces = 8192;
        int count, clear, select, sizeWork, form;
        ComputeShader cs;
        Mesh mesh;
        ComputeBuffer fragments, active, dispatchArgs, joints;
        GraphicsBuffer vertices, args,ranges;
        int clearDraw;
        public int Triangles => count;

        public static DetailCatchment TryLoad(string bedPath, int nodes, int mainIndices, Bounds bounds, byte[] photoTags, Lazy<byte[]> bedDigest,bool[] seated=null)
        {
            string path=bedPath+".detail";
            if(!File.Exists(path))return null;
            var item=new DetailCatchment();
            try{
                item.Load(path,bedPath,nodes,mainIndices,bounds,photoTags,bedDigest,seated);
                return item;
            }catch(Exception ex){
                item.Dispose();
                Debug.LogError("Snow detail geometry disabled: "+ex.Message);
                return null;
            }
        }

        void Load(string path, string bedPath, int nodes, int mainIndices, Bounds bounds, byte[] photoTags, Lazy<byte[]> bedDigest,bool[] seated)
        {
            using var reader=new BinaryReader(File.OpenRead(path));
            if(reader.ReadUInt32()!=Magic||reader.ReadInt32()!=nodes||reader.ReadInt32()!=mainIndices)
                throw new InvalidDataException("Detail geometry does not match the receiver layout");
            count=reader.ReadInt32();
            if(count<0||count>65535*256||reader.BaseStream.Length!=48L+(long)count*4*WordsPerFace)
                throw new InvalidDataException("Invalid detail triangle count/length");
            var expected=reader.ReadBytes(32);
            var actual=bedDigest.Value;
            for(int i=0;i<actual.Length;i++)
                if(actual[i]!=expected[i])throw new InvalidDataException("Rebake detail geometry for this version of "+bedPath);
            if(count==0)return;
            cs=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/DetailShape"));
            clear=cs.FindKernel("ClearArgs");
            select=cs.FindKernel("SelectDetails");
            sizeWork=cs.FindKernel("SizeWork");
            form=cs.FindKernel("FormDetails");
            // The old shader skipped every face whose owner was replaced
            // by another support. Exclude exactly those records before
            // reserving the GPU streams. Preserve the authored joint IDs.
            originalCount=count;
            var words=new int[WordsPerFace*Math.Min(count,BatchFaces)];
            var raw=new byte[4*words.Length];
            long start=reader.BaseStream.Position;
            int Scan(bool upload){
                var packed=upload?new int[BatchFaces*PackedWords]:null;
                int kept=0;
                reader.BaseStream.Position=start;
                for(int at=0;at<originalCount;at+=BatchFaces){
                    int length=Math.Min(originalCount-at,BatchFaces);
                    int bytes=4*WordsPerFace*length;
                    SnowInput.Fill(reader,raw,bytes);
                    Buffer.BlockCopy(raw,0,words,0,bytes);
                    int used=0;
                    for(int i=0;i<length;i++){
                        int k=i*WordsPerFace,id=words[k];
                        if((uint)id>=(uint)nodes)throw new InvalidDataException("Invalid detail owner");
                        if(seated!=null&&seated[id])continue;
                        if(upload){
                            int pos=used*PackedWords;
                            Array.Copy(words,k,packed,pos,WordsPerFace);
                            if(photoTags!=null)packed[pos]|=photoTags[id]<<24;
                            packed[pos+WordsPerFace]=at+i;
                        }
                        used++;
                    }
                    if(upload&&used>0)fragments.SetData(packed,0,kept*PackedWords,used*PackedWords);
                    kept+=used;
                }
                return kept;
            }
            count=Scan(false);
            Debug.Log($"SNOW_DETAIL_LIVE {count}/{originalCount} faces, saved {((long)originalCount*140-count*144)/1048576} MiB");
            if(count==0)return;
            fragments=new ComputeBuffer(count*PackedWords,4,ComputeBufferType.Raw);
            if(Scan(true)!=count)throw new InvalidDataException("Detail count changed during load");
            mesh=new Mesh{name="Snow on fine source geometry",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            int capacity=checked(count*3);
            mesh.SetVertexBufferParams(capacity,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.Float16,4),
                new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float16,2));
            mesh.SetIndexBufferParams(capacity,IndexFormat.UInt32);
            const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
            var identity=new int[3*Math.Min(count,BatchFaces)];
            for(int at=0;at<count;at+=BatchFaces){
                int length=Math.Min(count-at,BatchFaces);
                for(int j=0;j<3*length;j++)identity[j]=3*at+j;
                mesh.SetIndexBufferData(identity,0,3*at,3*length,flags);
            }
            mesh.subMeshCount=1;
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,capacity){bounds=bounds,vertexCount=capacity},flags);
            mesh.bounds=bounds;
            mesh.UploadMeshData(true);
            vertices=mesh.GetVertexBuffer(0);
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            ranges=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,2,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            clearDraw=cs.FindKernel("ClearDraw");
            cs.SetBuffer(clearDraw,"Ranges",ranges);
            cs.SetBuffer(form,"Ranges",ranges);
            cs.SetFloat("FilmDepth",PowderContactMaterial.JoinDepth);
            active=new ComputeBuffer(count,4);
            dispatchArgs=new ComputeBuffer(3,4,ComputeBufferType.IndirectArguments);
            dispatchArgs.SetData(new uint[]{0,1,1});
            cs.SetBuffer(clear,"Args",args);
            cs.SetBuffer(select,"Args",args);
            cs.SetBuffer(select,"Active",active);
            cs.SetBuffer(select,"MicroFaces",fragments);
            cs.SetBuffer(sizeWork,"Args",args);
            cs.SetBuffer(sizeWork,"DispatchArgs",dispatchArgs);
            cs.SetBuffer(form,"Active",active);
            cs.SetBuffer(form,"Args",args);
            cs.SetBuffer(form,"MicroFaces",fragments);
            cs.SetBuffer(form,"Vertices",vertices);
            BindJoints(bedPath,path,nodes);
            cs.SetInt("FaceCount",count);
            cs.Dispatch(clearDraw,1,1,1);
            cs.Dispatch(clear,1,1,1);
        }

        static uint[] ReadJointWords(BinaryReader input,int bytes)
        {
            var words=new uint[bytes/4];
            var buffer=new byte[Math.Min(64*1024,bytes)];
            for(int offset=0;offset<bytes;){
                int requested=Math.Min(buffer.Length,bytes-offset);
                int filled=0;
                while(filled<requested){
                    int read=input.Read(buffer,filled,requested-filled);
                    if(read==0)throw new EndOfStreamException();
                    filled+=read;
                }
                if(BitConverter.IsLittleEndian){
                    Buffer.BlockCopy(buffer,0,words,offset,requested);
                }else{
                    for(int i=0;i<requested;i+=4)
                        words[(offset+i)/4]=(uint)buffer[i]|((uint)buffer[i+1]<<8)
                            |((uint)buffer[i+2]<<16)|((uint)buffer[i+3]<<24);
                }
                offset+=requested;
            }
            return words;
        }

        void BindJoints(string bedPath,string detailPath,int nodes)
        {
            string file=bedPath+".joints";
            if(File.Exists(file)){
                try{
                    using var input=new BinaryReader(File.OpenRead(file));
                    uint magic=input.ReadUInt32();
                    int n=input.ReadInt32(), faces=input.ReadInt32(), pages=input.ReadInt32();
                    int refs=input.ReadInt32(), knots=input.ReadInt32();
                    input.BaseStream.Position=32;
                    var expected=input.ReadBytes(32);
                    long bytes=8L*pages+12L*refs+20L*knots;
                    if(magic!=0x4a585331||n!=nodes||faces!=originalCount||pages!=(3L*originalCount+31)/32
                       ||refs<0||refs>3L*originalCount||knots<0||knots>refs||bytes>int.MaxValue
                       ||input.BaseStream.Length!=64+bytes)
                        throw new InvalidDataException("Invalid source-face join table");
                    using(var detail=File.OpenRead(detailPath))
                    using(var sha=SHA256.Create()){
                        var digest=sha.ComputeHash(detail);
                        for(int i=0;i<32;i++)if(digest[i]!=expected[i])
                            throw new InvalidDataException("Rebake the join table for the installed source-face geometry");
                    }
                    if(refs>0){
                        var words=ReadJointWords(input,(int)bytes);
                        int address=0,assigned=0;
                        for(int i=0;i<pages;i++){
                            uint bits=words[address++];
                            if(words[address++]!=(uint)assigned)throw new InvalidDataException("Non-contiguous join page");
                            while(bits!=0){bits&=bits-1;assigned++;}
                        }
                        if(assigned!=refs)throw new InvalidDataException("Wrong join reference count");
                        for(int i=0;i<refs;i++,address+=3){
                            if(words[address]>=knots||words[address+1]>=knots||words[address+2]>0x3f800000u)
                                throw new InvalidDataException("Invalid knot reference or weight");
                        }
                        for(int i=0;i<knots;i++,address+=5){
                            for(int k=0;k<4;k++)if(words[address+k]>=nodes)
                                throw new InvalidDataException("Referenced receiver does not exist");
                            if(words[address+4]>0x3f800000u)throw new InvalidDataException("Invalid geometric clearance");
                        }
                        joints=new ComputeBuffer(words.Length,4,ComputeBufferType.Raw);
                        joints.SetData(words);
                        cs.SetInt("JointRefsOffset",8*pages);
                        cs.SetInt("JointKnotsOffset",8*pages+12*refs);
                        cs.SetBuffer(form,"JointData",joints);
                        cs.SetInt("UseJoints",1);
                        return;
                    }
                }catch(Exception error){
                    joints?.Dispose();joints=null;
                    Debug.LogError("Snow source-face joins disabled: "+error.Message);
                }
            }
            // Unity requires every declared resource even for the older, unjoined format.
            cs.SetBuffer(form,"JointData",fragments);
            cs.SetInt("UseJoints",0);
        }

        public void Select(ComputeBuffer stocks, ComputeBuffer included, bool limited, int photoMask=0)
        {
            if(count==0)return;
            cs.SetBuffer(select,"Stock",stocks);
            cs.SetBuffer(select,"Included",included);
            cs.SetInt("Limited",limited?1:0);
            cs.SetInt("PhotoMask",photoMask);
            cs.Dispatch(clear,1,1,1);
            cs.Dispatch(select,(count+255)/256,1,1);
            cs.Dispatch(sizeWork,1,1,1);
        }

        public void Form(ComputeBuffer stocks,float blend)
        {
            if(count==0)return;
            cs.SetBuffer(form,"Stock",stocks);
            cs.SetFloat("Blend",blend);
            cs.Dispatch(clearDraw,1,1,1);
            cs.DispatchIndirect(form,dispatchArgs);
        }

        public void Submit(RenderParams rp)
        {
            if(count>0)Graphics.RenderMeshIndirect(rp,mesh,ranges,rp.shadowCastingMode==ShadowCastingMode.Off?2:1);
        }
        public void Dispose()
        {
            args?.Dispose();
            ranges?.Dispose();
            vertices?.Dispose();
            joints?.Dispose();
            fragments?.Dispose();
            active?.Dispose();
            dispatchArgs?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
            if(cs)UnityEngine.Object.Destroy(cs);
        }
    }
}
