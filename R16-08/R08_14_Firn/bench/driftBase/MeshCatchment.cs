using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow
{
    // The survey tables can exceed the remaining process commit during
    // startup. Read exactly one bounded page, including on short file reads.
    internal static class SnowInput {
        static byte[] auditPage;
        internal static void SaveSnapshot14(string file,AsyncGPUReadbackRequest read){
            using var output=File.Create(file);
            var data=read.GetData<byte>();
            auditPage??=new byte[4194304];
            for(int offset=0;offset<data.Length;offset+=auditPage.Length){
                int size=Math.Min(auditPage.Length,data.Length-offset);
                Unity.Collections.NativeArray<byte>.Copy(data,offset,auditPage,0,size);
                output.Write(auditPage,0,size);
            }
        }
#if UNITY_EDITOR
    // Serialized on the editor thread. Bound both staging and managed memory
    // even for full-hall stock, child inventory and per-site audit captures.
    internal static void WritePublished(string path,ComputeBuffer b){
        // Multiple Request() results may stay alive until the next player
        // frame. The final audit exports all inventories in a single frame.
        // Own a single destination and recycle it only after the fence.
        const int pageBytes=1<<20;
        if(b.stride<=0||b.stride>pageBytes)throw new IOException("Invalid audit stride");
        auditPage??=new byte[pageBytes];
        var page=new Unity.Collections.NativeArray<byte>(pageBytes,
            Unity.Collections.Allocator.Persistent,Unity.Collections.NativeArrayOptions.UninitializedMemory);
        try{
            using var output=File.Create(path);
            for(int start=0;start<b.count;){
                int n=Math.Min(b.count-start,pageBytes/b.stride);
                int bytes=n*b.stride;
                var raw=AsyncGPUReadback.RequestIntoNativeArray(ref page,b,bytes,checked(start*b.stride));
                raw.WaitForCompletion();
                if(raw.hasError)throw new IOException(path);
                Unity.Collections.NativeArray<byte>.Copy(page,0,auditPage,0,bytes);
                output.Write(auditPage,0,bytes);
                start+=n;
            }
        }finally{page.Dispose();}
    }
#endif
        internal static void Fill(BinaryReader input,byte[] page,int length){
            int at=0;
            while(at<length){
                int n=input.Read(page,at,length-at);
                if(n==0)throw new EndOfStreamException();
                at+=n;
            }
        }
        internal static ComputeBuffer Load(BinaryReader input,int words,SupportedRisers risers=null,bool packAperture=false,byte[] roles=null){
            if(packAperture&&roles!=null&&roles.Length!=words)throw new InvalidDataException("Aperture role count");
            if(packAperture){
                if(risers!=null)throw new InvalidDataException("Cone cannot contain risers");
                return SkyPages14.Upload(input,words,true,(data,at,count)=>{
                    // Only the population of the eight vertical rays enters
                    // spread(). Keep the 24 directional samples verbatim.
                    for(int i=0;i<count;i++){
                        uint x=data[i]>>24;
                        x-=((x>>1)&0x55u);
                        x=(x&0x33u)+((x>>2)&0x33u);
                        uint hits=(x+(x>>4))&15u;
                        int role=roles==null?0:roles[at+i];
                        data[i]=(data[i]&0xffffffu)|(hits<<24)|((role>=1&&role<=4)?0x10000000u:0u);
                    }
                });
            }
            int chunk=Math.Min(words,262144);
            var bytes=new byte[chunk*4];
            var data=new uint[chunk];
            var buffer=new ComputeBuffer(words,4,ComputeBufferType.Raw);
            try{
                for(int at=0;at<words;at+=chunk){
                    int count=Math.Min(chunk,words-at);
                    Fill(input,bytes,count*4);
                    Buffer.BlockCopy(bytes,0,data,0,count*4);
                    risers?.Attach(data,at,count);
                    buffer.SetData(data,0,at,count);
                }
                return buffer;
            }catch{buffer.Dispose();throw;}
        }
    }

    // A baked mesh region can contain any number of vertically separated supports at one XZ.
    // Only the small cylindrical fields cross the CPU/GPU boundary during simulation.
    internal sealed class MeshCatchment : ILayeredColumnCatchment, IDisposable
    {
        readonly ComputeShader shader;
        readonly ComputeBuffer windCone, surfaceTags;
        readonly int count,advance,advanceAudit,form,clear;
        // Match the publication boundary of the parent inventory. A partial tick
        // must never expose newer age classes than the displayed snow.
        ComputeBuffer ageClasses;
        bool slicedAge14;
        int publishAge14;
        readonly ComputeBuffer bed,flow,features;
        readonly ComputeBuffer windShape,windWake,windRows,windBins;
        readonly ColumnWind.GpuVector[] wake;
        readonly int windCount,resolveWind;
        readonly ColumnFootfall footfall;
        readonly int landColumn;
        StormSkyProfiles stormSky;
        ComputeBuffer current,next,budget,nextBudget;
        internal ComputeBuffer Published=>current;
        ComputeBuffer siteAudit;
        bool collectBudget,auditingTick;
        int StepKernel=>auditingTick?advanceAudit:advance;
        readonly Mesh mesh;
        // Simulation-only batch. The full gallery renderer consumes the
        // resulting stock in a second session. No physics input may depend
        // on this switch. Ordinary Play Mode always loads the renderer.
        internal static bool ClimateOnly {
            get {
#if UNITY_EDITOR
                return Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(),"SnowRoute.Solve")>=0;
#else
                return false;
#endif
            }
        }
        // Same receiver graph as the full weather route. The continuous
        // charts own the renderable snow in this profile. Do not retain
        // retired mesh, close-up or duplicate index streams as well.
        internal static readonly bool LiveHall=Application.isBatchMode &&
            Array.IndexOf(Environment.GetCommandLineArgs(),"-syncHall14")>=0;
        internal int livePublications,liveSubmissions;
        readonly DetailCatchment details;
        readonly LipLanding landing;
        float preparedAccumulated;
        readonly Func<float> settlingSpeed;
        internal Lazy<byte[]> InputDigest { get; private set; }
        readonly PhotoCatchment photo;
        readonly SeatedSurface seats;
        readonly EaveSurface eaves;
        readonly EaveSurface backing,returns;
        readonly VistaSurface vista;
        bool wide;
        internal bool DistantView=>wide && Panorama;
        int weatherAge,impactClock14,publicationFrame=-1;
        bool deferredOnce;
#if UNITY_EDITOR
        internal int StaggeredFrames {get; private set;}
#endif
        float lastAmount;
        bool Panorama=>vista!=null && !limited && singleEye && (photo?.ActiveMask??0)==0;
        readonly SheetBonds joints;
        readonly BuildingTransport transport;
        internal SnowMPM Material=>transport?.Material;
        internal ComputeBuffer BetweenWeatherSteps=>transport?.BetweenWeatherSteps;
        internal ComputeBuffer SurveyRoles=>surfaceTags;
        public bool HasBreezeSky { get; private set; }
        public bool PhotoEnabled=>photo!=null&&photo.Enabled;
        public string PhotoStatus=>photo==null?"缺少近景数据":!photo.Enabled?"基础雪面":photo.ActiveMask==0?"远景雪面":"近景细化";
        public int FineTriangles=>details?.Triangles??0;
        readonly GraphicsBuffer indicesLive, args;
        readonly ComputeBuffer all;
        readonly int compact,scope,resetDraw;
        int stagedGroups;
        internal bool SlicePending=>stagedGroups==0;
        ComputeBuffer footprintRows;
        int footprintKernel;
        float previousFootprintSector=float.NaN;
        Vector4 preparedWind;
        Vector2 preparedFlightWind;
        readonly ComputeBuffer included;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] boundsPlanes=new Vector4[6];
        Camera singleEye;
        Light sun;
        Matrix4x4 cachedVP;
        Vector3 lastEye;
        bool havePose;
        internal bool CutFrame {get;private set;}
        Vector3 lightRay;
        // Use the previous set only while the entire new frustum remains
        // inside its conservative expansion over the finite scene bounds.
        bool limited,viewChanged,farForm;
        readonly Plane[] candidate=new Plane[6];
        const float Guard=1.35f;
        public void SetInspectionView(Camera camera,Light directional){singleEye=camera;sun=directional;}
        public void TogglePhoto(float blend){
            if(photo==null)return;
            photo.Enabled=!photo.Enabled;photo.UpdateCamera(singleEye);Cull();Draw(blend);
        }
        public void UpdateView(float blend,bool immediate){
            if(mesh==null)return;
            CutFrame=false;
            if(singleEye){
                var pos=singleEye.transform.position;
                CutFrame=havePose&&(pos-lastEye).sqrMagnitude>9;
                lastEye=pos;havePose=true;
            }
            bool photoChanged=photo!=null&&photo.UpdateCamera(singleEye);
            void RefreshPhoto(){if(photoChanged){viewChanged=true;if(immediate)Draw(blend);}}
            bool next=singleEye&&sun&&singleEye.isActiveAndEnabled&&sun.isActiveAndEnabled&&
                sun.type==LightType.Directional&&Vector3.Distance(singleEye.transform.position,
                mesh.bounds.ClosestPoint(singleEye.transform.position))<mesh.bounds.size.magnitude*.32f;
            if(!next&&!limited){RefreshPhoto();return;}
            if(next){
                var vp=singleEye.cullingMatrix;var ray=sun.transform.forward;
                if(limited&&cachedVP.Equals(vp)&&lightRay.Equals(ray)){RefreshPhoto();return;}
                GeometryUtility.CalculateFrustumPlanes(vp,candidate);
                bool reuse=limited&&lightRay.Equals(ray);
                Bounds b=mesh.bounds;
                for(int i=0;i<6&&reuse;i++){
                    Vector3 delta=candidate[i].normal-planes[i].normal;
                    float span=Vector3.Dot(new Vector3(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z)),b.extents);
                    if(Vector3.Dot(delta,b.center)+candidate[i].distance-planes[i].distance+span>Guard)reuse=false;
                }
                if(reuse){RefreshPhoto();return;}
                cachedVP=vp;lightRay=ray;
                for(int i=0;i<6;i++){
                    planes[i]=candidate[i];var n=planes[i].normal;
                    boundsPlanes[i]=new Vector4(n.x,n.y,n.z,planes[i].distance+Guard);
                }
                shader.SetVectorArray("ViewPlanes",boundsPlanes);shader.SetVector("LightRay",lightRay);
                Run(scope);
            }
            limited=next;
            shader.SetInt("Limited",limited?1:0);
            viewChanged=true;if(immediate)Draw(blend);
        }
        readonly GraphicsBuffer.IndirectDrawIndexedArgs[] resetArgs={new GraphicsBuffer.IndirectDrawIndexedArgs{instanceCount=1},new GraphicsBuffer.IndirectDrawIndexedArgs{instanceCount=1}};
        readonly Material mat;
        readonly Material contactFilm,surfaceSolid,undercoat,vistaFilm;
        readonly SnowSolid snowSolid;
        readonly CourtSurface14 court;
        public bool Display=true;
        internal int ReviewMask=7;
#if UNITY_EDITOR
        public void InspectProfile(string file)=>vista?.InspectProfile(file);
        public void InspectReturns(string folder){
            eaves?.InspectReturns(Path.Combine(folder,"rim.bin"));
            backing?.InspectReturns(Path.Combine(folder,"backing.bin"));
        }
        public void SampleStock(string file) {
            var raw=AsyncGPUReadback.Request(current);raw.WaitForCompletion();
            if(raw.hasError)throw new IOException("Stock readback failed");
            File.WriteAllBytes(file,raw.GetData<byte>().ToArray());
        }
#endif
        public void Submit(){
            if(!Display)return;
            if(LiveHall){snowSolid.Submit();snowSolid.SubmitCourt(court);transport.DrawChunks(mat);liveSubmissions++;return;}
            if(mesh==null)return;
            if((ReviewMask&4097)==1)snowSolid?.Submit((ReviewMask&64)==0,(ReviewMask&8192)==0);
            var rp=new RenderParams(mat){worldBounds=mesh.bounds,shadowCastingMode=ShadowCastingMode.On,
                receiveShadows=true,motionVectorMode=MotionVectorGenerationMode.ForceNoMotion};
            if((ReviewMask&257)==1)Graphics.RenderMeshIndirect(rp,mesh,args,2);
            if((ReviewMask&513)==1)vista?.Submit(rp);
            bool withPhoto=(ReviewMask&4)!=0&&photo!=null && photo.ActiveMask!=0;
            // The unified body includes the rolled clay lip and its seat.
            // Retain the old pair only for the legacy path and diagnostics.
            bool rimLayers=snowSolid==null||(ReviewMask&2048)!=0;
            bool timberEdges=(ReviewMask&1024)==0;
            rp.material=surfaceSolid;
            if(rimLayers&&(ReviewMask&17)==1)eaves?.Submit(rp);
            if(rimLayers&&(ReviewMask&129)==1)backing?.Submit(rp);
            if(timberEdges&&(ReviewMask&257)==1)returns?.Submit(rp);
            if((ReviewMask&33)==1)seats?.Submit(rp);
            if((ReviewMask&2)!=0)details?.Submit(rp);
            if(withPhoto)photo.Submit(rp);
            rp.shadowCastingMode=ShadowCastingMode.Off;
            if(contactFilm&&(ReviewMask&64)==0){
                rp.material=vistaFilm;
                if((ReviewMask&513)==1)vista?.Submit(rp,true);
                rp.material=undercoat;
                if(rimLayers&&(ReviewMask&17)==1)eaves?.Submit(rp,true);
                if(rimLayers&&(ReviewMask&129)==1)backing?.Submit(rp,true);
                if(timberEdges&&(ReviewMask&257)==1)returns?.Submit(rp,true);
                rp.material=contactFilm;
                if((ReviewMask&33)==1)seats?.Submit(rp);
                if((ReviewMask&257)==1)Graphics.RenderMeshIndirect(rp,mesh,args);
                if((ReviewMask&2)!=0)details?.Submit(rp);
                if(withPhoto)photo.Submit(rp);
            }
        }
        void Cull(){
            viewChanged=false;weatherAge=0;deferredOnce=false;
            farForm=false;
            wide=Panorama;shader.SetInt("Wide",wide?1:0);
            photo?.Invalidate();
            shader.SetInt("PhotoMask",photo?.ActiveMask??0);
            shader.Dispatch(resetDraw,1,1,1);
            shader.SetBuffer(compact,"Prev",current);
            shader.Dispatch(compact,(Triangles+255)/256,1,1);
            details?.Select(current,included,limited,photo?.ActiveMask??0);
        }
        readonly GraphicsBuffer vertices;
        readonly float[] sky;
        readonly float pitch,x0,z0;
        readonly int nx,nz;
        // The hall and the surrounding terrain retain separate inventories.
        // Look up actual ground supports, never a roof in the same XZ column.
        readonly int[] paving;
        public int Apron(float x,float z){
            if(paving==null)return -1;
            int k=Mathf.Clamp(Mathf.RoundToInt((x-x0)/pitch),0,nx-1);
            int l=Mathf.Clamp(Mathf.RoundToInt((z-z0)/pitch),0,nz-1);
            return paving[l*nx+k]-1;
        }
        readonly FlightSupports flight;
        readonly string bedPath;
        internal float FlightFloor=>flight.Bottom;
        public readonly Solid[] Bodies;
        public readonly MeshRenderer Renderer;
        public readonly int Triangles;
        public Bounds Limits=>mesh.bounds;
        static float[] Read(BinaryReader r,int n){
            var a=new float[n];Buffer.BlockCopy(r.ReadBytes(n*4),0,a,0,n*4);return a;
        }
        static BinaryReader OpenSupportCover(string path,int nodes,Lazy<byte[]> digest,out int indexCount){
            indexCount=0;
            if(!File.Exists(path+".cover"))return null;
            var r=new BinaryReader(File.OpenRead(path+".cover"));
            try{
                if(r.ReadUInt32()!=0x5643584a||r.ReadInt32()!=2||r.ReadInt32()!=nodes)
                    throw new InvalidDataException("Wrong support-cover header");
                indexCount=checked(3*r.ReadInt32());
                if(indexCount<0||r.BaseStream.Length!=48L+indexCount*4L)
                    throw new InvalidDataException("Wrong support-cover length");
                var tag=r.ReadBytes(32);
                for(int i=0;i<tag.Length;i++)if(tag[i]!=digest.Value[i])
                    throw new InvalidDataException("Support cover was baked for a different receiver");
                return r;
            }catch{r.Dispose();throw;}
        }
        public MeshCatchment(string path,Material snow,Transform root,Func<float> settlingSpeed=null,Solid[] extraGeometry=null){
            this.settlingSpeed=settlingSpeed;bedPath=path;
            var bedDigest=new Lazy<byte[]>(()=>{
                using var file=File.OpenRead(path);
                using var hash=System.Security.Cryptography.SHA256.Create();
                return hash.ComputeHash(file);
            });
            InputDigest=bedDigest;
            using var input=new BinaryReader(File.OpenRead(path));
            int version=input.ReadInt32();
            if(version!=0x4a585303&&version!=0x4a585304)throw new InvalidDataException("Missing stratified snow receiver");
            count=input.ReadInt32();int indices=input.ReadInt32(),num=input.ReadInt32();
            var header=Read(input,8);pitch=header[6];x0=header[0];z0=header[1];
            nx=1+Mathf.CeilToInt((header[2]-x0)/pitch);nz=1+Mathf.CeilToInt((header[3]-z0)/pitch);
            
            if(count<1||count>65535*256||indices<3||num<0||input.BaseStream.Length!=48L+num*(20L+4*(8192+32))+count*44L+indices*4L)
                throw new InvalidDataException("Receiver counts or length");
            if(num>0&&(long)nx*nz<4000000)paving=new int[nx*nz];
            var exterior=LiveHall?new CourtSurvey14(nx,nz,x0,z0,pitch):null;
            if(File.Exists(path+".fabric"))joints=new SheetBonds(path+".joints09",bedDigest.Value,count);
            var risers=SupportedRisers.Open(bedDigest,count);
            flight=new FlightSupports(nx,nz,x0,z0,pitch,header[4],header[5],count);
            Bodies=new Solid[num];
            for(int i=0;i<num;i++){
                var b=Read(input,5);float r=b[4];
                Bodies[i]=new Solid((double)b[0]-r,(double)b[1]-r,2.0*r,2.0*r,b[2],b[3],0,true);
            }
            sky=Read(input,num*8192);input.BaseStream.Seek(4L*num*32,SeekOrigin.Current); // old footing normalisers
            if(num>0)footfall=new ColumnFootfall(num,pitch);
            var allBodies=new Solid[(extraGeometry?.Length??0)+num];
            if(extraGeometry!=null)Array.Copy(extraGeometry,allBodies,extraGeometry.Length);
            Array.Copy(Bodies,0,allBodies,allBodies.Length-num,num);
            var staticWind=new ColumnWind(allBodies);
            var map=new ColumnWind.ReceiverMap(staticWind);
            wake=new ColumnWind.GpuVector[staticWind.PostCount*4];
            // The physical survey is still read and patched in its original format.
            // Only the two streamed modes have no legacy surface readers.
            bool compactLinks=(LiveHall||ClimateOnly) && count==7746300 &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-wideBed14")<0;
            // X and Z repeat down every storey. Keep their exact float
            // bits in the bed itself, including nonuniform survey positions.
            bool axisTable=compactLinks && nx<=2048 && nz<=2048 &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-plainAxes14")<0;
            bool narrow=axisTable && Array.IndexOf(Environment.GetCommandLineArgs(),"-wideColumns14")<0;
            // The measured gallery is ordered by row, column and storey.
            // Keep a fallback for other link orders and the previous stride.
            bool ranked14=narrow && count==7746300 &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-plainLinks14")<0;
            // Page-local indices preserve the exact words for height, clearance,
            // sky and material. Layout 4 remains available for other content.
            bool local14=ranked14 && Array.IndexOf(Environment.GetCommandLineArgs(),"-rankedBed14")<0;
            int record=local14?4:ranked14?6:narrow?7:axisTable?8:compactLinks?9:11;
            int prefix=axisTable?AxisWords14:0;
            int firstSite14=ranked14?prefix+3*((count+31)/32):prefix;
            var axes=axisTable?new int[prefix]:null;
            var keys=axisTable?new System.Collections.Generic.Dictionary<int,int>(prefix):null;
            int Axis(int bits){
                if(keys.TryGetValue(bits,out int slot))return slot;
                slot=keys.Count;
                if(slot>=(ranked14?2048:prefix))throw new InvalidDataException("Survey coordinate index overflow. Use -plainLinks14 or -plainAxes14.");
                axes[slot]=bits;keys.Add(bits,slot);
                return slot;
            }
            int paletteAt14=checked(count*record+firstSite14);
            bed=new ComputeBuffer(checked(paletteAt14+(local14?PaletteWords14:0)),4,ComputeBufferType.Raw);
            // Index order only. Spatial pages improve the post-transform cache
            // when several independent storeys share a scanline. Keep the full
            // receiver order for simulation, probes and compact span flags.
            int bx=(nx+7)/8,bz=(nz+7)/8;
            long pages=(long)bx*bz*12;
            var page=!LiveHall&&!ClimateOnly&&pages>0&&pages<2000000?new int[count]:null;
            const int chunk=65536;
            // Each group stores its preceding active row count, occupancy and
            // archive sign. Inactive columns distinguish zero from minus one.
            var ranks14=ranked14?new int[3*(chunk/32)]:null;
            int windRank14=0;
            var palette14=local14?new int[chunk]:null;
            var paletteKey14=local14?new System.Collections.Generic.Dictionary<int,int>(chunk):null;
            long nodeStart=input.BaseStream.Position;
            var words=new int[chunk*11];
            // Only 0..3 are read as float; flags at 5..10 remain opaque.
            var floats=System.Runtime.InteropServices.MemoryMarshal.Cast<int,float>(words.AsSpan());
            var pageBytes=new byte[4*words.Length];
            for(int at=0;at<count;at+=chunk){
                int size=Math.Min(chunk,count-at)*11;
                SnowInput.Fill(input,pageBytes,size*4);Buffer.BlockCopy(pageBytes,0,words,0,size*4);
                // Legacy receivers contain one float for vertical visibility.
                if(version==0x4a585303)for(int j=5;j<size;j+=11)words[j]=126|(words[j]!=0?1:0);
                for(int j=0;j<size;j+=11){
                    if(exterior!=null && floats[j+1]<=1.023f)
                        exterior.Add(floats[j],floats[j+1],floats[j+2],floats[j+3],at+j/11);
                    if(paving!=null && Mathf.Abs(floats[j+1])<.00015f){
                        int ix=Mathf.RoundToInt((floats[j]-x0)/pitch);
                        int iz=Mathf.RoundToInt((floats[j+2]-z0)/pitch);
                        if((uint)ix<nx&&(uint)iz<nz){
                            paving[iz*nx+ix]=1+at+j/11;
                        }
                    }
                    double y=floats[j+1]+.5*pitch;
                    words[j+6]=map.Encode(at+j/11,words[j+6],floats[j],y,floats[j+2],y+floats[j+3]);
                }
                if(joints!=null)joints.Patch(words,at,size/11);
                else for(int j=5;j<size;j+=11)words[j]&=0xffffff;
                risers?.Close(words,at,size/11);
                if(page!=null)for(int j=0;j<size;j+=11){
                    int x=Mathf.Clamp(Mathf.RoundToInt((floats[j]-x0)/pitch)/8,0,bx-1);
                    int z=Mathf.Clamp(Mathf.RoundToInt((floats[j+2]-z0)/pitch)/8,0,bz-1);
                    int y=Mathf.Clamp((int)((floats[j+1]-header[4])*.5f),0,11);
                    page[at+j/11]=(z*bx+x)*12+y;
                }
                for(int j=0;j<size;j+=11)flight.Add(at+j/11,floats[j],floats[j+1],floats[j+2]);
                // All CPU readers, including the riser and joint patches, have
                // finished. Pack forwards in place without another page.
                // The four table offsets for each 65536-site page fit in the
                // unused second half of the 4096-word axes header. No table
                // persists on the CPU beyond the upload of this survey.
                if(local14){
                    int header14=2048+4*(at>>16);
                    if(header14+4>prefix)throw new InvalidDataException("Bed page count. Use -rankedBed14.");
                    for(int field14=0;field14<4;field14++){
                        int lane14=field14==0?1:field14+2;
                        paletteKey14.Clear();
                        for(int j=lane14;j<size;j+=11){
                            int value=words[j];
                            if(!paletteKey14.TryGetValue(value,out int code)){
                                code=paletteKey14.Count;
                                if((uint)code>=65536u)throw new InvalidDataException("Bed page index");
                                palette14[code]=value;
                                paletteKey14.Add(value,code);
                            }
                            words[j]=code;
                        }
                        int used14=paletteKey14.Count;
                        if(used14>bed.count-paletteAt14)throw new InvalidDataException("Bed table capacity. Use -rankedBed14.");
                        axes[header14+field14]=paletteAt14;
                        bed.SetData(palette14,0,paletteAt14,used14);
                        paletteAt14+=used14;
                    }
                }
                if(compactLinks){
                    for(int j=0,k=0;j<size;j+=11,k+=record){
                        int idx=at+j/11;
                        if(ranked14){
                            int cell=words[j+6],slot14=cell<0?~cell:cell;
                            int group14=3*((idx-at)>>5),mask14=1<<(idx&31);
                            if((idx&31)==0){
                                ranks14[group14]=windRank14;
                                ranks14[group14+1]=ranks14[group14+2]=0;
                            }
                            if(slot14!=0){
                                if(slot14!=++windRank14)throw new InvalidDataException("Non-sequential wind row. Use -plainLinks14.");
                                ranks14[group14+1]|=mask14;
                            }
                            if(cell<0)ranks14[group14+2]|=mask14;
                            int l14=DirectedLink14(words[j+7],idx,count,1,63);
                            int r14=DirectedLink14(words[j+8],idx,count,-1,63);
                            int z14=DirectedLink14(words[j+9],idx,count,1,32767);
                            int back14=DirectedLink14(words[j+10],idx,count,-1,32767);
                            // The two high X bits live beside the 15-bit Z magnitudes.
                            // Read links before writing the shorter record in place.
                            words[k]=Axis(words[j])|(Axis(words[j+2])<<11)|((l14&31)<<22)|(r14<<27);
                            if(local14){
                                words[k+1]=words[j+1]|(words[j+3]<<16);
                                words[k+2]=words[j+4]|(words[j+5]<<16);
                            }else{
                                words[k+1]=words[j+1];
                                for(int h=3;h<6;h++)words[k+h-1]=words[j+h];
                            }
                            words[k+record-1]=z14|(back14<<15)|((l14>>5)<<30)|((r14>>5)<<31);
                            continue;
                        }
                        if(narrow){
                            // Axis slots need 12 bits. The two unused high bytes
                            // store signed X neighbours. Read before in-place writes.
                            int cell=words[j+6];
                            if((cell<<8>>8)!=cell)throw new InvalidDataException("Column needs -wideColumns14");
                            int left=Link8(words[j+7],idx,count),right=Link8(words[j+8],idx,count);
                            words[k]=Axis(words[j])|(Axis(words[j+2])<<12)|(left<<24);
                            words[k+1]=words[j+1];
                            for(int h=3;h<6;h++)words[k+h-1]=words[j+h];
                            words[k+5]=(cell&0xffffff)|(right<<24);
                        }else if(axisTable){
                            words[k]=Axis(words[j])|(Axis(words[j+2])<<16);
                            words[k+1]=words[j+1];
                            for(int h=3;h<7;h++)words[k+h-1]=words[j+h];
                        }else for(int h=0;h<7;h++)words[k+h]=words[j+h];
                        for(int d=narrow?2:0;d<4;d+=2){
                            int a=Link16(words[j+7+d],idx,count),b=Link16(words[j+8+d],idx,count);
                            words[k+record-2+(d>>1)]=(a&65535)|(b<<16);
                        }
                    }
                }
                if(ranked14){
                    if(windRank14!=map.Rows.Count)throw new InvalidDataException("Wind rank count");
                    bed.SetData(ranks14,0,prefix+3*(at>>5),3*((size/11+31)/32));
                }
                bed.SetData(words,0,firstSite14+at*record,(size/11)*record);
            }
            if(axisTable)bed.SetData(axes,0,0,prefix);
            windCount=map.Rows.Count;
            windRows=new ComputeBuffer(Math.Max(1,windCount),8);
            windBins=new ComputeBuffer(Math.Max(1,map.Words.Count),4);
            windShape=new ComputeBuffer(Math.Max(1,2*staticWind.PostCount),16);
            windWake=new ComputeBuffer(Math.Max(1,wake.Length),16,ComputeBufferType.Default,ComputeBufferMode.Dynamic);
            flow=new ComputeBuffer(Math.Max(1,windCount),8);
            if(windCount>0){
                windRows.SetData(map.Rows);windBins.SetData(map.Words);
                windShape.SetData(staticWind.PackGeometry());
            }
            flight.Finish(input,nodeStart);
            using var cover = OpenSupportCover(path,count,bedDigest,out int extraIndices);
            var bounds=new Bounds();bounds.SetMinMax(new Vector3(x0,header[4]-.1f,z0),new Vector3(header[2],header[5]+1.3f,header[3]));
            byte[] roofs;bool[] seated=null;
            int primaryIndices=indices;
            indices=checked(indices+extraIndices);
            if(!ClimateOnly&&!LiveHall){
            mesh=new Mesh{name="Stratified snow",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(count,new VertexAttributeDescriptor(VertexAttribute.Position),
                    new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            mesh.indexBufferTarget|=GraphicsBuffer.Target.Raw;all=new ComputeBuffer(indices,4,ComputeBufferType.Raw);
            mesh.SetIndexBufferParams(indices,IndexFormat.UInt32);
            const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
            int capacity=words.Length/3*3;
            if(indices%3!=0)throw new InvalidDataException("Incomplete snow triangle");
            var heads=page==null?null:new int[(int)pages];
            var sorted=page==null?null:new int[capacity];
            photo=PhotoCatchment.TryLoad(path,count,bedDigest,pitch);

            seats=SeatedSurface.Open(path+".seats",bedDigest,count,bed,bounds);

            vista=VistaSurface.Open(path+".fabric",bedDigest,count,bed,bounds);
            roofs=vista?.Coverage;
            seated=seats?.Replaced;
            for(int at=0;at<indices;){
                bool supplemental=at>=primaryIndices;
                int end=supplemental?indices:primaryIndices;
                int size=Math.Min(capacity,end-at);
                var reader=supplemental?cover:input;
                SnowInput.Fill(reader,pageBytes,size*4);
                Buffer.BlockCopy(pageBytes,0,words,0,size*4);
                // Keep a source pair together even when an I/O page ends between its two halves.
                if(!supplemental && at+size<end && size>=6){
                    long mark=reader.BaseStream.Position;
                    int right=reader.ReadInt32(),upper=reader.ReadInt32();
                    bool split=right==words[size-1] && upper==words[size-2];
                    reader.BaseStream.Position=split?mark-12:mark;
                    if(split)size-=3;
                }
                int writeAt=at;
                at+=size;
                if(supplemental){
                    for(int j=0;j<size;j+=3){
                        int a=words[j]&0xffffff;
                        if(words[j]>=0||(uint)a>=(uint)count||(uint)words[j+1]>=(uint)count||(uint)words[j+2]>=(uint)count)
                            throw new InvalidDataException("Invalid support-cover indices");
                        words[j]|=1<<24;
                    }
                }
                if(seated!=null){
                    for(int j=0;j<size;j+=3)
                        if(seated[words[j]&0xffffff]||seated[words[j+1]]||seated[words[j+2]])words[j]|=1<<29;
                }
                if(photo!=null){
                    var tags=photo.OwnerTags;
                    for(int j=0;j<size;j+=3){
                        int idA=words[j]&0xffffff,idB=words[j+1],idC=words[j+2];
                        int a=tags[idA],b=tags[idB],c=tags[idC];
                        if(supplemental && photo.FreeSurfaceOwners[idA] && photo.FreeSurfaceOwners[idB] && photo.FreeSurfaceOwners[idC])
                            words[j]|=1<<26;
                        if(a==0||b==0||c==0)continue;
                        int common=a&b&c,any=a|b|c;
                        if(common==any)words[j+1]|=common<<24;
                        else if(((a&(a-1))|(b&(b-1))|(c&(c-1)))==0){
                            words[j+1]|=any<<24;words[j+2]|=1<<30;
                        }else words[j+2]|=int.MinValue;
                    }
                }
                if(!supplemental)StockContourPairs.Mark(words,size);
                if(roofs!=null)for(int j=0;j<size;j+=3){
                    int a=roofs[words[j]&0xffffff],b=roofs[words[j+1]&0xffffff],c=roofs[words[j+2]&0xffffff];
                    // Leave a one-cell safety band along the flat apron boundary.
                    if(a!=0 && a!=5 && a==b && b==c)words[j]|=a==133?1<<30:1<<29;
                    else if(a>=7&&a<128&&b>=7&&b<128&&c>=7&&c<128)words[j]|=1<<29;
                }
                if(page==null){all.SetData(words,0,writeAt,size);continue;}
                Array.Clear(heads,0,heads.Length);
                for(int j=0;j<size;j+=3)heads[page[StockContourPairs.PageVertex(words,j)]]+=3;
                int run=0;
                for(int k=0;k<heads.Length;k++){
                    int len=heads[k];heads[k]=run;run+=len;
                }
                for(int j=0;j<size;j+=3){
                    int b=page[StockContourPairs.PageVertex(words,j)],k=heads[b];heads[b]+=3;
                    sorted[k]=words[j];sorted[k+1]=words[j+1];sorted[k+2]=words[j+2];
                }
#if UNITY_EDITOR
                if(run!=size)throw new InvalidDataException("Incomplete index page");
                for(int j=size-3;j>=0;j-=3){
                    int k=heads[page[StockContourPairs.PageVertex(words,j)]]-=3;
                    if(sorted[k]!=words[j]||sorted[k+1]!=words[j+1]||sorted[k+2]!=words[j+2])
                        throw new InvalidDataException("Changed snow triangle");
                }
#endif
                all.SetData(sorted,0,writeAt,size);
            }
            mesh.subMeshCount=1;mesh.SetSubMesh(0,new SubMeshDescriptor(0,indices){bounds=bounds,vertexCount=count},flags);
            mesh.bounds=bounds;mesh.UploadMeshData(true);vertices=mesh.GetVertexBuffer(0);
            returns=EaveSurface.Open(path+".returns",bedDigest,count,bed,bounds,vertices);
            }else{
                // Preserve the measured approach, landing and per-receiver roof roles.
                vista=VistaSurface.Open(path+".fabric",bedDigest,count,bed,bounds);
                roofs=vista?.Coverage;
            }
            shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/MeshClimate"));
            shader.SetInt("ShortBed14",SurveyLayout14(bed,count));
            Debug.Log($"SNOW_BED14 count={count} stride={record*4} avoided={44L*count-4L*bed.count} axisWords={prefix} distinct={keys?.Count??0} rankWords={firstSite14-prefix}");
            if(local14)Debug.Log($"SNOW_BED_TABLE words={paletteAt14-firstSite14-record*count} capacity={PaletteWords14}");
            resolveWind=shader.FindKernel("ResolveColumnWind");
            shader.SetBuffer(resolveWind,"Bed",bed);shader.SetBuffer(resolveWind,"WindRows",windRows);
            shader.SetBuffer(resolveWind,"WindBins",windBins);shader.SetBuffer(resolveWind,"WindShape",windShape);
            shader.SetBuffer(resolveWind,"WindWake",windWake);shader.SetBuffer(resolveWind,"ResolvedAir",flow);
            shader.SetInt("WindRowsCount",windCount);
            landColumn=shader.FindKernel("LandColumn");
            clear=shader.FindKernel("Zero");advance=shader.FindKernel("Advance");advanceAudit=shader.FindKernel("AdvanceAudit");form=shader.FindKernel("Form");
            current=new ComputeBuffer(count,8);next=new ComputeBuffer(count,8);
            shader.SetInt("Count",count);shader.SetFloat("Step",pitch);
            int[] writable=LoadFootprintSky(path,bedDigest);
            features=LoadBreezeSky(path,writable,bedDigest);
            shader.SetInt("BreezePages14",features!=null?1:0);
            if(features==null){
                int init=shader.FindKernel("BakeFeatures");
                features=new ComputeBuffer(count,4);
                shader.SetBuffer(init,"Baked",features);Run(init);
            }
            if(footprintRows!=null)shader.SetBuffer(footprintKernel,"Baked",features);
            Debug.Log($"SNOW_SKY_LANE sites={count} bytes={features.count*4L} avoided={count*8L-features.count*4L}");
            stormSky=StormSkyProfiles.Load(path,count,bedDigest);
            if(File.Exists(path+".cone")){
                using var rayMap=new BinaryReader(File.OpenRead(path+".cone"));
                if(rayMap.ReadUInt32()!=0x3143584au||rayMap.ReadInt32()!=count||rayMap.BaseStream.Length!=72L+count*4L)
                    throw new InvalidDataException("Invalid wind cone");
                foreach(var b in bedDigest.Value)if(rayMap.ReadByte()!=b)throw new InvalidDataException("Rebake wind cone");
                rayMap.ReadBytes(32);
                bool packed=LiveHall||ClimateOnly;
                if(packed){
                    windCone=SnowInput.Load(rayMap,count,null,true,roofs);
                    Debug.Log($"SNOW_CONE_PACK sites={count} bytes={windCone.count*4L} avoided={4L*(count+(count+3)/4-windCone.count)}");
                }else{
                    windCone=SnowInput.Load(rayMap,count);
                    // One byte per site. Keep roof roles independent of material and world altitude.
                    int wordsCount=(count+3)/4;
                    surfaceTags=new ComputeBuffer(wordsCount,4,ComputeBufferType.Raw);
                    var tags=new uint[Math.Min(16384,wordsCount)];
                    for(int at=0;at<wordsCount;at+=tags.Length){
                        int len=Math.Min(tags.Length,wordsCount-at);
                        tags[len-1]=0;
                        if(roofs!=null)Buffer.BlockCopy(roofs,4*at,tags,0,Math.Min(count-at*4,4*len));
                        surfaceTags.SetData(tags,0,at,len);
                    }
                }
                shader.SetFloat("ApproachHeight",vista?.ApproachHeight??-1e6f);
                shader.SetFloat("LandingHeight",vista?.LandingHeight??-1e6f);
                Debug.Log($"SNOW_APERTURE measured approach through {vista?.LandingHeight}");
                shader.SetInt("HasCone",packed?2:1);
            }else shader.SetInt("HasCone",0);
            joints?.Bind(shader,bed);
            ageClasses=new ComputeBuffer(count,4);
            if(LiveHall||ClimateOnly)shader.EnableKeyword("JX_DIRECT_AGE14");
            else slicedAge14=true;
            publishAge14=shader.FindKernel("PublishAge14");
            if(LiveHall){
                vista?.ReleaseClaims();
                mat=new Material(snow){enableInstancing=true};
                mat.SetFloat("_WorldStream",1);
                contactFilm=PowderContactMaterial.Create(mat,true);
                snowSolid=SnowSolid.Open(path+".volume14",count,bedDigest.Value,mat,contactFilm,null,null);
                if(snowSolid==null)throw new InvalidDataException("Missing snow bodies");
            }
            transport=BuildingTransport.Open(path+".cells",bedDigest,count,pitch,shader,bed,flow,advance,advanceAudit,risers,snowSolid?.SharedSurvey);
            seats?.BindStock(transport,pitch);
            foreach(int kernel in new[]{advance,advanceAudit}){
                shader.SetBuffer(kernel,"Features",features);shader.SetBuffer(kernel,"Bed",bed);
                shader.SetBuffer(kernel,"Air",flow);
                shader.SetBuffer(kernel,"StormSky",stormSky.Words);
                shader.SetBuffer(kernel,"Cone",windCone??bed);
                shader.SetBuffer(kernel,"SurfaceTags",surfaceTags??bed);
            }
            if(LiveHall){
                if(ClimateOnly||transport==null||!transport.Connected)throw new InvalidDataException("A live receiver graph is required");
                landing=LipLanding.TryLoad(path,count,bedDigest,pitch);
                snowSolid.BindPublishedStock(transport.BindReceiver);
                snowSolid.PersistentContacts=true;
                // The solid and powder clones own their film split. Loose clumps
                // have a finite optical chord and use one ordinary opaque mesh.
                mat.SetFloat("_ContactJoin",0f);
                transport.InitDraw();
                court=exterior.Build(shader,snowSolid.FlightBounds14);
                Triangles=snowSolid.TriangleCount+court.Faces;
                Debug.Log($"SNOW_SYNC_READY nodes={count} snow={snowSolid.TriangleCount} court={court.Faces} driver={UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver()>>20}");
                return;
            }
            if(ClimateOnly){
                landing=LipLanding.TryLoad(path,count,bedDigest,pitch);
                vista?.ReleaseClaims();
                Debug.Log($"SNOW_CLIMATE_ONLY {count} stock nodes, {num} columns");
                return;
            }
            shader.SetBuffer(form,"Bed",bed);shader.SetBuffer(form,"Vertex",vertices);
            shader.SetInt("ForceForm",1);
            var go=new GameObject("Mesh snow");go.transform.SetParent(root,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            Renderer=go.AddComponent<MeshRenderer>();Renderer.sharedMaterial=snow;
            Renderer.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
            Triangles=indices/3;
            Renderer.enabled=false;mat=new Material(snow){enableInstancing=true};
            mat.SetFloat("_WorldStream",1);
            contactFilm=PowderContactMaterial.Create(mat,true);
            // The compliant layer is behind the free surface. HDRP may
            // otherwise reorder these large transparent sheets at a cut.
            if(contactFilm && vista!=null){
                vistaFilm=new Material(contactFilm){name="斜视薄雪"};
                vistaFilm.SetFloat("_VistaHorizon",PowderContactMaterial.VistaHorizon);
            }
            if(contactFilm)undercoat=new Material(contactFilm){name="承托薄雪",renderQueue=contactFilm.renderQueue-2};
            // Near-source detail may be within the substrate's shadow bias.
            // Keep its established thick-snow shadow policy on those draws.
            surfaceSolid=new Material(mat){enableInstancing=true};
            surfaceSolid.SetFloat("_PowderShadow",0f);
            if(transport!=null)snowSolid=SnowSolid.Open(path+".volume14",count,bedDigest.Value,mat,contactFilm,transport.BindReceiver,null,
                mat,contactFilm,vistaFilm,undercoat,surfaceSolid);
            if(snowSolid!=null)snowSolid.PersistentContacts=transport.Connected;
            // Do not allocate and form both retired roof meshes in the player.
            // Retain them for all editor inspections except the film sweep.
            bool legacyRoof=snowSolid==null;
#if UNITY_EDITOR
            legacyRoof|=Array.IndexOf(Environment.GetCommandLineArgs(),"-filmSweep14")<0;
#endif
            if(legacyRoof){
                eaves=EaveSurface.Open(path+".rim",bedDigest,count,bed,bounds);
                backing=EaveSurface.Open(path+".under",bedDigest,count,bed,bounds);
                eaves?.BindEnvelope(path+".rim.graph14",bedDigest,vista);
                eaves?.BindStock(transport,pitch);backing?.BindStock(transport,pitch);
            }else Debug.Log("SNOW_UNIFIED_ROOF_ONLY 14");
            indicesLive=mesh.GetIndexBuffer();
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,2,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            shader.SetFloat("FilmDepth",PowderContactMaterial.JoinDepth+.00001f);
            compact=shader.FindKernel("CullDry");
            resetDraw=shader.FindKernel("ResetDraw");shader.SetBuffer(resetDraw,"Args",args);
            scope=shader.FindKernel("SelectView");
            int viewWords=(count+15)/16;
            included=new ComputeBuffer(viewWords,4);
            Debug.Log($"SNOW_VIEW14 words={viewWords} avoided={4L*(count-viewWords)}");
            shader.SetInt("Limited",0);
            shader.SetBuffer(scope,"Bed",bed);shader.SetBuffer(scope,"Selected",included);
            shader.SetBuffer(form,"Included",included);shader.SetBuffer(compact,"Included",included);
            shader.SetInt("FaceCount",Triangles);
            shader.SetBuffer(compact,"Bed",bed);shader.SetBuffer(compact,"AllFaces",all);

            shader.SetBuffer(compact,"DrawFaces",indicesLive);
            shader.SetBuffer(compact,"PhotoOwners",photo?.OverlapTags??bed);
            shader.SetBuffer(compact,"Args",args);
            if(roofs!=null && seated!=null)for(int j=0;j<count;j++)
                if(roofs[j]!=0 && roofs[j]!=5 && roofs[j]<128)seated[j]=true;
#if UNITY_EDITOR_WIN
            // The optional detail draw duplicates source faces for tiny carvings.
            // No weather kernel or stock lookup reads its output.
            if(Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(),"-isolateDetails14")>=0)
                Debug.Log("SNOW_ISOLATE_DETAIL_DRAW 14");
            else
#endif
            details=DetailCatchment.TryLoad(path,count,primaryIndices,bounds,photo?.OwnerTags,bedDigest,seated);
            seats?.ReleaseClaims();vista?.ReleaseClaims();
            landing=LipLanding.TryLoad(path,count,bedDigest,pitch);
            photo?.ReleaseOwnerTags();
            Debug.Log($"MeshCatchment · {FineTriangles} fine fragments · {count} nodes · {Triangles} triangles · {num} cylinders · {pitch} m");
        }
        public bool Crossed(Vector3 before,Vector3 after)=>flight.Crossed(before,after);
        static Vector4 Weights(double x,double z){
            float l=(float)Math.Sqrt(x*x+z*z);if(l<1e-6)return Vector4.zero;
            float u=Mathf.Clamp((float)x/l/.844f,-1,1)*.5f+.5f,v=Mathf.Clamp((float)z/l/.536f,-1,1)*.5f+.5f;
            return new Vector4(u*v,(1-u)*(1-v),(1-u)*v,u*(1-v));
        }
        public double Sky(int column,int u,int v,int width,int height,double wx,double wz){
            int k=column*8192+4*((int)((v+.5)*32/height)*64+(int)((u+.5)*64/width));
            return Vector4.Dot(Weights(wx,wz),new Vector4(sky[k],sky[k+1],sky[k+2],sky[k+3]));
        }
        public void Shed(int column,int u,int width,double volume){
            footfall.ShedAtBase(column,u,width,volume);
        }
        public void ShedCell(int column,int cell,double volume,double crossSpeed)=>footfall.Shed(column,cell,volume,crossSpeed);
        public bool Exposed(SnowSheet f){
            if(f.Catchment==null)return true;
            for(int i=f.Column*8192;i<(f.Column+1)*8192;i++)if(sky[i]>0)return true;
            return false;
        }
        public void Bind(SnowDomain domain){
            using var source=footfall!=null&&!footfall.Ready?new BinaryReader(File.OpenRead(bedPath)):null;
            var exact=source==null?null:flight.ExactHeights(source);
            foreach(var f in domain.Sheets)if(f.Mantle){
                int index=Array.IndexOf(Bodies,f.Bed);if(index<0)continue;
                f.Column=index;f.Catchment=this;
                if(exact!=null)footfall.Register(index,f,flight,exact);
            }
            footfall?.Seal();
        }
        ComputeBuffer LoadBreezeSky(string bedPath,int[] owners,Lazy<byte[]> bedDigest){
            string file=bedPath+".breeze";
            if(!File.Exists(file))return null;
            try{
                using var input=new BinaryReader(File.OpenRead(file));
                uint signature=input.ReadUInt32(),version=input.ReadUInt32();
                if(signature!=0x5342584a||(version!=1&&version!=2)||input.ReadUInt32()!=count||
                   Mathf.Abs(input.ReadSingle()-.9f/3.5f)>1e-6f||input.BaseStream.Length!=48L+4L*count)
                    throw new InvalidDataException("Invalid weak-wind visibility header");
                var digest=input.ReadBytes(32);
                var actual=bedDigest.Value;
                for(int i=0;i<actual.Length;i++)if(actual[i]!=digest[i])throw new InvalidDataException("Rebake weak-wind visibility for this receiver");
                var table=SkyPages14.Upload(input,count,false,(words,first,length)=>{
                    for(int j=0;j<length;j++){
                        uint word=words[j];
                        if(word>0xffffffu)throw new InvalidDataException("Invalid visibility word");
                        words[j]=version==2?0xbe000000u|word:unchecked((uint)BitConverter.SingleToInt32Bits((float)word));
                    }
                },null,owners);
                HasBreezeSky=true;
                return table;
            }catch(InvalidDataException ex){
                Debug.LogWarning("Weak-wind visibility unavailable: "+ex.Message);
                return null;
            }catch(IOException ex){
                Debug.LogWarning("Weak-wind visibility unavailable: "+ex.Message);
                return null;
            }
        }
        int[] LoadFootprintSky(string path,Lazy<byte[]> bedDigest){
            string sidecar=path+".aperture";
            if(!File.Exists(sidecar))return null;
            try{
                using var input=new BinaryReader(File.OpenRead(sidecar));
                if(input.ReadUInt32()!=0x4146584au||input.ReadUInt32()!=1u||input.ReadUInt32()!=count)
                    throw new InvalidDataException("Invalid precipitation aperture header");
                uint entries=input.ReadUInt32();
                if(entries>count||Mathf.Abs(input.ReadSingle()-.9f/3.5f)>1e-6f||
                   input.ReadUInt32()!=24||input.BaseStream.Length!=56L+16L*entries)
                    throw new InvalidDataException("Invalid precipitation aperture length");
                var hash=input.ReadBytes(32);var source=bedDigest.Value;
                for(int i=0;i<32;i++)if(hash[i]!=source[i])throw new InvalidDataException("Rebake precipitation apertures for this geometry");
                if(entries==0)return null;
                footprintKernel=shader.FindKernel("ApplyFootprintSky");
                footprintRows=new ComputeBuffer((int)entries,16);
                var rows=new FootprintRow[Math.Min(8192,(int)entries)];
                var owners=new int[entries];
                int previous=-1;
                for(int first=0;first<(int)entries;first+=rows.Length){
                    int n=Math.Min(rows.Length,(int)entries-first);
                    for(int i=0;i<n;i++){
                        rows[i]=new FootprintRow{site=input.ReadUInt32(),east=input.ReadUInt32(),north=input.ReadUInt32(),west=input.ReadUInt32()};
                        int id=(int)(rows[i].site&0xfffffffu);
                        if(id<=previous||id>=count)throw new InvalidDataException("Invalid precipitation aperture receiver");
                        owners[first+i]=id;previous=id;
                    }
                    footprintRows.SetData(rows,0,first,n);
                }
                shader.SetBuffer(footprintKernel,"FootprintRows",footprintRows);
                shader.SetInt("FootprintCount",(int)entries);
                return owners;
            }catch(Exception error){
                footprintRows?.Dispose();footprintRows=null;
                Debug.LogWarning("Snow footprint aperture skipped: "+error.Message);
                return null;
            }
        }
        struct FootprintRow{public uint site,east,north,west;}
        void UpdateFootprintSky(float sector){
            if(footprintRows==null||sector==previousFootprintSector)return;
            const int chunk=256*65535;
            for(int first=0;first<footprintRows.count;first+=chunk){
                shader.SetInt("FootprintStart",first);
                shader.Dispatch(footprintKernel,(Math.Min(chunk,footprintRows.count-first)+255)/256,1,1);
            }
            previousFootprintSector=sector;
        }
        const int AxisWords14=4096;
        // The patched gallery has 5,839,636 distinct words across 119 pages.
        const int PaletteWords14=6000000;
        internal static int SurveyLayout14(ComputeBuffer survey,int n){
            if(n==7746300 && survey.count==4*n+AxisWords14+3*((n+31)/32)+PaletteWords14)return 5;
            if(n==7746300 && survey.count==6*n+AxisWords14+3*((n+31)/32))return 4;
            if(survey.count==7*n+AxisWords14)return 3;
            if(survey.count==8*n+AxisWords14)return 2;
            if(survey.count==9*n)return 1;
            if(survey.count==11*n)return 0;
            throw new InvalidDataException("Unexpected bed buffer layout");
        }
        static int DirectedLink14(int target,int owner,int count,int sign,int max){
            if(target==-1)return 0;
            int delta=(target-owner)*sign;
            if((uint)target>=count || delta<=0 || delta>max)
                throw new InvalidDataException("Unexpected neighbour order or range. Use -plainLinks14.");
            return delta;
        }
        static int Link8(int target,int owner,int count){
            if(target==-1)return sbyte.MinValue;
            int delta=target-owner;
            if((uint)target>=count || delta<=sbyte.MinValue || delta>sbyte.MaxValue)
                throw new InvalidDataException("Receiver graph needs -wideColumns14.");
            return delta;
        }
        static int Link16(int target,int owner,int count){
            if(target==-1)return short.MinValue;
            int delta=target-owner;
            if((uint)target>=count || delta<=short.MinValue || delta>short.MaxValue)
                throw new InvalidDataException("Receiver graph exceeds compact link range. Use -wideBed14.");
            return delta;
        }
        void Run(int kernel){shader.Dispatch(kernel,(count+255)/256,1,1);}
        public void EnableMassAudit(bool enabled){
            collectBudget=enabled;
            if(!enabled||budget!=null)return;
            int groups=(count+255)/256;
            budget=new ComputeBuffer(groups,16);nextBudget=new ComputeBuffer(groups,16);
            budget.SetData(new Vector4[groups]);
            bool tracing=Array.IndexOf(Environment.GetCommandLineArgs(),"-traceWeather")>=0;
            siteAudit=new ComputeBuffer(tracing?count:1,16);
            shader.SetInt("AuditSites",tracing?1:0);
            shader.SetBuffer(advanceAudit,"SiteAudit",siteAudit);
            ClearTrace();
        }
        void ClearTrace(){
            if(siteAudit==null||siteAudit.count==1)return;
            var zero=new Vector4[65536];
            for(int i=0;i<count;i+=zero.Length)siteAudit.SetData(zero,0,i,Math.Min(zero.Length,count-i));
        }
        public void Reset(){
            farForm=false;
            impactClock14=0;weatherAge=0;lastAmount=0;deferredOnce=false;publicationFrame=-1;transport.Clear();
            ClearTrace();
            landing?.Reset();
            photo?.Invalidate();
            if(budget!=null)budget.SetData(new Vector4[budget.count]);
            stagedGroups=0;footfall?.Reset();shader.SetBuffer(clear,"SnowAge",ageClasses);shader.SetBuffer(clear,"Out",current);Run(clear);if(mesh==null)return;args.SetData(resetArgs);details?.Select(current,included,limited,photo?.ActiveMask??0);Draw(1);
        }
        public void Prepare(ColumnWind field){
            if(windCount>0)field.PackWake(wake);
        }
        void BeginStep(ColumnWind field,float amount,float accumulated){
            footfall?.Stage();
            shader.SetVector("Compass",Weights(field.X,field.Z));
            float sector=Mathf.Repeat(Mathf.Atan2((float)field.Z,(float)field.X)*4f/Mathf.PI,8f);
            shader.SetFloat("BreezeSector",sector);
            UpdateFootprintSky(sector);
            var drift=new Vector4((float)field.X,(float)field.Z,0,0);
            preparedWind=drift;
            shader.SetVector("Wind",drift);
            if(windCount>0 && (drift.x!=0||drift.y!=0)){
                windWake.SetData(wake);
                shader.SetVector("Wind",drift);shader.SetBuffer(resolveWind,"Prev",current);
                shader.Dispatch(resolveWind,(windCount+255)/256,1,1);
            }
            // A sliced GPU tick must use the same physical wind as the published CPU tick.
            // A caller with an independent weather source may still supply the legacy callback.
            float fall=settlingSpeed?.Invoke()??(float)field.SettlingSpeed;
            preparedFlightWind=new Vector2(drift.x,drift.y)*fall;
            shader.SetFloat("Vertical",Mathf.Clamp01(1-drift.magnitude/1.08f));
            stormSky.Select(shader,new Vector2(drift.x,drift.y));
            // Age on the simulation clock. Accelerated review represents extended snowfall.
            shader.SetFloat("AgeSeconds",Math.Max(.1f,amount*24000f));
            shader.SetFloat("Flux",amount);shader.SetFloat("Accumulated",accumulated);
            transport.MaterialWind=preparedFlightWind;
            transport.Prepare(current);
            preparedAccumulated=accumulated;
            auditingTick=collectBudget;
            if(auditingTick){
                shader.SetBuffer(advanceAudit,"PreviousBudget",budget);
                shader.SetBuffer(advanceAudit,"GroupBudget",nextBudget);
            }
            shader.SetBuffer(StepKernel,"Prev",current);
            if(slicedAge14){
                shader.SetBuffer(StepKernel,"PublishedAge",ageClasses);
                shader.SetBuffer(StepKernel,"Pending14",next);
            }else{
                shader.SetBuffer(StepKernel,"SnowAge",ageClasses);
                shader.SetBuffer(StepKernel,"Out",next);
            }
        }
        // All slices read the same immutable state. Only swap after the last
        // group, including in catch-up frames, on resets or when FPS drops.
        public void AdvanceSlice(ColumnWind field,float amount,float accumulated,bool finish){
            // No renderer can observe next until the final slice. Its second
            // lane is recoverable from current.x, including the dry branch.
            if(!finish && !slicedAge14){
                if(stagedGroups!=0)throw new InvalidOperationException("Partial age history");
                slicedAge14=true;
                shader.DisableKeyword("JX_DIRECT_AGE14");
                Debug.Log($"SNOW_AGE_POOL sliced in next avoided={4L*count}");
            }
            if(stagedGroups==0)BeginStep(field,amount,accumulated);
            int total=(count+255)/256;
            int groups=Math.Min(total-stagedGroups,finish?total:(total+3)/4);
            if(groups>0){
                shader.SetVector("Wind",preparedWind);
                shader.SetInt("StartNode",stagedGroups*256);
                shader.Dispatch(StepKernel,groups,1,1);stagedGroups+=groups;
            }
            if(!finish){shader.SetVector("Wind",shownWind);return;}
            if(slicedAge14){
                shader.SetBuffer(publishAge14,"Pending14",next);
                shader.SetBuffer(publishAge14,"Prev",current);
                shader.SetBuffer(publishAge14,"SnowAge",ageClasses);
                Run(publishAge14);
            }
            stagedGroups=0;shownWind=preparedWind;shader.SetVector("Wind",shownWind);
            float crust=Mathf.Clamp01(shownWind.magnitude*.57f);
            snowSolid?.SetCrust(crust);
            if(mat)mat.SetFloat("_LocalCrust",crust);
            if(contactFilm)contactFilm.SetFloat("_LocalCrust",crust);
            if(vistaFilm)vistaFilm.SetFloat("_LocalCrust",crust);
            if(undercoat)undercoat.SetFloat("_LocalCrust",crust);
            if(surfaceSolid)surfaceSolid.SetFloat("_LocalCrust",crust);
            landing?.Advance(bed,current,next,preparedAccumulated,preparedFlightWind,auditingTick);
            footfall?.Land(shader,landColumn,bed,next,auditingTick);
            transport.Commit(next,auditingTick?siteAudit:null,joints,ageClasses);
            if(weatherAge==0 && !slicedAge14)Debug.Log($"SNOW_AGE_POOL direct avoided={4L*count}");
            (current,next)=(next,current);
            if(auditingTick)(budget,nextBudget)=(nextBudget,budget);
            weatherAge++;lastAmount=amount;publicationFrame=Time.frameCount;
        }
        Vector4 shownWind;
        internal void SettleImpacts(){
            if(court!=null) court.SettleImpacts(current,ageClasses,auditingTick?siteAudit:null,impactClock14++);
        }
        public void Tick(ColumnWind field,float amount,float accumulated){
            AdvanceSlice(field,amount,accumulated,true);
        }
        public void Draw(float blend,bool slowFall=false){
            if(LiveHall){
                // Publish atomically once per actual weather step. The
                // camera can move without remeshing or advancing physics.
                if(weatherAge>0||!farForm){
                    snowSolid.Form(current,1f,court);
                    // A publication can interrupt a sliced tick. Restore its
                    // read-only limits before any remaining slices execute.
                    if(stagedGroups!=0 && snowSolid.SharedSurvey!=null){
                        shader.SetVector("Wind",preparedWind);
                        transport.Prepare(current);
                        shader.SetVector("Wind",shownWind);
                    }
                    weatherAge=0;farForm=true;livePublications++;
                }
                return;
            }
            if(mesh==null)return;
            // Sub-millimetre natural accumulation can reuse the distant
            // drawing between stock publications. A camera cut, fast input,
            // reset, or deterministic capture always rebuilds immediately.
            if(wide&&farForm&&slowFall&&!collectBudget&&lastAmount<=.000005f&&
               weatherAge<4&&!viewChanged&&!CutFrame&&Panorama)return;
            // The last quarter of the climate solve, terrain transport and
            // canopy tick finish together. Keep the existing complete mesh for
            // this presentation only; never defer a cut or a frustum refresh.
            // Active precipitation only: paused/zero-flux settling stays exact.
            if(slowFall && farForm && !deferredOnce && weatherAge>0 && publicationFrame==Time.frameCount
                && lastAmount>0 && lastAmount<=.000005f && !collectBudget && !viewChanged && !CutFrame
                && wide==Panorama && Time.captureDeltaTime==0){
                deferredOnce=true;
#if UNITY_EDITOR
                StaggeredFrames++;
#endif
                return;
            }
            if(weatherAge!=0||viewChanged||wide!=Panorama)Cull();
            // A 0.75 mm preview tick subtends <0.1 px at 16 m in the
            // 1105p panorama. Reuse the published, fully formed vertex
            // buffers between ticks only outside all local detail radii.
            // At natural rates these sub-micron increments do not need
            // an extra 12M-face reconstruction between publications.
            bool reuse=wide || (slowFall&&!collectBudget);
            if(reuse&&farForm)return;
            farForm=reuse;
            if(reuse)blend=1;
            shader.SetFloat("Blend",blend);shader.SetBuffer(form,"Prev",current);Run(form);
            shader.SetInt("ForceForm",0);
            snowSolid?.Form(current,blend);
            seats?.Form(current,vertices,included,limited,blend,photo?.ActiveMask??0,wide||vista!=null);
            vista?.Form(current,included,limited,blend,wide);
            eaves?.Form(current,included,limited,blend,singleEye,photo?.OverlapTags??bed,photo?.ActiveMask??0,Guard);
            backing?.Form(current,included,limited,blend,singleEye,bed,0,Guard);
            returns?.Form(current,included,limited,blend,singleEye,bed,0,Guard);
            details?.Form(current,blend);photo?.Form(bed,current,included,limited,blend);
        }
#if UNITY_EDITOR
        public int WriteFormedPrisms(string path,Bounds selected){
            if(photo==null)throw new InvalidOperationException("此区域缺少可用的近景承托文件 .closeup。");
            return photo.WriteFormedPrisms(path,selected);
        }
        public void Audit(string path){
            transport.Audit(path);
            if(Path.GetFileName(path)=="catchment14")footfall?.Trace(path);
            if(siteAudit!=null&&siteAudit.count>1&&Path.GetFileName(path)=="bed"){
            SnowInput.WritePublished(path+".inflow",siteAudit);
                footfall?.Trace(path);
            }
            var commands=new GraphicsBuffer.IndirectDrawIndexedArgs[2];
            args?.GetData(commands);
            long first=commands[0].indexCountPerInstance,last=commands[1].indexCountPerInstance;
            if(first+last>3L*Triangles||(last>0&&commands[1].startIndex+last!=3L*Triangles)||first%3!=0||last%3!=0)
                throw new InvalidDataException("Snow index ranges overlap");
            File.WriteAllText(path+".draw.csv",$"thin,opaque,capacity\n{first/3},{last/3},{Triangles}\n");
        SnowInput.WritePublished(path+".stock2",current);
            if(collectBudget&&budget!=null){
                // Read the published step. The next sliced step may already be in flight.
                var groups=new Vector4[budget.count];budget.GetData(groups);
                double incoming=0,exported=0,stockChange=0,netExchange=0;
                foreach(var group in groups){
                    incoming+=group.x;exported+=group.y;
                    stockChange+=group.z;netExchange+=group.w;
                }
                if(footfall!=null){
                    footfall.Audit(out var supplied,out var received,out var missing,out var overflow);
                    incoming+=supplied;exported+=missing+overflow;stockChange+=received;
                    using var foot=new StreamWriter(path+".column-fall.csv");
                    foot.WriteLine("from_column_m3,accepted_m3,no_support_m3,no_capacity_m3,residual_m3");
                    foot.WriteLine(FormattableString.Invariant($"{supplied:R},{received:R},{missing:R},{overflow:R},{supplied-received-missing-overflow:R}"));
                }
                double landed=landing?.LandedVolume()??0;
                exported-=landed;stockChange+=landed;
                using(var flights=new StreamWriter(path+".landing.csv")){
                    flights.WriteLine("landed_during_audited_ticks_m3,current_in_flight_m3");
                    flights.WriteLine(FormattableString.Invariant($"{landed:R},{(landing?.InFlightVolume()??0):R}"));
                }
                using var ledger=new StreamWriter(path+".budget.csv");
                ledger.WriteLine("incident_m3,exported_m3,stock_change_m3,net_internal_exchange_m3,residual_m3");
                ledger.WriteLine(FormattableString.Invariant(
                    $"{incoming:R},{exported:R},{stockChange:R},{netExchange:R},{incoming-exported-stockChange:R}"));
            }
            // Optional contiguous receiver window for reproducing a defect.
            var probe=Path.Combine(Path.GetDirectoryName(path),"range.txt");
            if(File.Exists(probe)){
                var parts=File.ReadAllText(probe).Trim().Split(',');
                int start=int.Parse(parts[0]),length=int.Parse(parts[1]);
                if(start>=0&&length>0&&length<=count-start){
                    var read=AsyncGPUReadback.Request(vertices,length*32,start*32);read.WaitForCompletion();
                    if(!read.hasError)File.WriteAllBytes(path+".mesh",read.GetData<byte>().ToArray());
                    var states=new Vector2[length];current.GetData(states,0,start,length);
                    using var output=new BinaryWriter(File.Create(path+".stock"));
                    foreach(var state in states){output.Write(state.x);output.Write(state.y);}
                }
            }
            int size=(count+60)/61;
            using var result=new ComputeBuffer(size,16);
            int kernel=shader.FindKernel("Inspect");shader.SetBuffer(kernel,"Audit",result);
            shader.SetBuffer(kernel,"Bed",bed);shader.SetBuffer(kernel,"Prev",current);
            shader.Dispatch(kernel,(size+255)/256,1,1);
            var rows=new Vector4[size];result.GetData(rows);
            using var stream=new BinaryWriter(File.Create(path));
            float max=0;double sum=0;int wet=0;
            foreach(var row in rows){
                stream.Write(row.x);stream.Write(row.y);stream.Write(row.z);stream.Write(row.w);
                if(row.w>.0001f)wet++;max=Mathf.Max(max,row.w);sum+=row.w;
            }
            Debug.Log($"Layer samples {Path.GetFileName(path)} {wet}/{size} mean {sum/size*1000:F3} mm max {max*1000:F2} mm");
        }
#endif
        public void Dispose(){
            court?.Dispose();
            snowSolid?.Dispose();
            siteAudit?.Dispose();
            transport?.Dispose();
            ageClasses?.Dispose();joints?.Dispose();vista?.Dispose();returns?.Dispose();backing?.Dispose();eaves?.Dispose();seats?.Dispose();landing?.Dispose();photo?.Dispose();details?.Dispose();
            if(surfaceSolid)UnityEngine.Object.Destroy(surfaceSolid);
            if(vistaFilm)UnityEngine.Object.Destroy(vistaFilm);
            if(undercoat)UnityEngine.Object.Destroy(undercoat);
            if(contactFilm)UnityEngine.Object.Destroy(contactFilm);
            UnityEngine.Object.Destroy(mat);args?.Dispose();included?.Dispose();all?.Dispose();indicesLive?.Dispose();vertices?.Dispose();current?.Dispose();next?.Dispose();windRows?.Dispose();windBins?.Dispose();windShape?.Dispose();windWake?.Dispose();
            surfaceTags?.Dispose();windCone?.Dispose();stormSky?.Dispose();footprintRows?.Dispose();features?.Dispose();flow?.Dispose();footfall?.Dispose();bed?.Dispose();budget?.Dispose();nextBudget?.Dispose();
            if(Renderer)UnityEngine.Object.Destroy(Renderer.gameObject);
            UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(shader);
        }
    }
}
