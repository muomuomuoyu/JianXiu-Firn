using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow
{
    internal sealed class PhotoCatchment : IDisposable
    {
        struct Range { public int start, count, firstFace, faces, zone; }
        const int Stride = 30;
        Bounds[] zones;
        Range[] sections;
        ComputeBuffer samples, triangles, heightsA, heightsB, budget;
        GraphicsBuffer vertices, indices, args;
        ComputeShader shader;
        Mesh mesh;
        ComputeShader bearingShader;
        ComputeBuffer bearingRows,bearingGrid,bearingValues,bearingFiltered,bearingTops,bearingChanged;
        int[] bearingIds, layerKeys;
        ComputeBuffer layerPairs, sourceNormalRotations, sillCoverage;
        int shadeContactNormals;
        int clearLayerShift, measureLayerOrder, applyLayerOrder;
        int bearingKernel,bearingResolve,bearingBlur,bearingForm,bearingTangents,bearingCells,bearingWinding;
        int patches, clearBudget, measure, restore, resolve, relax, normals, clear, select;
        public bool[] FreeSurfaceOwners { get; private set; }
        public byte[] OwnerTags { get; private set; }
        public int ActiveMask { get; private set; }
        public ComputeBuffer OverlapTags { get; private set; }
        public bool Enabled = true;
        bool formed;
        float lastBlend;
        public void Invalidate() => formed=false;
        public void ReleaseOwnerTags() { OwnerTags = null; FreeSurfaceOwners = null; }

        public static PhotoCatchment TryLoad(string bedPath, int nodes, Lazy<byte[]> bedDigest,float stockStep)
        {
            string path = bedPath + ".closeup";
            if (!File.Exists(path)) return null;
            var result = new PhotoCatchment();
            try {
                result.Load(path, nodes, bedDigest,stockStep);
                return result;
            } catch (Exception error) {
                result.Dispose();
                Debug.LogWarning("Close-up snow unavailable. Using the stratified surface: " + error.Message);
                return null;
            }
        }

        static void Fill(Stream input, byte[] block, int bytes)
        {
            int at = 0;
            while (at < bytes) {
                int got = input.Read(block, at, bytes - at);
                if (got == 0) throw new EndOfStreamException();
                at += got;
            }
        }

        static void Upload(BinaryReader reader, ComputeBuffer output, int count, int stride, Action<uint[], int> validate)
        {
            const int batch = 8192;
            int capacity = Math.Min(count, batch) * stride;
            byte[] block = new byte[capacity * 4];
            uint[] words = new uint[capacity];
            for (int at = 0; at < count; at += batch) {
                int num = Math.Min(count - at, batch) * stride;
                Fill(reader.BaseStream, block, num * 4);
                if (!BitConverter.IsLittleEndian)
                    for (int j = 0; j < num; j++) Array.Reverse(block, j * 4, 4);
                Buffer.BlockCopy(block, 0, words, 0, num * 4);
                validate(words, num);
                output.SetData(words, 0, at * stride, num);
            }
        }

        void Load(string path, int nodes, Lazy<byte[]> bedDigest,float stockStep)
        {
            using var input = new BinaryReader(File.OpenRead(path));
            uint format=input.ReadUInt32();
            if ((format!=0x4a585035 && format!=0x4a585036) || input.ReadInt32()!=nodes)
                throw new InvalidDataException("Unexpected close-up receiver layout");
            int nv=input.ReadInt32(), nf=input.ReadInt32(), no=input.ReadInt32(), stride=input.ReadInt32();
            int ng=input.ReadInt32(), nz=input.ReadInt32();
            if (nv<1 || nv>1750000 || nf<1 || nf>3100000 || no<1 || no>nodes || stride!=Stride ||
                ng<1 || ng>4096 || nz<1 || nz>8 ||
                input.BaseStream.Length!=64L+4L*(no+(long)nv*stride+3L*nf+5L*ng+6L*nz))
                throw new InvalidDataException("Invalid close-up size or draw budget");
            var expected=input.ReadBytes(32);
            var hash=bedDigest.Value;
            for(int i=0;i<32;i++)if(hash[i]!=expected[i])throw new InvalidDataException("Close-up geometry needs a rebake");
            OwnerTags=new byte[nodes];
            FreeSurfaceOwners=new bool[nodes];
            int previous=-1;bool overlapping=false;
            for(int j=0;j<no;j++){
                uint value=input.ReadUInt32();int owner=(int)(value&0xffffff), mask=(int)(value>>24);
                if(owner<=previous || owner>=nodes || mask==0 || mask>=(1<<nz))throw new InvalidDataException("Invalid close-up owner");
                OwnerTags[owner]=(byte)mask;previous=owner;overlapping|=(mask&(mask-1))!=0;
            }
            // Most assets have disjoint LOD regions. Only overlapping
            // authoring regions need a separate ownership table on the GPU.
            if(overlapping){
                var packed=new uint[(nodes+3)/4];
                for(int i=0;i<nodes;i++)packed[i>>2]|=(uint)OwnerTags[i]<<((i&3)*8);
                OverlapTags=new ComputeBuffer(packed.Length,4,ComputeBufferType.Raw);OverlapTags.SetData(packed);
            }
            samples=new ComputeBuffer(nv*Stride,4,ComputeBufferType.Raw);
            triangles=new ComputeBuffer(nf*3,4,ComputeBufferType.Raw);
            var rainSource=RainFootprint.SourceDigest(path);
            var exposedFootprints=RainFootprint.Load(path,nv,false,rainSource);
            var joinedFootprints=RainFootprint.Load(path,nv,true,rainSource);
            int firstVertex=0, footprint=0, join=0;
            Upload(input,samples,nv,Stride,(words,length)=>{
                int endVertex=firstVertex+length/Stride;
                while(footprint<exposedFootprints.Length && exposedFootprints[footprint]<endVertex){
                    int local=(int)exposedFootprints[footprint++]-firstVertex;
                    words[local*Stride+3]|=0x80000000u;
                }
                while(join<joinedFootprints.Length && joinedFootprints[join]<endVertex){
                    int local=(int)joinedFootprints[join++]-firstVertex;
                    words[local*Stride+3]|=0x80000000u;
                    words[local*Stride+22]|=0x80000000u;
                }
                firstVertex=endVertex;
                for(int k=0;k<length;k+=Stride)for(int d=0;d<4;d++)
                    if(words[k+8+d]>=nodes || words[k+16+d]>=nv)throw new InvalidDataException("Bad close-up vertex reference");
                for(int k=0;k<length;k+=Stride){
                    uint patch=words[k+21];
                    if(patch>=nv || words[k+20]>0x3f800000u || words[k+23]>0x3f99999au)throw new InvalidDataException("Invalid connected snow patch");
                    if((words[k+24]>>24)!=0){
                        bool free=(words[k+26]&0x80000000u)!=0;
                        if(free && format!=0x4a585036)throw new InvalidDataException("Unsupported free surface");
                        int end=free?28:30;
                        for(int j=24;j<end;j++)if((words[k+j]&0xffffffu)>=nodes)throw new InvalidDataException("Invalid surface donor");
                        if(free)for(int j=0;j<4;j++){
                            FreeSurfaceOwners[words[k+8+j]]=true;
                            FreeSurfaceOwners[words[k+24+j]&0xffffffu]=true;
                        }
                    }
                    patches=Math.Max(patches,(int)patch+1);
                }
            });
            Upload(input,triangles,nf,3,(words,length)=>{
                for(int k=0;k<length;k++)if(words[k]>=nv)throw new InvalidDataException("Bad close-up index");
            });
            sections=new Range[ng]; int usedVertices=0,usedFaces=0;
            for(int i=0;i<ng;i++){
                var r=new Range{start=input.ReadInt32(),count=input.ReadInt32(),firstFace=input.ReadInt32(),faces=input.ReadInt32(),zone=input.ReadInt32()};
                if(r.start!=usedVertices||r.firstFace!=usedFaces||r.count<=0||r.faces<=0||(uint)r.zone>=nz||
                   r.count>nv-usedVertices||r.faces>nf-usedFaces) throw new InvalidDataException("Invalid close-up range");
                usedVertices+=r.count;usedFaces+=r.faces;sections[i]=r;
            }
            if(usedFaces!=nf||usedVertices!=nv)throw new InvalidDataException("Incomplete close-up ranges");
            zones=new Bounds[nz]; var bounds=new Bounds();
            for(int i=0;i<nz;i++){
                var lo=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                var hi=new Vector3(input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                if(!(lo.x<hi.x&&lo.y<hi.y&&lo.z<hi.z))throw new InvalidDataException("Invalid close-up bounds");
                zones[i].SetMinMax(lo,hi+Vector3.up*1.2f);
                if(i==0)bounds=zones[i];else bounds.Encapsulate(zones[i]);
            }
            shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/PhotoSurface"));
            clearBudget=shader.FindKernel("ClearBudget");measure=shader.FindKernel("Measure");restore=shader.FindKernel("Restore");
            using(var sr=new BinaryReader(File.OpenRead(path+".sills"))){
                if(sr.ReadUInt32()!=0x37534c4au||sr.ReadInt32()!=nv||sr.BaseStream.Length!=40L+4L*((nv+3)/4))
                    throw new InvalidDataException("Stale ornament bearing file");
                foreach(var b in hash)if(sr.ReadByte()!=b)throw new InvalidDataException("Different ornament geometry");
                sillCoverage=SnowInput.Load(sr,(nv+3)/4);
            }
            shader.SetBuffer(restore,"Sills",sillCoverage);
            shader.SetFloat("StockStep",stockStep);
            resolve=shader.FindKernel("Resolve");relax=shader.FindKernel("Relax");normals=shader.FindKernel("SmoothNormals");
            clear=shader.FindKernel("ClearFaces");select=shader.FindKernel("SelectFaces");
            mesh=new Mesh{name="Source-conforming close-up snow",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.indexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(nv,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            mesh.SetIndexBufferParams(3*nf,IndexFormat.UInt32);
            mesh.subMeshCount=1;mesh.SetSubMesh(0,new SubMeshDescriptor(0,3*nf){bounds=bounds,vertexCount=nv},
                MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices);
            mesh.bounds=bounds;mesh.UploadMeshData(true);
            vertices=mesh.GetVertexBuffer(0);indices=mesh.GetIndexBuffer();
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            shader.SetBuffer(resolve,"Samples",samples);shader.SetBuffer(resolve,"Vertex",vertices);
            budget=new ComputeBuffer(patches,16);shader.SetInt("PatchCount",patches);
            shader.SetBuffer(clearBudget,"Budget",budget);
            foreach(var k in new[]{measure,restore}){
                shader.SetBuffer(k,"Vertex",vertices);shader.SetBuffer(k,"Samples",samples);shader.SetBuffer(k,"Budget",budget);
            }
            heightsA=new ComputeBuffer(nv,4);heightsB=new ComputeBuffer(nv,4);
            shader.SetBuffer(resolve,"OutHeight",heightsA);
            shader.SetBuffer(relax,"Samples",samples);shader.SetBuffer(relax,"Vertex",vertices);
            LoadSourceNormals(path,nv);
            shader.SetBuffer(normals,"Samples",samples);shader.SetBuffer(normals,"Vertex",vertices);
            shader.SetBuffer(select,"Samples",samples);shader.SetBuffer(select,"Vertex",vertices);
            shader.SetBuffer(select,"SourceFaces",triangles);shader.SetBuffer(select,"VisibleFaces",indices);
            shader.SetBuffer(clear,"Args",args);shader.SetBuffer(select,"Args",args);
            shader.Dispatch(clear,1,1,1);
            ActiveMask=0;
            LoadBearing(path,nv,nodes,stockStep);
            if(bearingShader)LoadLayerOrder(path+".bearing",nv);
        }

        void LoadBearing(string geometryPath,int verticesCount,int nodes,float stockStep)
        {
            string path=geometryPath+".bearing";
            if (!File.Exists(path)) return;
            try {
                using var reader=new BinaryReader(File.OpenRead(path));
                if(reader.ReadUInt32()!=0x5342584au||reader.ReadUInt32()!=2||
                   reader.ReadUInt32()!=verticesCount||reader.ReadUInt32()!=nodes||reader.ReadUInt32()!=12)
                    throw new InvalidDataException("Incompatible bearing map");
                int rows=reader.ReadInt32();
                int gridWords=reader.ReadInt32();bearingCells=reader.ReadInt32();
                if(gridWords!=24||rows<=0||rows>verticesCount||bearingCells<1||bearingCells>4000000||
                   reader.BaseStream.Length!=64L+48L*rows+96L*bearingCells)
                    throw new InvalidDataException("Invalid bearing map size");
                byte[] expected=reader.ReadBytes(32);
                using(var geometry=File.OpenRead(geometryPath))
                using(var sha=System.Security.Cryptography.SHA256.Create()){
                    var actual=sha.ComputeHash(geometry);
                    for(int i=0;i<32;i++)if(expected[i]!=actual[i])throw new InvalidDataException("Rebake the bearing map for this geometry");
                }
                bearingIds=new int[rows];
                bearingRows=new ComputeBuffer(rows*12,4,ComputeBufferType.Raw);
                uint[] thin=ThinBearingMap.Load(path,rows);
                int cursor=0,previous=-1,thinAt=0;
                Upload(reader,bearingRows,rows,12,(words,length)=>{
                    for(int i=0;i<length;i+=12){
                        uint id=words[i];
                        if(id>=verticesCount||(int)id<=previous)throw new InvalidDataException("Unsorted bearing vertex");
                        for(int j=1;j<=4;j++)if(words[i+j]>=bearingCells)throw new InvalidDataException("Invalid free-surface cell");
                        if(thinAt<thin.Length && thin[thinAt]==(uint)cursor){
                            // The original survey proved no finite ceiling. Encode a top-face contact witness in that spare value.
                            if(words[i+11]==0x7f800000u)words[i+11]=thin[thinAt+1]|0x80000000u;
                            thinAt+=2;
                        }
                        previous=(int)id;bearingIds[cursor++]=previous;
                    }
                });
                bearingChanged=new ComputeBuffer(verticesCount,4,ComputeBufferType.Raw);
                bearingChanged.SetData(new uint[verticesCount]);
                bearingGrid=new ComputeBuffer(bearingCells*24,4,ComputeBufferType.Raw);
                Upload(reader,bearingGrid,bearingCells,24,(words,length)=>{
                    for(int i=0;i<length;i+=24){
                        for(int j=0;j<12;j++)if(words[i+j]>=nodes)throw new InvalidDataException("Invalid grid donor");
                        int width=(int)(words[i+23]&65535u),height=(int)(words[i+23]>>16);
                        if(width<1||height<1||words[i+21]>=width||words[i+22]>=height)
                            throw new InvalidDataException("Invalid support grid coordinate");
                    }
                });
                bearingValues=new ComputeBuffer(bearingCells,16);
                bearingFiltered=new ComputeBuffer(bearingCells,8);
                bearingTops=new ComputeBuffer(bearingCells,16);
                bearingShader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/BearingSurface"));
                bearingWinding=bearingShader.FindKernel("RepairBearingFaces");
                bearingShader.SetBuffer(bearingWinding,"ModifiedVertices",bearingChanged);
                bearingShader.SetBuffer(bearingWinding,"VisibleFaces",indices);
                bearingShader.SetBuffer(bearingWinding,"Args",args);
                bearingShader.SetBuffer(bearingWinding,"Vertex",vertices);
                bearingKernel=bearingShader.FindKernel("FormBearing");
                bearingResolve=bearingShader.FindKernel("ResolveBearingGrid");
                bearingBlur=bearingShader.FindKernel("BlurBearingX");
                bearingForm=bearingShader.FindKernel("FormBearingGrid");
                bearingTangents=bearingShader.FindKernel("FormBearingTangents");
                bearingShader.SetFloat("StockStep",stockStep);
                foreach(var k in new[]{bearingResolve,bearingBlur,bearingForm,bearingTangents})
                    bearingShader.SetBuffer(k,"BearingGrid",bearingGrid);
                foreach(var k in new[]{bearingResolve,bearingBlur,bearingForm})
                    bearingShader.SetBuffer(k,"GridValues",bearingValues);
                bearingShader.SetBuffer(bearingBlur,"Filtered",bearingFiltered);
                bearingShader.SetBuffer(bearingForm,"Filtered",bearingFiltered);
                bearingShader.SetBuffer(bearingForm,"FreeTops",bearingTops);
                bearingShader.SetBuffer(bearingTangents,"Filtered",bearingFiltered);
                bearingShader.SetBuffer(bearingTangents,"FreeTops",bearingTops);
                bearingShader.SetBuffer(bearingKernel,"Filtered",bearingFiltered);
                bearingShader.SetBuffer(bearingKernel,"FreeTops",bearingTops);
                bearingShader.SetBuffer(bearingKernel,"Samples",samples);
                bearingShader.SetBuffer(bearingKernel,"Vertex",vertices);
                bearingShader.SetBuffer(bearingKernel,"Sills",sillCoverage);
                bearingShader.SetBuffer(bearingKernel,"ModifiedVertices",bearingChanged);
                bearingShader.SetBuffer(bearingKernel,"BearingRows",bearingRows);
            } catch(Exception error) {
                ReleaseBearing();
                Debug.LogWarning("Using the original close-up surface. "+error.Message);
            }
        }

        void LoadSourceNormals(string geometryPath,int vertexCount)
        {
            string path=geometryPath+".normals";
            if(!File.Exists(path))return;
            try {
                using var reader=new BinaryReader(File.OpenRead(path));
                if(reader.ReadUInt32()!=0x4e53584au || reader.ReadInt32()!=1)
                    throw new InvalidDataException("Invalid visual normal archive");
                int n=reader.ReadInt32(),stride=reader.ReadInt32();
                if((n!=vertexCount && n!=0) || stride!=1 || reader.BaseStream.Length!=48L+4L*n)
                    throw new InvalidDataException("Invalid visual normal size");
                byte[] expected=reader.ReadBytes(32);
                using(var file=File.OpenRead(geometryPath))
                using(var hash=System.Security.Cryptography.SHA256.Create()){
                    var actual=hash.ComputeHash(file);
                    for(int i=0;i<32;i++)if(expected[i]!=actual[i])throw new InvalidDataException("Visual normals do not match source geometry");
                }
                if(n==0)return;
                sourceNormalRotations=new ComputeBuffer(n,4,ComputeBufferType.Raw);
                Upload(reader,sourceNormalRotations,n,1,(words,length)=>{
                    for(int i=0;i<length;i++)if((words[i]>>30)!=0)throw new InvalidDataException("Invalid visual normal word");
                });
                shadeContactNormals=shader.FindKernel("ShadeContactNormals");
                shader.SetBuffer(shadeContactNormals,"Vertex",vertices);
                shader.SetBuffer(shadeContactNormals,"Samples",samples);
                shader.SetBuffer(shadeContactNormals,"SourceNormalRotations",sourceNormalRotations);
            } catch(Exception error) {
                sourceNormalRotations?.Dispose();sourceNormalRotations=null;
                Debug.LogWarning("Using geometric snow normals. "+error.Message);
            }
        }

        void ShadeActiveContacts()
        {
            if(sourceNormalRotations==null)return;
            const int maxRows=65535*256;
            for(int i=0;i<sections.Length;){
                var section=sections[i++];
                if((ActiveMask&(1<<section.zone))==0)continue;
                int end=section.start+section.count;
                while(i<sections.Length && (ActiveMask&(1<<sections[i].zone))!=0){
                    end=sections[i].start+sections[i].count;i++;
                }
                for(int at=section.start;at<end;){
                    int next=at+Math.Min(maxRows,end-at);
                    shader.SetInt("StartNode",at);shader.SetInt("Count",next);
                    shader.Dispatch(shadeContactNormals,(next-at+255)/256,1,1);at=next;
                }
            }
        }

        // The optional order archive uses absolute source IDs within one original section.
        // Previous bakes with no certificate continue using the original supported surface.
        void LoadLayerOrder(string bearingPath,int vertexCount)
        {
            string path=bearingPath+".order";
            if(!File.Exists(path))return;
            try {
                using var reader=new BinaryReader(File.OpenRead(path));
                if(reader.ReadUInt32()!=0x4f4c584au || reader.ReadInt32()!=1)throw new InvalidDataException("Invalid layer order version");
                int count=reader.ReadInt32(),stride=reader.ReadInt32();
                if(count<0 || stride!=19 || reader.BaseStream.Length!=48L+76L*count || 76L*count>uint.MaxValue)
                    throw new InvalidDataException("Invalid layer order size");
                byte[] expected=reader.ReadBytes(32);
                using(var geometry=File.OpenRead(bearingPath))
                using(var hash=System.Security.Cryptography.SHA256.Create()){
                    var actual=hash.ComputeHash(geometry);
                    for(int i=0;i<32;i++)if(expected[i]!=actual[i])throw new InvalidDataException("Rebake the layer order certificates");
                }
                if(count==0)return;
                layerKeys=new int[count];layerPairs=new ComputeBuffer(count*stride,4,ComputeBufferType.Raw);
                int previous=-1,at=0,section=0;
                Upload(reader,layerPairs,count,stride,(words,length)=>{
                    for(int i=0;i<length;i+=stride){
                        int key=checked((int)words[i]);
                        if(key<previous || key>=vertexCount)throw new InvalidDataException("Unsorted layer order vertices");
                        while(section+1<sections.Length && key>=sections[section+1].start)section++;
                        int lo=sections[section].start,hi=lo+sections[section].count;
                        for(int j=0;j<6;j++){
                            uint id=words[i+j];
                            if(id<(uint)lo || id>=(uint)hi || Array.BinarySearch(bearingIds,(int)id)<0)
                                throw new InvalidDataException("Layer witness outside its bearing section");
                        }
                        uint span=words[i+6];
                        if(span<3 || span>6)throw new InvalidDataException("Invalid witness polygon");
                        for(int j=0;j<2*(int)span;j++){
                            uint bary=words[i+7+j];
                            if((bary&65535u)+(bary>>16)>65535u)throw new InvalidDataException("Invalid layer witness weights");
                        }
                        previous=key;layerKeys[at++]=key;
                    }
                });
                clearLayerShift=bearingShader.FindKernel("ClearLayerShift");
                measureLayerOrder=bearingShader.FindKernel("MeasureLayerOrder");
                applyLayerOrder=bearingShader.FindKernel("ApplyLayerOrder");
                foreach(int k in new[]{clearLayerShift,applyLayerOrder})bearingShader.SetBuffer(k,"BearingRows",bearingRows);
                foreach(int k in new[]{measureLayerOrder,applyLayerOrder}){
                    bearingShader.SetBuffer(k,"Vertex",vertices);bearingShader.SetBuffer(k,"Samples",samples);
                }
                // Height iteration has finished for this section. Its scratch buffer may be reused.
                foreach(int k in new[]{clearLayerShift,measureLayerOrder,applyLayerOrder})bearingShader.SetBuffer(k,"LayerShift",heightsB);
                bearingShader.SetBuffer(measureLayerOrder,"ModifiedVertices",bearingChanged);
                bearingShader.SetBuffer(measureLayerOrder,"LayerPairs",layerPairs);
                bearingShader.SetFloat("LayerBudget",.000119f);
                bearingShader.SetFloat("LayerJoin",.0012f);
            } catch(Exception error) {
                layerPairs?.Dispose();layerPairs=null;layerKeys=null;
                Debug.LogWarning("Using the original supported roof surface. "+error.Message);
            }
        }

        static int FirstLayerKey(int[] keys,int value){
            int lo=0,hi=keys.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(keys[mid]<value)lo=mid+1;else hi=mid;}
            return lo;
        }

        void DispatchLayerRange(int kernel,int first,int end)
        {
            // D3D11 limits each dispatch axis to 65,535 groups. Count is the exclusive batch end.
            const int rowsPerDispatch=65535*128;
            for(int at=first;at<end;){
                int next=at+Math.Min(end-at,rowsPerDispatch);
                bearingShader.SetInt("StartNode",at);
                bearingShader.SetInt("Count",next);
                bearingShader.Dispatch(kernel,(next-at+127)/128,1,1);
                at=next;
            }
        }

        void EnforceLayerOrder(int first,int count,int start,int end)
        {
            if(layerPairs==null)return;
            int lo=FirstLayerKey(layerKeys,first),hi=FirstLayerKey(layerKeys,first+count);
            if(hi==lo)return;
            // Different witness batches can share original corners; finish every reduction before applying it.
            DispatchLayerRange(clearLayerShift,start,end);
            DispatchLayerRange(measureLayerOrder,lo,hi);
            DispatchLayerRange(applyLayerOrder,start,end);
        }

        void ReleaseBearing()
        {
            layerPairs?.Dispose();layerPairs=null;layerKeys=null;
            bearingChanged?.Dispose();bearingChanged=null;
            bearingRows?.Dispose();bearingGrid?.Dispose();bearingValues?.Dispose();
            bearingFiltered?.Dispose();bearingTops?.Dispose();
            bearingRows=null;bearingGrid=null;bearingValues=null;bearingFiltered=null;bearingTops=null;bearingIds=null;
            if(bearingShader)UnityEngine.Object.Destroy(bearingShader);
            bearingShader=null;
        }

        int BearingLowerBound(int vertex)
        {
            int at=Array.BinarySearch(bearingIds,vertex);
            return at<0?~at:at;
        }

        void FormBearing(int first,int count,ref bool ready)
        {
            if(!bearingShader)return;
            int start=BearingLowerBound(first),end=BearingLowerBound(first+count);
            if(end==start)return;
            if(!ready){
                int groups=(bearingCells+127)/128;
                bearingShader.SetInt("Count",bearingCells);
                bearingShader.Dispatch(bearingResolve,groups,1,1);
                bearingShader.Dispatch(bearingBlur,groups,1,1);
                bearingShader.Dispatch(bearingForm,groups,1,1);
                bearingShader.Dispatch(bearingTangents,groups,1,1);
                ready=true;
            }
            bearingShader.SetInt("StartNode",start);
            bearingShader.SetInt("Count",end);
            bearingShader.Dispatch(bearingKernel,(end-start+127)/128,1,1);
            EnforceLayerOrder(first,count,start,end);
        }

        readonly Plane[] viewPlanes=new Plane[6];
        public bool UpdateCamera(Camera eye)
        {
            int mask=0;
            if(!eye)eye=Camera.main;
            if(Enabled&&eye)GeometryUtility.CalculateFrustumPlanes(eye.cullingMatrix,viewPlanes);
            if(Enabled&&eye) for(int i=0;i<zones.Length;i++){
                float range=(ActiveMask&(1<<i))==0?7f:9f;
                if(zones[i].SqrDistance(eye.transform.position)>=range*range)continue;
                // Keep the full-detail zone beyond both screen edges. Outside
                // this guard the parent surfaces still own geometry and shadows.
                var box=zones[i];box.Expand((ActiveMask&(1<<i))!=0?3.5f:2.4f);
                if(GeometryUtility.TestPlanesAABB(viewPlanes,box))mask|=1<<i;
            }
            if(mask==ActiveMask)return false;
            ActiveMask=mask;Invalidate();return true;
        }

        public void Form(ComputeBuffer bed,ComputeBuffer stocks, ComputeBuffer included, bool limited, float blend)
        {
            if(ActiveMask==0 || (formed&&blend==lastBlend))return;
            formed=true;lastBlend=blend;
            if(bearingShader){bearingShader.SetFloat("Blend",blend);bearingShader.SetBuffer(bearingResolve,"Stock",stocks);bearingShader.SetBuffer(bearingKernel,"Stock",stocks);}
            shader.SetFloat("Blend",blend);shader.SetInt("Limited",limited?1:0);
            shader.SetBuffer(resolve,"Stock",stocks);shader.SetBuffer(resolve,"Bed",bed);
            shader.SetBuffer(restore,"Bed",bed);
            shader.SetBuffer(normals,"Bed",bed);shader.SetBuffer(normals,"Stock",stocks);
            shader.SetBuffer(select,"Included",included);shader.Dispatch(clear,1,1,1);
            shader.Dispatch(clearBudget,(patches+255)/256,1,1);
            shader.SetBuffer(measure,"Stock",stocks);shader.SetBuffer(restore,"Stock",stocks);
            // Coalesce adjacent active sections. Every tangent neighbourhood
            // is local to one section, so batches have no mutual dependency.
            bool bearingReady=false;int activeFaceLimit=0;
            for(int i=0;i<sections.Length;){
                var r=sections[i++];
                if((ActiveMask&(1<<r.zone))==0)continue;
                while(i<sections.Length&&(ActiveMask&(1<<sections[i].zone))!=0){
                    r.count+=sections[i].count;r.faces+=sections[i].faces;i++;
                }
                shader.SetInt("StartNode",r.start);shader.SetInt("Count",r.start+r.count);
                int groups=(r.count+255)/256;
                shader.Dispatch(resolve,groups,1,1);
                var input=heightsA;var output=heightsB;
                for(int pass=0;pass<6;pass++){
                    shader.SetBuffer(relax,"InHeight",input);shader.SetBuffer(relax,"OutHeight",output);
                    shader.Dispatch(relax,groups,1,1);
                    (input,output)=(output,input);
                }
                shader.SetBuffer(measure,"InHeight",input);shader.Dispatch(measure,groups,1,1);
                shader.SetBuffer(restore,"InHeight",input);shader.SetBuffer(restore,"OutHeight",output);shader.Dispatch(restore,groups,1,1);
                shader.SetBuffer(normals,"InHeight",output);shader.Dispatch(normals,groups,1,1);
                activeFaceLimit+=r.faces;FormBearing(r.start,r.count,ref bearingReady);
                shader.SetInt("StartNode",r.firstFace);shader.SetInt("FaceCount",r.firstFace+r.faces);
                shader.Dispatch(select,(r.faces+255)/256,1,1);
            }
            if(bearingReady)bearingShader.Dispatch(bearingWinding,(activeFaceLimit+127)/128,1,1);
            ShadeActiveContacts();
        }

#if UNITY_EDITOR
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct FormedVertex
        {
            public Vector3 top, normal;
            public float contact, rise;
        }

        struct PrismVertex
        {
            public Vector3 bottom, top, normal;
            public float optical;
        }

        static void WritePoint(BinaryWriter writer, Vector3 value)
        {
            writer.Write(value.x); writer.Write(value.y); writer.Write(value.z);
        }

        // This is an explicit editor readback on the main thread. The simulation
        // cannot advance between the indirect count, indices and two vertex streams.
        public int WriteFormedPrisms(string path, Bounds selected)
        {
            if (!Enabled || !formed || ActiveMask == 0)
                throw new InvalidOperationException("近景雪面尚未成形。请启用近景并将游戏相机移至选区。");
            bool intersects = false;
            for (int i = 0; i < zones.Length; i++)
                if ((ActiveMask & (1 << i)) != 0 && zones[i].Intersects(selected)) intersects = true;
            if (!intersects) throw new InvalidOperationException("当前相机激活的近景区域没有覆盖所选网格。");

            var command = new GraphicsBuffer.IndirectDrawIndexedArgs[1];
            args.GetData(command);
            int usedIndices = checked((int)command[0].indexCountPerInstance);
            int first = checked((int)command[0].startIndex);
            if (usedIndices % 3 != 0 || first > indices.count - usedIndices ||
                command[0].instanceCount != 1 || command[0].baseVertexIndex != 0)
                throw new InvalidDataException("近景间接绘制缓冲内容无效。");
            int[] faces = new int[usedIndices];
            int[] sourceToDense = new int[mesh.vertexCount];
            int usedVertices = 0;
            if (usedIndices != 0) indices.GetData(faces, 0, first, usedIndices);
            foreach (int id in faces)
            {
                if ((uint)id >= (uint)sourceToDense.Length) throw new InvalidDataException("近景索引越界。");
                if (sourceToDense[id] == 0) { sourceToDense[id] = -1; usedVertices++; }
            }
            var packed = new PrismVertex[usedVertices];
            const int batch = 4096;
            var samplesBlock = new float[batch * Stride];
            var formedBlock = new FormedVertex[batch];
            int next = 0;
            for (int start = 0; usedVertices != 0 && start < sourceToDense.Length; start += batch)
            {
                int begin = start, end = Math.Min(start + batch, sourceToDense.Length);
                while (begin < end && sourceToDense[begin] == 0) begin++;
                while (end > begin && sourceToDense[end - 1] == 0) end--;
                if (begin == end) continue;
                samples.GetData(samplesBlock, 0, begin * Stride, (end - begin) * Stride);
                vertices.GetData(formedBlock, 0, begin, end - begin);
                for (int id = begin; id < end; id++)
                {
                    if (sourceToDense[id] == 0) continue;
                    int k = id - begin, j = k * Stride;
                    var v = formedBlock[k];
                    // Same decoding as snowStreamDepth in the production coverage and shadow passes.
                    float d = Mathf.Max(0, v.rise) * (v.contact < 0 ? Mathf.Clamp01(-v.contact - 1) : 1);
                    var bottom = new Vector3(samplesBlock[j], samplesBlock[j+1], samplesBlock[j+2]);
                    float norm2 = v.normal.sqrMagnitude;
                    if (!Finite(bottom.sqrMagnitude) || !Finite(v.top.sqrMagnitude) || !Finite(v.contact) ||
                        !Finite(v.rise) || !Finite(norm2) || norm2 < .1f || !Finite(d))
                        throw new InvalidDataException("近景有效索引引用了无效的顶点。");
                    packed[next] = new PrismVertex { bottom = bottom, top = v.top, normal = v.normal.normalized, optical = d };
                    sourceToDense[id] = next++;
                }
            }

            // Bounds reject unrelated draws early. Exact triangle/selection
            // contact is resolved against the scene.json mesh by the offline bake.
            var finalIndices = new int[usedVertices];
            int count = 0, kept = 0;
            for (int i = 0; i < faces.Length; i += 3)
            {
                int a = sourceToDense[faces[i]], b = sourceToDense[faces[i+1]], c = sourceToDense[faces[i+2]];
                var box = new Bounds(packed[a].bottom, Vector3.zero);
                box.Encapsulate(packed[b].bottom); box.Encapsulate(packed[c].bottom);
                if (!selected.Intersects(box)) continue;
                if (packed[a].optical <= 0 && packed[b].optical <= 0 && packed[c].optical <= 0) continue;
                // Compact in source order afterwards. Writing at kept never overwrites unread indices.
                faces[kept++] = a; faces[kept++] = b; faces[kept++] = c;
                finalIndices[a] = finalIndices[b] = finalIndices[c] = 1;
            }
            for (int i = 0; i < finalIndices.Length; i++)
                finalIndices[i] = finalIndices[i] == 0 ? -1 : count++;
            using var writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None));
            writer.Write(0x5250584au); // JXPR, little-endian
            writer.Write(1u); writer.Write((uint)count); writer.Write((uint)kept);
            for (int i = 0; i < packed.Length; i++)
            {
                if (finalIndices[i] < 0) continue;
                var v = packed[i];
                WritePoint(writer, v.bottom); WritePoint(writer, v.top);
                WritePoint(writer, v.normal); writer.Write(v.optical);
            }
            for (int i = 0; i < kept; i++) writer.Write((uint)finalIndices[faces[i]]);
            return kept / 3;
        }

        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
#endif

        public void Submit(RenderParams rp)
        {
            if(ActiveMask==0)return;
            rp.worldBounds=mesh.bounds;
            Graphics.RenderMeshIndirect(rp,mesh,args);
        }

        public void Dispose()
        {
            ReleaseBearing();
            sourceNormalRotations?.Dispose();
            sillCoverage?.Dispose();OverlapTags?.Dispose();budget?.Dispose();heightsA?.Dispose();heightsB?.Dispose();args?.Dispose();indices?.Dispose();vertices?.Dispose();samples?.Dispose();triangles?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
            if(shader)UnityEngine.Object.Destroy(shader);
        }
    }
}
