using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.Snow {
    // All dimensions in the compiled file use the original building frame in metres.
    // The projected ownership map is shared by the color, depth and shadow passes.
    internal sealed class SnowSolid : IDisposable {
        internal delegate void BindFine(ComputeShader cs,int kernel,float pitch);
        const MeshUpdateFlags Flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
        const int Samples=7;
        sealed class Chart : IDisposable {
            public ComputeBuffer nodes,edges,drops,seats;
            public int seatCount;
            public string survey;
            public long offset,packedOffset;
            public int fallCount,crestCount;
            public GraphicsBuffer vertex;
            public ComputeBuffer source14;
            public Mesh mesh;
            public int n,m,faces,level;
            public bool flight,terrace,fourDonors,compactNormals14;
            public Bounds bounds;
            public Bounds[] regions;
            public void Dispose(){
                nodes?.Dispose();seats?.Dispose();edges?.Dispose();drops?.Dispose();vertex?.Dispose();source14?.Dispose();
                if(mesh)Object.Destroy(mesh);
            }
        }
        readonly List<Chart> charts=new();
        // Charts execute consecutively. Only their published vertex streams
        // persist across dispatches. Reuse the two Jacobi work buffers.
        ComputeBuffer depthA,depthB,streamedNodes;
        int splitBytes14,requiredBytes14;
        bool reportedLease14;
        // The live hall is the sole owner. Requests and MPM grids borrow
        // this storage only between publications on the graphics queue.
        internal ComputeBuffer SharedSurvey=>surveyQuads!=null?streamedNodes:null;
        Vector4[] surveyQuads;
        ComputeBuffer emptyCuts;
        int[] surveyWords;
        // The source is always the original 13-word survey. Only the
        // four ordered edges are encoded. Keep a single temporary file
        // during a streamed session, with no second managed chart or
        // permanent asset. Validate every delta before enabling decoding.
        FileStream compactSurvey;
        bool PrepareSurvey14(int[] scratch){
            string temp=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"Temp");
            Directory.CreateDirectory(temp);
            string file=Path.Combine(temp,"JxSurvey-"+Guid.NewGuid().ToString("N")+".tmp");
            bool accepted=false;
            try{
                compactSurvey=new FileStream(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,
                    65536,FileOptions.DeleteOnClose|FileOptions.SequentialScan);
                var page=System.Runtime.InteropServices.MemoryMarshal.AsBytes(scratch.AsSpan());
                long total=0;
                foreach(var c in charts){
                    using var input=File.OpenRead(c.survey);
                    input.Position=c.offset;
                    c.packedOffset=compactSurvey.Position;
                    for(int start=0;start<c.n;){
                        int n=Math.Min(scratch.Length/13,c.n-start);
                        var left=page.Slice(0,n*52);
                        while(!left.IsEmpty){
                            int size=input.Read(left);
                            if(size==0)throw new EndOfStreamException(c.survey);
                            left=left.Slice(size);
                        }
                        for(int i=0;i<n;i++){
                            int k=start+i,a=i*13,b=i*10;
                            int x=k-scratch[a+8],y=scratch[a+9]-k;
                            int z=k-scratch[a+10],w=scratch[a+11]-k;
                            if((uint)x>1 || (uint)y>1 || (uint)z>32767 || (uint)w>32767 ||
                               k<x || k+y>=c.n || k<z || k+w>=c.n)return false;
                            // Read all overlapping fields before overwriting.
                            int seat=scratch[a+12];
                            for(int j=0;j<8;j++)scratch[b+j]=scratch[a+j];
                            scratch[b+8]=x|(y<<1)|(z<<2)|(w<<17);
                            scratch[b+9]=seat;
                        }
                        compactSurvey.Write(page.Slice(0,n*40));
                        start+=n;total+=n;
                    }
                }
                compactSurvey.Flush();
                if(compactSurvey.Length!=40L*total)throw new InvalidDataException("Short packed survey");
                Debug.Log($"FIRN_LINKS nodes={total} upload={total*40L} saved={total*12L}");
                return accepted=true;
            }catch(IOException ex){
                Debug.LogWarning("FIRN_LINKS using uncompressed survey "+ex.Message);
                return false;
            }finally{
                if(!accepted){compactSurvey?.Dispose();compactSurvey=null;}
            }
        }
        void UploadSurvey(Chart c){
            using var raw=compactSurvey==null?File.OpenRead(c.survey):null;
            var file=compactSurvey??raw;
            int words=compactSurvey!=null?10:13;
            file.Position=compactSurvey!=null?c.packedOffset:c.offset;
            // Keep a single contiguous upload page regardless of the GPU
            // stride. Read opaque bits directly, including IDs and NaN tags.
            var page=surveyQuads!=null
                ? System.Runtime.InteropServices.MemoryMarshal.AsBytes(surveyQuads.AsSpan())
                : System.Runtime.InteropServices.MemoryMarshal.AsBytes(surveyWords.AsSpan());
            for(int j=0;j<c.n*words;){
                int n=Math.Min(page.Length/4,c.n*words-j);
                var remaining=page.Slice(0,n*4);
                while(!remaining.IsEmpty){
                    int bytes=file.Read(remaining);
                    if(bytes==0)throw new EndOfStreamException(c.survey);
                    remaining=remaining.Slice(bytes);
                }
                if(surveyQuads!=null){
                    int rows=(n+3)/4;
                    if((j&3)!=0)throw new InvalidDataException("Unaligned survey page");
                    page.Slice(n*4,rows*16-n*4).Clear();
                    streamedNodes.SetData(surveyQuads,0,j/4,rows);
                }else streamedNodes.SetData(surveyWords,0,j,n);
                j+=n;
            }
        }
        readonly List<Material> legacy=new();
        Texture2D ground,roof;
        RenderTexture foot;
        int timberSeat,crestFrame,commitFrame,crestFit,crestApply,bankSpread,bankCommit,driftShoulder,settleToe,continueApron,joinApron,obstacle,nose,slumpA,slumpB,bankFlight,yieldA,yieldB,bulkA,bulkB,publish,bridgeX,bridgeZ,resetDrops,scatterDrops,settleDrops;
        ComputeShader cs;
        int publishRoof14;
        // A non-owning reference to the final, largest chart. It is
        // rebuilt after every packed roof, before any draw can sample it.
        GraphicsBuffer roofScratch14;
        int charge,returnBend,roofX,roofZ,recordDrift,carryDrift,apron,pool,fa,fb,pa,pb,settle,wideA,wideB,sample,forward,backward,clear,top,contour,rim;
        Material solid,film,deckSolid,deckFilm;
        bool ready;
        int attachCourt,settleApron,finalBankNormals;
        internal Vector4 FlightBounds14 {get; private set;}
        // Used only by the isolated archive comparison. Live defaults to the new solver.
        internal Vector4 CrestResponse {get;set;}
        internal bool ArchiveSurface { get; set; }
        internal int TriangleCount{get;private set;}
        internal bool PersistentContacts {get;set;}
        internal static SnowSolid Open(string file,int receivers,byte[] digest,Material pack,Material thin,
                                       BindFine bind,string local,params Material[] old){
            if(!File.Exists(file)||!thin||Array.IndexOf(Environment.GetCommandLineArgs(),"-legacy14")>=0)return null;
            var instance=new SnowSolid();
            try{instance.Init(file,receivers,digest,pack,thin,bind,local,old);return instance;}
            catch{instance.Dispose();throw;}
        }
        static Vector3 Point(BinaryReader f)=>new(f.ReadSingle(),f.ReadSingle(),f.ReadSingle());
        static Texture2D Atlas(BinaryReader f,int w,int h,TextureFormat format,int channels){
            var tex=new Texture2D(w,h,format,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            try{
            var dest=tex.GetRawTextureData<byte>();
            if(dest.Length!=checked(w*h*channels*2))throw new InvalidDataException("Survey atlas format");
            var staging=new byte[1<<20];
            for(int j=0;j<dest.Length;){
                int len=Math.Min(staging.Length,dest.Length-j);
                SnowInput.Fill(f,staging,len);
                Unity.Collections.NativeArray<byte>.Copy(staging,0,dest,j,len);j+=len;
            }
            tex.Apply(false,true);return tex;
        }
            catch{Object.Destroy(tex);throw;}
        }
        // The index-only companion pairs seven-point contact strips with
        // surveyed two-point relief chords. Validate every original index
        // before patching a streaming chunk. No extra vertices or draws.
        // Keep all physical support indices while solving. Re-index the
        // published roof in the original triangle order, including seams.
        static void BuildRoofPages14(Chart c,BinaryReader f,int nv,int[] offsets,int[] edits,int[] ints,byte[] bytes){
            long start=f.BaseStream.Position;
            int total=offsets[offsets.Length-1],capacity=65535;
            var parts=new List<SubMeshDescriptor>();
            var regions=new List<Bounds>();
            var source=new int[capacity];
            var indices=new ushort[ints.Length];
            int vertices=0;
            // Each entry is (absolute compact index + 1). Reset the map
            // logically by advancing the base, and only allocate per roof.
            int Walk(bool upload){
                f.BaseStream.Position=start;
                using var storage=new Unity.Collections.NativeArray<int>(nv,Unity.Collections.Allocator.Persistent);
                var mapped=storage;
                int first=0,used=0,baseIndex=0,region=0,cursor=0;
                void EndPart(int end){
                    if(used<1||end<=first)throw new InvalidDataException("Empty roof draw");
                    if(upload){
                        c.source14.SetData(source,0,baseIndex,used);
                        var bounds=c.regions[region];
                        parts.Add(new SubMeshDescriptor(first,end-first){
                            baseVertex=baseIndex,firstVertex=baseIndex,vertexCount=used,bounds=bounds});
                        regions.Add(bounds);
                    }
                    baseIndex+=used;used=0;first=end;
                }
                for(int at=0;at<total;){
                    int len=Math.Min(total-at,ints.Length/6*6);
                    SnowInput.Fill(f,bytes,len*4);Buffer.BlockCopy(bytes,0,ints,0,len*4);
                    while(edits!=null&&cursor<edits.Length&&edits[cursor]<at+len){
                        int ix=edits[cursor]-at;
                        if(ix<0||ints[ix]!=edits[cursor+1])throw new InvalidDataException("Stale roof seam indices");
                        ints[ix]=edits[cursor+2];cursor+=3;
                    }
                    for(int t=0;t<len;t+=3){
                        int pos=at+t;
                        if(pos==offsets[region+1]){EndPart(pos);region++;}
                        else if(used>capacity-3)EndPart(pos);
                        for(int j=t;j<t+3;j++){
                            int id=ints[j];
                            if((uint)id>=(uint)nv)throw new InvalidDataException("Invalid roof vertex");
                            int local=mapped[id]-baseIndex-1;
                            if(local<0){
                                local=used++;
                                mapped[id]=baseIndex+local+1;
                                if(upload)source[local]=id;
                            }
                            if(upload)indices[j]=(ushort)local;
                        }
                    }
                    if(upload)c.mesh.SetIndexBufferData(indices,0,at,len,Flags);
                    at+=len;
                }
                EndPart(total);
                if(region+2!=offsets.Length||cursor!=(edits?.Length??0))throw new InvalidDataException("Roof page coverage");
                if(upload&&edits!=null)Debug.Log($"SNOW_SEAMS {c.level} {cursor/3}");
                return baseIndex;
            }
            vertices=Walk(false);
            c.source14=new ComputeBuffer(vertices,4);
            // Only the final draw stream is quantized. No FP16 positions,
            // tags, inventory, or feedback into the next transport solve.
            c.compactNormals14=SystemInfo.SupportsVertexAttributeFormat(VertexAttributeFormat.SNorm16,4)
                && Array.IndexOf(Environment.GetCommandLineArgs(),"-jxNormal32")<0;
            var normal=c.compactNormals14?new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.SNorm16,4)
                :new VertexAttributeDescriptor(VertexAttribute.Normal);
            c.mesh.SetVertexBufferParams(vertices,new VertexAttributeDescriptor(VertexAttribute.Position),
                normal,new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            int stride=c.mesh.GetVertexBufferStride(0);
            if(stride!=(c.compactNormals14?28:32) || c.mesh.GetVertexAttributeOffset(VertexAttribute.Normal)!=12 ||
                c.mesh.GetVertexAttributeOffset(VertexAttribute.Color)!=stride-8)
                throw new InvalidDataException("Roof vertex layout");
            Debug.Log($"SNOW_ROOF_NORMALS level={c.level} stride={stride} bytesSaved={(32L-stride)*vertices}");
            c.mesh.SetIndexBufferParams(total,IndexFormat.UInt16);
            if(Walk(true)!=vertices)throw new InvalidDataException("Roof page count");
            c.regions=regions.ToArray();
            c.mesh.subMeshCount=parts.Count;
            for(int i=0;i<parts.Count;i++)c.mesh.SetSubMesh(i,parts[i],Flags);
            Debug.Log($"SNOW_ROOF_PAGES level={c.level} full={nv} draws={parts.Count} used={vertices} saved={32L*nv+2L*total-(4L+stride)*vertices}");
        }

        static int[] SeamEdits(Chart c,byte[] digest){
            if(c.flight||c.terrace||c.level<=0)return null;
            string file=Path.Combine(Application.streamingAssetsPath,"WetCorners14.bytes");
            if(!File.Exists(file) || (Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-cornerControl14")>=0))
                file=Path.Combine(Application.streamingAssetsPath,"Seams14.bytes");
            if(!File.Exists(file))return null;
            using var f=new BinaryReader(File.OpenRead(file));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXSEAM01")
                throw new InvalidDataException("Snow seam format");
            for(int j=0;j<32;j++)if(f.ReadByte()!=digest[j])throw new InvalidDataException("Rebake roof seams");
            while(f.BaseStream.Position<f.BaseStream.Length){
                int level=f.ReadInt32(),n=f.ReadInt32(),m=f.ReadInt32(),tri=f.ReadInt32(),count=f.ReadInt32();
                if(count<0||12L*count>f.BaseStream.Length-f.BaseStream.Position)throw new InvalidDataException("Roof seam length");
                if(level!=c.level){f.BaseStream.Seek(12L*count,SeekOrigin.Current);continue;}
                if(n!=c.n||m!=c.m||tri!=c.faces||count>tri*3)throw new InvalidDataException("Roof seam chart");
                var data=new int[3*count];
                for(int j=0;j<data.Length;j+=3){
                    int index=f.ReadInt32(),old=f.ReadInt32(),value=f.ReadInt32();
                    if(index<0||index>=3*tri||(j>0&&index<=data[j-3])||(uint)value>=n+Samples*m)
                        throw new InvalidDataException("Roof seam index");
                    data[j]=index;data[j+1]=old;data[j+2]=value;
                }
                return data;
            }
            throw new InvalidDataException("Missing roof seam level");
        }
        // Only full roof charts have matching chord indices. Use the spare
        // word on two-point cuts, never repack the axes on seven-point cuts.
        // Compare all six source words so a rebake cannot silently shift a wall.
        static void ReadSeats(Chart c,byte[] digest){
            if(c.flight||c.terrace||c.level<=0)return;
            string file=Path.Combine(Application.streamingAssetsPath,"TimberSeat14.bytes");
            using var f=new BinaryReader(File.OpenRead(file));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXSEAT01")
                throw new InvalidDataException("Invalid coping table");
            for(int j=0;j<32;j++)if(f.ReadByte()!=digest[j])throw new InvalidDataException("Rebake timber contacts");
            for(int i=1;i<=4;i++){
                int level=f.ReadInt32(),n=f.ReadInt32(),m=f.ReadInt32(),count=f.ReadInt32();
                if(level!=i||count<0||count>n/5||32L*count>f.BaseStream.Length-f.BaseStream.Position)
                    throw new InvalidDataException("Invalid timber stencils");
                if(c.level!=level){f.BaseStream.Position+=32L*count;continue;}
                if(n!=c.n||m!=c.m)throw new InvalidDataException("Rebake timber survey");
                if(count==0)return;
                // Parallel in-place transfers require disjoint ownership.
                var used=new System.Collections.BitArray(n);
                long pos=f.BaseStream.Position;
                for(int s=0;s<count;s++){
                    for(int t=0;t<5;t++){
                        int k=f.ReadInt32();
                        if((uint)k>=(uint)n||used[k])throw new InvalidDataException("Shared timber stencil");
                        used[k]=true;
                    }
                    float top=f.ReadSingle(),distance=f.ReadSingle(),part=f.ReadSingle();
                    if(!(Mathf.Abs(top)<1000&&distance>=0&&distance<=1&&part>0&&part<=1))
                        throw new InvalidDataException("Invalid timber limit");
                }
                f.BaseStream.Position=pos;
                c.seats=SnowInput.Load(f,count*8);c.seatCount=count;
                return;
            }
            throw new InvalidDataException("Missing timber level");
        }
        static ComputeBuffer ReadCuts(BinaryReader f, Chart c, byte[] digest){
            string path=Path.Combine(Application.streamingAssetsPath,"Throats14.bytes");
            string measured=Path.Combine(Application.streamingAssetsPath,"Measured14.bytes");
            bool hasMeasure=File.Exists(measured);
            if(hasMeasure)path=measured;
            if(c.flight || c.terrace || c.level<=0 || !File.Exists(path))
                return SnowInput.Load(f,checked(c.m*6));
            using var wall=new BinaryReader(File.OpenRead(path));
            if(System.Text.Encoding.ASCII.GetString(wall.ReadBytes(8))!=(hasMeasure?"JXWALL03":"JXWALL01"))
                throw new InvalidDataException("Invalid volume contact signature");
            for(int i=0;i<32;i++)if(wall.ReadByte()!=digest[i])
                throw new InvalidDataException("Rebuild volume contacts");
            for(int j=0;j<4;j++){
                int level=wall.ReadInt32(),n=wall.ReadInt32(),m=wall.ReadInt32(),size=wall.ReadInt32();
                int crests=hasMeasure?wall.ReadInt32():0;
                long length=32L*size+64L*crests;
                if(size<0 || size>m || crests<0 || crests>m || crests>n/3 || length>wall.BaseStream.Length-wall.BaseStream.Position)
                    throw new InvalidDataException("Invalid volume contact count");
                if(level!=c.level){wall.BaseStream.Seek(length,SeekOrigin.Current);continue;}
                if(c.n!=n || c.m!=m)throw new InvalidDataException("Stale volume contacts");
                // Contact records are sorted by cut index. Merge the
                // authenticated stream one page at a time, keeping source
                // words untouched until every lane of that record matches.
                const int capacity=8192;
                int pageSize=Math.Min(m,capacity);
                var words=new uint[6*pageSize];
                var page=new byte[24*pageSize];
                c.crestCount=crests;
                var buffer=new ComputeBuffer(checked(6*m+16*crests),4,ComputeBufferType.Raw);
                try{
                    int used=0,edge=size==0?m:wall.ReadInt32();
                    for(int start=0;start<m;start+=pageSize){
                        int rows=Math.Min(m-start,pageSize);
                        SnowInput.Fill(f,page,24*rows);
                        Buffer.BlockCopy(page,0,words,0,24*rows);
                        while(used<size && edge<start+rows){
                            if(edge<start)throw new InvalidDataException("Contact order");
                            int index=(edge-start)*6;
                            bool chord=words[index+3]==uint.MaxValue;
                            for(int lane=0;lane<6;lane++)
                                if(wall.ReadUInt32()!=words[index+lane])throw new InvalidDataException("Rebake changed contact");
                            uint location=wall.ReadUInt32();
                            if(chord){
                                if((location&0xffc00000u)!=0x7fc00000u || (location&4095u)==0 || (location&4095u)==4095)
                                    throw new InvalidDataException("Invalid wall coordinate");
                                words[index+2]=location;
                            }else{
                                float along=(location&65535u)/65535f;
                                float old=BitConverter.Int32BitsToSingle((int)words[index+5]);
                                int dy=(int)((location>>16)&32767u)-16384;
                                if(!hasMeasure || (location>>31)==0 || words[index]==words[index+1] ||
                                   !(along>.024f && along<.976f && Math.Abs(old-along)<.1671f) || Math.Abs(dy)>8500)
                                    throw new InvalidDataException("Invalid measured cut");
                                words[index+5]=location;
                            }
                            int next=++used<size?wall.ReadInt32():m;
                            if(next<=edge)throw new InvalidDataException("Contact order");
                            edge=next;
                        }
                        buffer.SetData(words,0,6*start,6*rows);
                    }
                    if(used!=size)throw new InvalidDataException("Contact outside chart");
                    // Append the contour neighbourhood to the same raw buffer.
                    // Destinations are unique. Every source is read-only.
                    int last=-1;
                    for(int offset=0;offset<16*crests;){
                        int take=Math.Min(16*crests-offset,words.Length);
                        for(int q=0;q<take;q++){
                            int index=wall.ReadInt32();
                            if(index<0||index>=m)throw new InvalidDataException("Crest index");
                            if(((q+offset)&15)==0){
                                if(index<=last)throw new InvalidDataException("Crest order");
                                last=index;
                            }
                            words[q]=(uint)index;
                        }
                        buffer.SetData(words,0,6*m+offset,take);offset+=take;
                    }
                    return buffer;
                }catch{buffer.Dispose();throw;}
            }
            throw new InvalidDataException("Missing contact chart");
        }
        void Init(string file,int count,byte[] digest,Material pack,Material thin,BindFine bind,string local,Material[] old){
            using var original=new BinaryReader(File.OpenRead(file));
            var f=original;
            if(f.ReadUInt32()!=0x56343153||f.ReadInt32()!=4)throw new InvalidDataException("Snow chart version");
            int num=f.ReadInt32(),n=f.ReadInt32(),w=f.ReadInt32(),h=f.ReadInt32();
            if(n!=count||num<1||num>1024||w!=2200||h!=2000)throw new InvalidDataException("Snow chart dimensions");
            for(int i=0;i<32;i++)if(f.ReadByte()!=digest[i])throw new InvalidDataException("Rebake contact graph");
            string path=Path.Combine(Application.streamingAssetsPath,"Terrace14.bytes");
            using var deck=(local==null||local=="post") && File.Exists(path) ?
                new BinaryReader(File.OpenRead(path)):null;
            if(deck!=null){
                if(System.Text.Encoding.ASCII.GetString(deck.ReadBytes(8))!="JXDECK02")
                    throw new InvalidDataException("Terrace chart version");
                for(int i=0;i<32;i++)if(deck.ReadByte()!=digest[i])throw new InvalidDataException("Rebake terrace");
                ground=Atlas(deck,w,h,TextureFormat.RHalf,1);
                f.BaseStream.Seek(2L*w*h,SeekOrigin.Current);
            }else ground=Atlas(f,w,h,TextureFormat.RHalf,1);
            // This atlas only clips fallback meshes. The live hall has
            // complete charts and does not bind any fallback materials.
            if(MeshCatchment.LiveHall && old.Length==0){
                long nbytes=checked(8L*w*h);
                if(nbytes<=0 || nbytes>f.BaseStream.Length-f.BaseStream.Position)
                    throw new EndOfStreamException("Missing fallback roof atlas");
                f.BaseStream.Seek(nbytes,SeekOrigin.Current);
                Debug.Log($"RELAY_UNUSED_ROOF bytesSaved={nbytes}");
            }else roof=Atlas(f,w,h,TextureFormat.RGBAHalf,4);
            string flightFile=Path.Combine(Application.streamingAssetsPath,"Flight14.bytes");
            using var flight=File.Exists(flightFile)?new BinaryReader(File.OpenRead(flightFile)):null;
            if(flight!=null){
                if(System.Text.Encoding.ASCII.GetString(flight.ReadBytes(8))!="JXFLGT02")
                    throw new InvalidDataException("Stair chart version");
                for(int i=0;i<32;i++)if(flight.ReadByte()!=digest[i])throw new InvalidDataException("Rebake stair survey");
            }
            bool stream=Application.isBatchMode&&Array.IndexOf(Environment.GetCommandLineArgs(),"-mpmStream14")>=0;
            bool packRoofs=stream && local==null && deck!=null &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-rimeProbe14")<0 &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-jxRoof32")<0;
            int maxNodes=0,maxSize=0;
            var ints=new int[262144];
            var bytes=new byte[ints.Length*4];
            Vector4 domain=new Vector4(local=="steps"?1:local=="edge"?2:local=="post"?3:0,0,0,0);
            if(deck!=null && local==null)domain.x=-1;
            for(int j=0;j<num+(deck!=null?1:0);j++){
                if(flight!=null && j==0){
                    // The corrected chart owns the entire flight. Advance the base
                    // stream over the retired record without uploading it twice.
                    int level=f.ReadInt32(),nodes=f.ReadInt32(),cuts=f.ReadInt32(),tris=f.ReadInt32();
                    f.BaseStream.Seek(24,SeekOrigin.Current);
                    int regions=f.ReadInt32();
                    if(level!=0||nodes<1||cuts<0||tris<1||regions<1)throw new InvalidDataException("Invalid old flight");
                    f.BaseStream.Seek(28L*regions+52L*nodes+24L*cuts+12L*tris,SeekOrigin.Current);
                    f=flight;
                }else if(j==1 && flight!=null){
                    if(flight.BaseStream.Position!=flight.BaseStream.Length)throw new InvalidDataException("Incomplete stair chart");
                    f=original;
                }
                if(j==num){
                    if(f.BaseStream.Position!=f.BaseStream.Length)throw new InvalidDataException("Bad chart length");
                    f=deck;
                }
                var c=new Chart{flight=j==0,terrace=j==num,level=f.ReadInt32(),n=f.ReadInt32(),m=f.ReadInt32(),faces=f.ReadInt32()};
                c.fourDonors=c.flight&&flight!=null;
                var lo=Point(f);var hi=Point(f);
                if(j==0){domain.y=lo.z;domain.z=hi.z;domain.w=Mathf.Max(Mathf.Abs(lo.x),Mathf.Abs(hi.x));FlightBounds14=domain;}
                if(c.n<1||c.n>8000000||c.faces<1||c.faces>16000000||c.m<0||c.m>3000000)
                    throw new InvalidDataException("Invalid volume sizes");
                int batches=f.ReadInt32();
                if(batches<1||batches>1024)throw new InvalidDataException("Invalid volume batch count");
                var offsets=new int[batches+1];c.regions=new Bounds[batches];
                for(int b=0;b<batches;b++){
                    int faces=f.ReadInt32();
                    if(faces<1||faces>c.faces)throw new InvalidDataException("Invalid volume batch");
                    offsets[b+1]=checked(offsets[b]+3*faces);
                    Vector3 min=Point(f),max=Point(f);
                    c.regions[b]=new Bounds((min+max)*.5f+Vector3.up*.45f,max-min+new Vector3(.13f,1.8f,.13f));
                }
                if(offsets[batches]!=c.faces*3)throw new InvalidDataException("Volume batch mismatch");
                bool superseded=deck!=null && !c.terrace && !c.flight && c.level==0;
                if(superseded || (local!=null && !c.terrace && (local=="steps"?j!=0:local=="edge"?c.level!=2:local=="eave"?c.level!=4:j==0||c.level!=0||hi.x<6||hi.z< -3||lo.z>5))){
                    f.BaseStream.Seek(52L*c.n+24L*c.m+12L*c.faces,SeekOrigin.Current);
                    continue;
                }
                charts.Add(c);
                c.bounds=new Bounds((lo+hi)*.5f+Vector3.up*.45f,hi-lo+new Vector3(.1f,1.8f,.1f));
                maxNodes=Math.Max(maxNodes,c.n);
                maxSize=Math.Max(maxSize,Math.Max(c.n,c.m));
                if(stream){
                    c.survey=((FileStream)f.BaseStream).Name;
                    c.offset=f.BaseStream.Position;
                    f.BaseStream.Seek(52L*c.n,SeekOrigin.Current);
                }else c.nodes=SnowInput.Load(f,13*c.n);
                c.edges=c.m>0?ReadCuts(f,c,digest):null;
                ReadSeats(c,digest);
                maxSize=Math.Max(maxSize,checked(c.crestCount*4));
                if(c.terrace){
                    c.fallCount=f.ReadInt32();
                    if(c.fallCount<=0||c.fallCount>c.n)throw new InvalidDataException("Terrace flow paths");
                    // The live contact solver owns runoff. Its playback-only
                // launch table would otherwise stay resident and unused.
                if(MeshCatchment.LiveHall)f.BaseStream.Seek(36L*c.fallCount,SeekOrigin.Current);
                else c.drops=SnowInput.Load(f,checked(c.fallCount*9));
                }
                c.mesh=new Mesh{indexFormat=IndexFormat.UInt32,name="Snow volume "+j};
                c.mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
                int nv=checked(c.n+c.m*Samples);
                if(packRoofs&&c.level>0&&!c.flight&&!c.terrace)
                    BuildRoofPages14(c,f,nv,offsets,SeamEdits(c,digest),ints,bytes);
                else{
                    c.mesh.SetVertexBufferParams(nv,new VertexAttributeDescriptor(VertexAttribute.Position),
                        new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
                    int total=3*c.faces;
                    c.mesh.SetIndexBufferParams(total,IndexFormat.UInt32);
                    var edits=SeamEdits(c,digest);
                    int cursor=0;
                    for(int at=0;at<total;){
                        int len=Math.Min(total-at,ints.Length);
                        SnowInput.Fill(f,bytes,len*4);Buffer.BlockCopy(bytes,0,ints,0,len*4);
                        while(edits!=null&&cursor<edits.Length&&edits[cursor]<at+len){
                            int ix=edits[cursor]-at;
                            if(ix<0||ints[ix]!=edits[cursor+1])throw new InvalidDataException("Stale roof seam indices");
                            ints[ix]=edits[cursor+2];cursor+=3;
                        }
                        c.mesh.SetIndexBufferData(ints,0,at,len,Flags);at+=len;
                    }
                    if(edits!=null)Debug.Log($"SNOW_SEAMS {c.level} {cursor/3}");
                    c.mesh.subMeshCount=batches;
                    for(int b=0;b<batches;b++){
                        var sub=new SubMeshDescriptor(offsets[b],offsets[b+1]-offsets[b]){bounds=c.regions[b],vertexCount=nv};
                        c.mesh.SetSubMesh(b,sub,Flags);
                    }
                }
                c.mesh.bounds=c.bounds;c.mesh.UploadMeshData(true);c.vertex=c.mesh.GetVertexBuffer(0);
                TriangleCount+=c.faces;
            }
            if(f.BaseStream.Position!=f.BaseStream.Length||charts.Count==0)throw new InvalidDataException("Incomplete snow chart");
            splitBytes14=checked((maxNodes*4+15)&~15);
            requiredBytes14=checked(splitBytes14+4*maxSize);
            if(stream){
                bool share=MeshCatchment.LiveHall && local==null && bind==null;
                bool probe=Array.IndexOf(Environment.GetCommandLineArgs(),"-jxSharedProbe")>=0;
                if(share||probe){
                    int width=PrepareSurvey14(ints)?10:13;
                    int slots=Math.Max(share?count:0,checked((maxNodes*width+3)/4));
                    streamedNodes=new ComputeBuffer(slots,16);
                    surveyQuads=new Vector4[ints.Length/4];
                    emptyCuts=new ComputeBuffer(6,4,ComputeBufferType.Raw);
                    emptyCuts.SetData(new uint[6]);
                    if(!share)Debug.Log($"SNOW_SURVEY_PROBE slots={slots} bytes={16L*slots}");
                    else Debug.Log($"SNOW_SHARED_SURVEY slots={slots} bytes={16L*slots} avoided={16L*count+52L*maxNodes-16L*slots-24}");
                }else streamedNodes=new ComputeBuffer(checked(maxNodes*13),4,ComputeBufferType.Raw);
                if(surveyQuads==null)surveyWords=ints;
                Debug.Log($"SNOW_SURVEY_PAGE bytes={ints.Length*4} released={(surveyQuads==null?1:2)*bytes.Length}");
                Debug.Log($"SNOW_SURVEY_STREAMED maxNodes={maxNodes} depthBytes={4L*(maxNodes+maxSize)}");
            }
            if(surveyQuads==null){
                depthA=new ComputeBuffer(maxNodes,4,ComputeBufferType.Raw);
                depthB=new ComputeBuffer(maxSize,4,ComputeBufferType.Raw);
            }
            solid=new Material(pack){name="统一承雪体"};
            film=new Material(thin){name="雪体薄层"};
            film.SetFloat("_VistaHorizon",PowderContactMaterial.VistaHorizon);
            cs=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/SnowSolid"));
            if(packRoofs){
                var last=charts[charts.Count-1];
                if(!last.terrace)throw new InvalidDataException("Missing roof staging chart");
                roofScratch14=last.vertex;
                foreach(var chart in charts)if(chart.source14!=null&&chart.n+Samples*chart.m>roofScratch14.count)
                    throw new InvalidDataException("Roof exceeds staging chart");
                publishRoof14=cs.FindKernel("PublishRoof14");
            }
            if(SharedSurvey!=null){
                cs.EnableKeyword("JX_SHARED_NODES");
                cs.SetInt("PackedLinks14",compactSurvey==null?0:1);
            }
            if(local==null||local=="steps"){
                attachCourt=cs.FindKernel("AttachCourt14");settleApron=cs.FindKernel("SettleApron14");
                finalBankNormals=cs.FindKernel("FinalBankNormals14");
                publish=cs.FindKernel("PublishFoot");
                foot=new RenderTexture(2200,38,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear){
                    name="Snow apron elevations",enableRandomWrite=true,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
                if(!foot.Create())throw new InvalidOperationException("Snow apron texture");
                var active=RenderTexture.active;
                try{RenderTexture.active=foot;GL.Clear(false,true,new Color(-100f,0,0,-100f));}
                finally{RenderTexture.active=active;}
                cs.SetFloat("FootZ",domain.y);cs.SetFloat("DeckZ",domain.z);cs.SetFloat("FlightSide14",domain.w);
                cs.SetTexture(publish,"FootHeights",foot);
            }
            if(deck!=null || (local=="steps" && Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-jxCourt14")>=0)){
                // The terrace and courtyard share the measured landing. Its own
                // fragments never participate in the legacy ownership clip.
                deckSolid=new Material(solid){name="平台连片雪面"};
                deckFilm=new Material(film){name="平台连片薄雪"};
                foreach(var m in new[]{deckSolid,deckFilm}){
                    m.SetFloat("_GraphEnabled",foot?-1f:0f);
                    m.SetVector("_GraphLocal",domain);
                    m.SetTexture("_GraphFloor",ground);
                    if(foot)m.SetTexture("_GraphFoot",foot);
                }
            }
            resetDrops=cs.FindKernel("ResetDrops");scatterDrops=cs.FindKernel("ScatterDrops");settleDrops=cs.FindKernel("SettleDrops");
            timberSeat=cs.FindKernel("TimberSeat14");
            slumpA=cs.FindKernel("SlumpAB");slumpB=cs.FindKernel("SlumpBA");
            driftShoulder=cs.FindKernel("DriftShoulder14");
            bankSpread=cs.FindKernel("BankSpread14");bankCommit=cs.FindKernel("BankCommit14");
            crestFrame=cs.FindKernel("CrestFrame14");commitFrame=cs.FindKernel("CommitCrestFrame14");
            crestFit=cs.FindKernel("FitCrest14");crestApply=cs.FindKernel("ApplyCrest14");
            continueApron=cs.FindKernel("ContinueApron14");joinApron=cs.FindKernel("JoinApron14");
            settleToe=cs.FindKernel("SettleToe14");obstacle=cs.FindKernel("Obstacle14");nose=cs.FindKernel("BridgeNose14");
            bankFlight=cs.FindKernel("BankFlight");yieldA=cs.FindKernel("YieldAB");yieldB=cs.FindKernel("YieldBA");
            bulkA=cs.FindKernel("FuseAB");bulkB=cs.FindKernel("FuseBA");
            bridgeX=cs.FindKernel("BridgeX");bridgeZ=cs.FindKernel("BridgeZ");
            recordDrift=cs.FindKernel("RecordDrift");carryDrift=cs.FindKernel("CarryDrift");
            apron=cs.FindKernel("Landing");pool=cs.FindKernel("PoolConnectedFlight");fa=cs.FindKernel("FairAB");fb=cs.FindKernel("FairBA");
            settle=cs.FindKernel("SettleFlight");
            charge=cs.FindKernel("BendCharge");returnBend=cs.FindKernel("BendSettle");
            roofX=cs.FindKernel("RoofX");roofZ=cs.FindKernel("RoofZ");
            pa=cs.FindKernel("PlinthAB");pb=cs.FindKernel("PlinthBA");
            wideA=cs.FindKernel("WideAB");wideB=cs.FindKernel("WideBA");
            sample=cs.FindKernel("SampleGraph");forward=cs.FindKernel("RelaxAB");backward=cs.FindKernel("RelaxBA");
            clear=cs.FindKernel("ResetBanks");top=cs.FindKernel("Surface");contour=cs.FindKernel("Contour");rim=cs.FindKernel("CloseRim");
            bind?.Invoke(cs,sample,.02f);
            foreach(var mat in old)if(mat){
                legacy.Add(mat);
                mat.SetTexture("_GraphFloor",ground);mat.SetTexture("_GraphRoof",roof);
                mat.SetVector("_GraphLocal",domain);
                if(foot)mat.SetTexture("_GraphFoot",foot);
            }
            Debug.Log($"SNOW_SOLID {charts.Count} charts {TriangleCount} faces");
        }
        internal void SelectFlightTangentControl(bool control){
            if(!Application.isBatchMode || charts.Count!=1 || !charts[0].flight)
                throw new InvalidOperationException("Isolated flight replay only");
            top=cs.FindKernel(control?"FlightTangentControl14":"Surface");
            Debug.Log("JX_COPING_CONTROL "+control);
        }
        internal void BindPublishedStock(BindFine bind)=>bind(cs,sample,.02f);
        internal void Enable(bool value){
            foreach(var m in legacy)if(m)m.SetFloat("_GraphEnabled",value?1f:0f);
        }
        internal void SetCrust(float value){
            solid.SetFloat("_LocalCrust",value);film.SetFloat("_LocalCrust",value);
            if(deckSolid){deckSolid.SetFloat("_LocalCrust",value);deckFilm.SetFloat("_LocalCrust",value);}
        }
        internal void Form(ComputeBuffer stock,float blend,CourtSurface14 court=null){
            GraphicsBuffer staging=null;
            if(surveyQuads==null)court?.Publish(stock);
            else{
                var candidate=court?.BeginPublish14(stock);
                long capacity=candidate!=null?(long)candidate.stride*candidate.count:0;
                if(capacity>=requiredBytes14 && (candidate.target&GraphicsBuffer.Target.Raw)!=0)
                    staging=candidate;
                else depthA??=new ComputeBuffer(requiredBytes14/4,4,ComputeBufferType.Raw);
                cs.SetInt("SplitBytes14",splitBytes14);
                if(!reportedLease14){
                    reportedLease14=true;
                    Debug.Log($"SNOW_COURT_STAGE split={splitBytes14} required={requiredBytes14} capacity={capacity} borrowed={staging!=null}");
                }
            }
            void BindDepth14(int kernel){
                if(staging!=null)cs.SetBuffer(kernel,"A",staging);
                else cs.SetBuffer(kernel,"A",depthA);
            }
            cs.SetFloat("Blend",blend);cs.SetBuffer(sample,"Stock",stock);
            cs.SetInt("ArchiveSurface14",ArchiveSurface?1:0);
            cs.SetVector("CrestResponse14",CrestResponse);
            foreach(var c in charts){
                if(c.survey!=null)UploadSurvey(c);
                var output14=c.source14!=null?roofScratch14:c.vertex;
                var nodes=c.nodes??streamedNodes;
                cs.SetInt("N",c.n);cs.SetInt("Edges",c.m);
                cs.SetInt("FlightColumn14",c.fourDonors?1:0);
                void Run(int k){
                    cs.SetBuffer(k,surveyQuads!=null?"SharedSurvey14":"Nodes",nodes);BindDepth14(k);
                    if(k!=sample && depthB!=null)cs.SetBuffer(k,"B",depthB);
                    bool crest=k==crestFit||k==crestApply||k==crestFrame||k==commitFrame;
                    if(crest||k==recordDrift||k==carryDrift||k==top||k==contour||k==rim||(c.flight&&k==publish))cs.SetBuffer(k,"Output",output14);
                    if(crest||k==bankSpread||k==bankCommit||k==driftShoulder||k==contour||k==rim||k==top)cs.SetBuffer(k,"Cuts",c.edges??emptyCuts??nodes);
                    if(k==scatterDrops)cs.SetBuffer(k,"Drops",c.drops);
                    if(k==timberSeat){
                        cs.SetInt("SeatCount14",c.seatCount);
                        cs.SetBuffer(k,"TimberSeats14",c.seats);
                    }
                    int items=k==timberSeat?c.seatCount:crest?c.crestCount:k==scatterDrops?c.fallCount:(k==bankSpread||k==bankCommit||k==driftShoulder||k==contour||k==rim||k==clear?c.m:c.n);
                    cs.Dispatch(k,(items+127)/128,1,1);
                }
                Run(sample);
                if(c.terrace){
                    Run(bridgeX);Run(bridgeZ);
                    if(!PersistentContacts&&c.drops!=null){Run(resetDrops);Run(scatterDrops);Run(settleDrops);}
                }
                Run(wideA);Run(wideB);Run(forward);Run(backward);Run(forward);Run(backward);
                if(c.flight){Run(recordDrift);Run(pool);if(!ArchiveSurface)Run(bankFlight);Run(settle);Run(apron);}
                if(c.level>0&&!c.flight){
                    Run(roofX);Run(roofZ);
                    // Couple adjacent tile channels after the finite strip solve.
                    for(int it=0;it<4;it++){Run(fa);Run(fb);}
                    if(!ArchiveSurface)for(int it=0;it<6;it++){Run(slumpA);Run(slumpB);}
                    if(!ArchiveSurface&&c.seatCount>0)Run(timberSeat);
                }else if(c.flight)for(int it=0;it<3;it++){Run(fa);Run(fb);}
                else for(int it=0;it<3;it++){Run(pa);Run(pb);}
                if(c.terrace)for(int it=0;it<3;it++){Run(forward);Run(backward);}
                // The end of a rail can feed the landing during both obstacle passes.
                // Bind this chart before either pass, never inherit the previous chart.
                bool paired=c.flight && foot && court!=null && c.m>0 && !ArchiveSurface;
                cs.SetInt("HasApron14",paired?1:0);
                if(c.flight){
                    Run(carryDrift);
                    if(!ArchiveSurface){Run(obstacle);Run(nose);}
                    if(!ArchiveSurface)for(int j=0;j<9;j++){Run(yieldA);Run(yieldB);}
                    for(int i=0;i<2;i++){Run(charge);Run(returnBend);}
                }
                if(!ArchiveSurface){
                    // Two more reciprocal sweeps distribute a confined
                    // contact over the neighbouring wet cells of a plinth.
                    int pairs=c.terrace?3:1;
                    for(int i=0;i<pairs;i++){Run(bulkA);Run(bulkB);}
                }
                if(c.flight && !ArchiveSurface && c.m>0){
                    Run(driftShoulder);
                    for(int t=0;t<2;t++){Run(bankSpread);Run(bankCommit);}
                    Run(settleToe);
                    // The stone side slopes across the riser. After along-run
                    // closure, enforce its lateral contact again on the final
                    // wet run, using the same paired debits as the first pass.
                    Run(obstacle);Run(nose);
                }
                if(paired){Run(continueApron);Run(joinApron);}
                if(c.m>0)Run(clear);Run(top);
                // Refit shared supports before resolving their riser and
                // free-edge triangles. Never move a seat after its fan.
                if(paired){
                    court.BindApron(cs,attachCourt);
                    cs.SetBuffer(attachCourt,surveyQuads!=null?"SharedSurvey14":"Nodes",nodes);
                    BindDepth14(attachCourt);
                    cs.SetBuffer(attachCourt,"Output",c.vertex);
                    cs.SetBuffer(attachCourt,"Cuts",c.edges);
                    cs.Dispatch(attachCourt,(c.m+127)/128,1,1);
                    cs.SetBuffer(settleApron,surveyQuads!=null?"SharedSurvey14":"Nodes",nodes);
                    cs.SetBuffer(settleApron,"Output",c.vertex);
                    cs.SetBuffer(settleApron,"Cuts",c.edges);
                    cs.Dispatch(settleApron,(c.m+127)/128,1,1);
                }
                if(c.flight && !ArchiveSurface && c.m>0){
                    cs.SetBuffer(finalBankNormals,surveyQuads!=null?"SharedSurvey14":"Nodes",nodes);
                    cs.SetBuffer(finalBankNormals,"Output",c.vertex);
                    cs.SetBuffer(finalBankNormals,"Cuts",c.edges);
                    cs.Dispatch(finalBankNormals,(c.m+127)/128,1,1);
                }
                if(c.m>0)Run(contour);
                if(!ArchiveSurface && c.crestCount>0){
                    cs.SetInt("CrestCount14",c.crestCount);
                    for(int pass=0;pass<2;pass++){Run(crestFit);Run(crestApply);}
                    Run(crestFrame);Run(commitFrame);
                }
                // A free return can start on a contour point. Close only
                // after fitting its final contact position.
                if(c.m>0 && (c.level!=0||c.terrace||c.flight))Run(rim);
                if(c.flight&&foot)Run(publish);
                if(c.source14!=null){
                    cs.SetBuffer(publishRoof14,"Output",output14);
                    cs.SetBuffer(publishRoof14,"RoofDraw14",c.vertex);
                    cs.SetBuffer(publishRoof14,"RoofSource14",c.source14);
                    cs.SetInt("RoofCount14",c.source14.count);
                    cs.SetInt("RoofStride14",c.mesh.GetVertexBufferStride(0));
                    cs.Dispatch(publishRoof14,(c.source14.count+127)/128,1,1);
                }
            }
            if(surveyQuads!=null)court?.FinishPublish14(stock);
            if(!ready){ready=true;Enable(true);}
        }
#if UNITY_EDITOR
        // Fast, explicit DX11 editor check of the actual page builder and
        // draw UAV. Invoke in a separate batch process. No scene is saved.
        public static void CheckRoofPackets14(){
            if(!Application.isBatchMode || Application.isPlaying)throw new InvalidOperationException();
            var shader=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/SnowSolid"));
            var temp=new Mesh{name="Roof draw layout check",vertexBufferTarget=GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.Vertex};
            using var chart=new Chart{mesh=temp,level=1,regions=new[]{new Bounds(Vector3.zero,Vector3.one*2f)}};
            try{
                using var f=new BinaryReader(new MemoryStream(new byte[]{2,0,0,0,0,0,0,0,1,0,0,0}));
                BuildRoofPages14(chart,f,3,new[]{0,3},null,new int[6],new byte[24]);
                temp.UploadMeshData(true);
                int stride=temp.GetVertexBufferStride(0);
                chart.vertex=temp.GetVertexBuffer(0);
                using var src=new ComputeBuffer(24,4,ComputeBufferType.Raw);
                float[] input={0,0,1,-.8f,.6f,0,4.007f,.007f,1,1,0,0,-1,0,1.4f,.02f,0,1,0,0,.8f,-.6f,0,.0001f};
                src.SetData(input);
                shader.EnableKeyword("JX_SHARED_NODES");
                int k=shader.FindKernel("PublishRoof14");
                shader.SetBuffer(k,"Output",src);
                shader.SetBuffer(k,"RoofDraw14",chart.vertex);
                shader.SetBuffer(k,"RoofSource14",chart.source14);
                shader.SetInt("RoofCount14",chart.source14.count);
                shader.SetInt("RoofStride14",stride);
                shader.Dispatch(k,1,1,1);
                var read=AsyncGPUReadback.Request(chart.vertex,3*stride,0);
                read.WaitForCompletion();
                if(read.hasError)throw new IOException("Roof packet readback");
                var f32=read.GetData<float>();
                var i16=read.GetData<short>();
                for(int i=0;i<3;i++)for(int j=0;j<8;j++){
                    int pos=i*stride/4;
                    float actual=stride==32||j<3?f32[pos+j]:j>=6?f32[pos+j-1]:i16[2*pos+j+3]/32767f;
                    float expected=input[((i+2)%3)*8+j];
                    if(float.IsInfinity(actual) || float.IsNaN(actual) || Mathf.Abs(actual-expected)>((j>=3&&j<6)?.0000154f:0f))
                        throw new InvalidDataException($"Roof record {i} field {j}: {actual} vs {expected}");
                }
                Debug.Log($"ROOF_PACKET_PASS stride={stride} fields=24");
            }finally{
                chart.mesh=null;
                chart.vertex?.Dispose();chart.vertex=null;
                Object.DestroyImmediate(temp);Object.DestroyImmediate(shader);
            }
        }
        // Editor-only inspection of actual published positions. Page GPU readback
        // so a diagnostic never needs a second copy of the complete chart.
        internal void ProjectSection14(Camera eye,string file,bool flight){
            if(!Application.isBatchMode || !ready)return;
            var view=Matrix4x4.TRS(eye.transform.position,eye.transform.rotation,Vector3.one).inverse;
            float focal=552.5f/Mathf.Tan(eye.fieldOfView*Mathf.Deg2Rad*.5f);
            using var dest=new BinaryWriter(File.Create(file));
            foreach(var c in charts){
                if(c.flight!=flight)continue;
                int total=c.source14?.count??(c.n+c.m*Samples),stride=c.mesh.GetVertexBufferStride(0);
                int[] remap=c.source14==null?null:new int[65536];
                for(int at=0;at<total;at+=65536){
                    int count=Math.Min(total-at,65536);
                    if(remap!=null)c.source14.GetData(remap,0,at,count);
                    var read=AsyncGPUReadback.Request(c.vertex,count*stride,at*stride);
                    read.WaitForCompletion();
                    if(read.hasError)throw new IOException("Crest projection");
                    var data=read.GetData<float>();
                    for(int i=0;i<count;i++){
                        int j=i*(stride/4);
                        var s=view.MultiplyPoint3x4(new Vector3(data[j],data[j+1],data[j+2]));
                        if(s.z<eye.nearClipPlane)continue;
                        float x=1279.5f+focal*s.x/s.z,y=552f-focal*s.y/s.z;
                        if(flight?(x<1560||x>1820||y<440||y>815):(x<300||x>900||y<180||y>530))continue;
                        dest.Write(remap==null?at+i:remap[i]);dest.Write(c.n);dest.Write(x);dest.Write(y);dest.Write(s.z);
                        if(c.compactNormals14){
                            var normal=read.GetData<short>();
                            for(int h=0;h<3;h++)dest.Write(data[j+h]);
                            for(int h=0;h<3;h++)dest.Write(normal[2*j+6+h]/32767f);
                            dest.Write(data[j+5]);dest.Write(data[j+6]);
                        }else for(int h=0;h<8;h++)dest.Write(data[j+h]);
                    }
                }
            }
        }
        internal void CaptureApron(string file){
            if(!foot || !Application.isBatchMode)return;
            var read=AsyncGPUReadback.Request(foot,0);read.WaitForCompletion();
            if(read.hasError)throw new IOException("Apron readback failed");
            SnowInput.SaveSnapshot14(file,read);
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-jxStrip14")>=0){
                foreach(var c in charts)if(c.flight){
                    var strip=AsyncGPUReadback.Request(c.vertex,c.n*32,0);strip.WaitForCompletion();
                    if(strip.hasError)throw new IOException("Flight strip readback failed");
                    var data=strip.GetData<float>();
                    // Only the isolated, explicitly requested strip probe writes the
                    // native record used to project measured risers into the photos.
                    if(Array.IndexOf(Environment.GetCommandLineArgs(),"-jxFocus")>=0)
                        SnowInput.SaveSnapshot14(file+".profile",strip);
                    using var output=new BinaryWriter(File.Create(file+".sides"));
                    for(int i=0;i<c.n;i++){
                        if(Mathf.Abs(data[8*i])<FlightBounds14.w-.40f)continue;
                        output.Write(i);
                        for(int j=0;j<8;j++)output.Write(data[i*8+j]);
                    }
                }
            }
        }
#endif
        internal void SubmitCourt(CourtSurface14 court){
            if(ready)court.Submit(deckSolid??solid,deckFilm??film);
        }
        internal void Submit(bool thin=true,bool shadow=true){
            if(!ready)return;
            var rp=new RenderParams(solid){shadowCastingMode=shadow?ShadowCastingMode.On:ShadowCastingMode.Off,
                receiveShadows=true,motionVectorMode=MotionVectorGenerationMode.ForceNoMotion};
            foreach(var c in charts){
                rp.material=c.terrace?deckSolid:solid;
                for(int b=0;b<c.regions.Length;b++){
                    rp.worldBounds=c.regions[b];Graphics.RenderMesh(rp,c.mesh,b,Matrix4x4.identity);
                }
            }
            if(!thin)return;
            rp.shadowCastingMode=ShadowCastingMode.Off;
            foreach(var c in charts){
                rp.material=c.terrace?deckFilm:film;
                for(int b=0;b<c.regions.Length;b++){
                    rp.worldBounds=c.regions[b];Graphics.RenderMesh(rp,c.mesh,b,Matrix4x4.identity);
                }
            }
        }
        public void Dispose(){
            Enable(false);
            foreach(var c in charts)c.Dispose();charts.Clear();
            compactSurvey?.Dispose();compactSurvey=null;
            streamedNodes?.Dispose();depthA?.Dispose();depthB?.Dispose();
            emptyCuts?.Dispose();surveyWords=null;surveyQuads=null;
            if(solid)Object.Destroy(solid);if(film)Object.Destroy(film);
            if(deckSolid)Object.Destroy(deckSolid);if(deckFilm)Object.Destroy(deckFilm);
            if(foot){foot.Release();Object.Destroy(foot);}
            if(ground)Object.Destroy(ground);if(roof)Object.Destroy(roof);if(cs)Object.Destroy(cs);
        }
    }
}