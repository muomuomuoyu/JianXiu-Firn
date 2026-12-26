using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow {
    // All buffers belong to the same catchment and fixed tick. Never bind a view mask here.
    internal sealed class BuildingTransport : IDisposable {
        // A sparse row number is its rank in the ordered survey. Use
        // the same representation for transport and camera-only replay.
        static void SetRank(uint[] map,int count,int id,int rank,ref int last){
            if(id<=last || id>=count)throw new InvalidDataException("Subcell rank order");
            int word=(id>>5)*2;
            if(map[word+1]==0u)map[word]=(uint)rank;
            map[word+1]|=1u<<(id&31);
            last=id;
        }
        static ComputeBuffer UploadRanks(uint[] map){
            var output=new ComputeBuffer(map.Length,4);
            try{output.SetData(map);return output;}
            catch{output.Dispose();throw;}
        }
        internal static ComputeBuffer LeafRows(int count,int[] ids){
            if(ids==null||ids.Length==0)return new ComputeBuffer(2,4);
            var map=new uint[checked(2*((count+31)/32))];
            int last=-1;
            for(int j=0;j<ids.Length;j++)SetRank(map,count,ids[j],j,ref last);
            return UploadRanks(map);
        }
        // File layout has two consecutive arrays. Leave the rank prefix
        // live between pages, never a second full owner or elevation array.
        bool pairedOwners;
        void UploadLeaves(BinaryReader input){
            int page=Math.Min(groups,32768),last=-1;
            var ids=new int[page];
            var offsets=new Vector4[page];
            var map=new uint[checked(2*((n+31)/32))];
            // Page starts are 256-aligned. Keep full IDs at block starts
            // and lossless 16-bit offsets for the paired lanes that follow.
            long first=input.BaseStream.Position;
            int words=checked((groups+255)/256+(groups+1)/2);
            var pairs=new uint[129*128];
            owners=new ComputeBuffer(words,4);
            pairedOwners=true;
            for(int start=0;start<groups;start+=page){
                int size=Math.Min(page,groups-start);
                for(int j=0;j<size;j++){
                    int id=input.ReadInt32();
                    SetRank(map,n,id,start+j,ref last);
                    ids[j]=id;
                }
                if(!pairedOwners)continue;
                int at=0;
                for(int s=0;s<size;s+=256){
                    int end=Math.Min(s+256,size);
                    if(ids[end-1]-ids[s]>65535){pairedOwners=false;break;}
                    pairs[at++]=(uint)ids[s];
                    for(int j=s;j<end;j+=2){
                        uint a=(uint)(ids[j]-ids[s]);
                        uint b=j+1<end?(uint)(ids[j+1]-ids[s]):0;
                        pairs[at++]=a|(b<<16);
                    }
                }
                if(pairedOwners)owners.SetData(pairs,0,(start/256)*129,at);
            }
            if(!pairedOwners){
                // A sparse chart can exceed the range. Rewind the same
                // already validated file, retaining the rank lookup.
                owners.Dispose();owners=null;
                owners=new ComputeBuffer(groups,4);
                input.BaseStream.Position=first;
                for(int start=0;start<groups;start+=page){
                    int size=Math.Min(page,groups-start);
                    for(int j=0;j<size;j++)ids[j]=input.ReadInt32();
                    owners.SetData(ids,0,start,size);
                }
            }
            Debug.Log($"SNOW_OWNER_PAGE paired={pairedOwners} rows={groups} bytes={owners.count*4} saved={4L*(groups-owners.count)}");
            lookup=UploadRanks(map);
            floors=new ComputeBuffer(groups,16);
            for(int start=0;start<groups;start+=page){
                int size=Math.Min(page,groups-start);
                for(int j=0;j<size;j++){
                    Vector4 v=new Vector4(input.ReadSingle(),input.ReadSingle(),input.ReadSingle(),input.ReadSingle());
                    if(!(v.sqrMagnitude<=.018f))throw new InvalidDataException("Invalid child elevations");
                    offsets[j]=v;
                }
                floors.SetData(offsets,0,start,size);
            }
            Debug.Log($"SNOW_LEAF_PAGE rows={groups} page={page} payload={20*page} avoided={20L*(groups-page)}");
        }
        ComputeShader cs;
        internal ComputeBuffer BetweenWeatherSteps=>requests;
        ComputeBuffer requests,lookup,owners,floors,deviation,previousLeaves;
        bool borrowed;
        internal void BindReceiver(ComputeShader target,int kernel,float pitch){
            target.SetInt("RefinedGroups",groups);
            target.SetFloat("ReceiverPitch",pitch);
            target.SetBuffer(kernel,"ChildLookup",lookup);
            target.SetBuffer(kernel,"PreviousLeaves",previousLeaves);
            target.SetBuffer(kernel,"CurrentLeaves",deviation);
        }
        ComputeBuffer bankArgs,unused;
        int clearBanks,queueBanks,flowBanks,sequence;
        readonly int[] sweeps={0,1,2,3,3,2,1,0,1,0,3,2,2,3,0,1};
        readonly bool slip=Array.IndexOf(Environment.GetCommandLineArgs(),"-noSlip")<0;
        int n,kPrepare,kClear,kRefine,groups;
        public static BuildingTransport Open(string path,Lazy<byte[]> digest,int n,float pitch,
            ComputeShader cs,ComputeBuffer bed,ComputeBuffer air,int step,int audit,SupportedRisers risers=null,ComputeBuffer shared=null){
            var result=new BuildingTransport{requests=shared,borrowed=shared!=null};
            try{result.Load(path,digest,n,pitch,cs,bed,air,step,audit,risers);return result;}
            catch{result.Dispose();throw;}
        }
        void Load(string path,Lazy<byte[]> digest,int n,float pitch,ComputeShader shader,ComputeBuffer bed,
                  ComputeBuffer air,int step,int audit,SupportedRisers risers){
            cs=shader;this.n=n;
            if(File.Exists(path)&&Array.IndexOf(Environment.GetCommandLineArgs(),"-noChildren")<0){
                using var input=new BinaryReader(File.OpenRead(path));
                if(input.ReadUInt32()!=0x3243584a||input.ReadInt32()!=1||input.ReadInt32()!=n||Mathf.Abs(pitch-.02f)>.000001f)
                    throw new InvalidDataException("Subcell atlas incompatible");
                groups=input.ReadInt32();
                if(groups<=0||groups>n||input.BaseStream.Length!=48L+20L*groups)
                    throw new InvalidDataException("Subcell atlas length");
                byte[] key=input.ReadBytes(32);
                for(int i=0;i<32;i++)if(key[i]!=digest.Value[i])throw new InvalidDataException("Subcell atlas needs rebaking");
                UploadLeaves(input);
            }else{
                lookup=LeafRows(n,null);
                owners=new ComputeBuffer(1,4);
                floors=new ComputeBuffer(1,16);
            }
            kPrepare=cs.FindKernel("ResolveLimits");kRefine=cs.FindKernel("Refine");kClear=cs.FindKernel("ClearLeaves");
            if(!borrowed)requests=new ComputeBuffer(n,16);
            if(requests.stride!=16||requests.count<n)throw new InvalidDataException("Request grid capacity");
            clearBanks=cs.FindKernel("ClearBanks");queueBanks=cs.FindKernel("QueueBanks");
            flowBanks=cs.FindKernel("BankFlow");
            bankArgs=new ComputeBuffer(4,4);
            unused=new ComputeBuffer(1,16);
            foreach(int k in new[]{clearBanks,queueBanks,flowBanks})cs.SetBuffer(k,"BankArgs",bankArgs);
            cs.SetBuffer(queueBanks,"Bed",bed);cs.SetBuffer(queueBanks,"RequestOut",requests);
            cs.SetBuffer(flowBanks,"Bed",bed);
            cs.SetBuffer(flowBanks,"Requests",requests);
            if(groups>0)Debug.Log($"SNOW_LEAF_RANK rows={groups} bytes={lookup.count*4} avoided={(n-lookup.count)*4}");
            deviation=new ComputeBuffer(Math.Max(groups,1),16);
            previousLeaves=new ComputeBuffer(Math.Max(groups,1),16);
            cs.SetBuffer(kRefine,"HistoryOut",previousLeaves);
            cs.SetBuffer(kClear,"HistoryOut",previousLeaves);
            cs.SetInt("GroupCount",groups);
            cs.SetInt("PairedOwners14",pairedOwners?1:0);
            foreach(int k in new[]{kPrepare,kRefine}){
                cs.SetBuffer(k,"Bed",bed);cs.SetBuffer(k,"Air",air);
                cs.SetBuffer(k,"FloorOffsets",floors);
            }
            cs.SetBuffer(kPrepare,"RequestOut",requests);
            cs.SetBuffer(kPrepare,"LeafIndex",lookup);cs.SetBuffer(kPrepare,"Deviation",deviation);
            foreach(int k in new[]{step,audit}){
                cs.SetBuffer(k,"Requests",requests);
            }
            cs.SetBuffer(kRefine,"GroupOwner",owners);cs.SetBuffer(kRefine,"DetailOut",deviation);
            cs.SetBuffer(kClear,"DetailOut",deviation);
            LoadContacts(bed,digest,pitch,risers);
            risers?.Verify();
            Clear();
            Debug.Log($"JX_TRANSPORT {n} parent stocks {groups} refined {4*groups} child stocks");
        }
        // Ordered matchings exchange stock after flight arrivals and before child
        // reconstruction. No render, visibility or LOD state is an input.
        SnowMPM material;
        internal SnowMPM Material=>material;
        internal Vector2 MaterialWind;
        public void InitDraw()=>material?.InitDraw();
        public void DrawChunks(Material pack)=>material?.Submit(pack);
        public double Airborne(string path=null)=>material?.Airborne(path)??0.0;
        ComputeBuffer contactEdges,contactLedger;
        int contactKernel,contactSize,contactTick;
        int[] starts;
        internal bool Connected=>contactEdges!=null;
        // Frozen topology, CPU checked at bake and on load. One disjoint
        // matching per dispatch. No frame or camera can schedule a transfer.
        ComputeBuffer wetEdges,wetLedger;
        int wetKernel;
        int[] wetStarts;
        void OpenWet(ComputeBuffer bed,byte[] digest){
            using var f=new BinaryReader(File.OpenRead(Path.Combine(Application.streamingAssetsPath,"WetFaces14.bytes")));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXWELD01")throw new InvalidDataException("Wet faces version");
            foreach(byte b in digest)if(f.ReadByte()!=b)throw new InvalidDataException("Wet faces bed");
            if(f.ReadInt32()!=n)throw new InvalidDataException("Wet faces site count");
            int m=f.ReadInt32(),edges=f.ReadInt32();
            if(m<1||m>8||edges<1||edges>2*n||f.BaseStream.Length!=52L+4L*m+8L*edges)
                throw new InvalidDataException("Wet faces length");
            wetStarts=new int[m+1];
            for(int j=0;j<m;j++){
                int length=f.ReadInt32();
                if(length<1||length>n/2)throw new InvalidDataException("Invalid wet matching");
                wetStarts[j+1]=checked(wetStarts[j]+length);
            }
            if(wetStarts[m]!=edges)throw new InvalidDataException("Wet matching count");
            var visited=new System.Collections.BitArray(n);
            var page=new int[8192];
            wetEdges=new ComputeBuffer(2*edges,4,ComputeBufferType.Raw);
            for(int j=0;j<m;j++){
                visited.SetAll(false);
                for(int at=wetStarts[j]*2;at<wetStarts[j+1]*2;at+=page.Length){
                    int len=Math.Min(page.Length,wetStarts[j+1]*2-at);
                    for(int i=0;i<len;i++){
                        int k=f.ReadInt32();
                        if((uint)k>=n||visited[k])throw new InvalidDataException("Overlapping wet contacts");
                        visited[k]=true;page[i]=k;
                    }
                    wetEdges.SetData(page,0,at,len);
                }
            }
            wetKernel=cs.FindKernel("CoupleWetFaces14");
            cs.SetBuffer(wetKernel,"Bed",bed);
            cs.SetBuffer(wetKernel,"WetPairs14",wetEdges);
            bool audit=Application.isBatchMode&&Array.IndexOf(Environment.GetCommandLineArgs(),"-wetAudit14")>=0;
            wetLedger=new ComputeBuffer(audit?edges:1,8);
            cs.SetBuffer(wetKernel,"WetLedger14",wetLedger);
            cs.SetInt("WetTrace14",audit?1:0);
            Debug.Log($"SNOW_WET_FACES pairs={edges} groups={m} bytes={edges*8+wetLedger.count*8}");
        }
        void CoupleWet(ComputeBuffer next,ComputeBuffer age,ComputeBuffer trace){
            if(wetEdges==null)return;
            cs.SetBuffer(wetKernel,"Out",next);
            cs.SetBuffer(wetKernel,"SnowAge",age);
            cs.SetBuffer(wetKernel,"SiteAudit",trace??unused);
            cs.SetInt("TraceSlips",trace!=null&&trace.count>1?1:0);
            int groups=wetStarts.Length-1;
            for(int i=0;i<groups;i++){
                int j=(contactTick&1)!=0?groups-1-i:i;
                int count=wetStarts[j+1]-wetStarts[j];
                cs.SetInt("WetFirst14",wetStarts[j]);cs.SetInt("WetCount14",count);
                cs.Dispatch(wetKernel,(count+127)/128,1,1);
            }
        }
#if UNITY_EDITOR
        internal void SaveWetAudit(string file){
            if(wetLedger!=null && wetLedger.count>1)SnowInput.WritePublished(file,wetLedger);
        }
#endif
        ComputeBuffer timberPairs,timberBalance;
        int timberKernel;
        int[] timberStarts;
        void OpenTimber(ComputeBuffer bed,byte[] digest){
            string path=Path.Combine(Application.streamingAssetsPath,"TimberFlux14.bytes");
            if(!File.Exists(path)){
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-timberAudit14")>=0)
                    throw new FileNotFoundException("Missing timber survey for transport audit",path);
                return;
            }
            using var f=new BinaryReader(File.OpenRead(path));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXWOOD01")throw new InvalidDataException("Timber flux version");
            foreach(byte b in digest)if(f.ReadByte()!=b)throw new InvalidDataException("Stale timber survey");
            if(f.ReadInt32()!=n)throw new InvalidDataException("Timber site count");
            int m=f.ReadInt32(),edges=f.ReadInt32();
            if(m<1||m>8||edges<1||edges>n||f.BaseStream.Length!=52L+m*4L+edges*16L)
                throw new InvalidDataException("Timber face count");
            timberStarts=new int[m+1];
            for(int j=0;j<m;j++){
                int length=f.ReadInt32();
                if(length<1||length>n/2)throw new InvalidDataException("Invalid timber matching");
                timberStarts[j+1]=checked(timberStarts[j]+length);
            }
            if(timberStarts[m]!=edges)throw new InvalidDataException("Truncated timber matchings");
            var visited=new System.Collections.Generic.HashSet<int>();
            var words=new int[4*edges];
            for(int j=0;j<m;j++){
                visited.Clear();
                for(int i=timberStarts[j];i<timberStarts[j+1];i++){
                    for(int t=0;t<2;t++){
                        int k=f.ReadInt32();
                        if((uint)k>=n||!visited.Add(k))throw new InvalidDataException("Duplicate timber site");
                        words[4*i+t]=k;
                    }
                    float h=f.ReadSingle(),area=f.ReadSingle();
                    if(!(Math.Abs(h)<1e4f && area>0 && area<=1))throw new InvalidDataException("Invalid timber contact");
                    words[4*i+2]=BitConverter.SingleToInt32Bits(h);
                    words[4*i+3]=BitConverter.SingleToInt32Bits(area);
                }
            }
            timberKernel=cs.FindKernel("TimberFlux14");
            timberPairs=new ComputeBuffer(edges,16);
            timberPairs.SetData(words);
            timberBalance=new ComputeBuffer(edges,16);
            cs.SetBuffer(timberKernel,"Bed",bed);
            cs.SetBuffer(timberKernel,"TimberPairs14",timberPairs);
            cs.SetBuffer(timberKernel,"TimberBalance14",timberBalance);
            Debug.Log($"SNOW_TIMBER_FACES pairs={edges} groups={m} bytes={edges*32}");
        }
        void CoupleTimber(ComputeBuffer next,ComputeBuffer age,ComputeBuffer trace){
            if(timberPairs==null)return;
            cs.SetBuffer(timberKernel,"Out",next);
            cs.SetBuffer(timberKernel,"SnowAge",age);
            cs.SetBuffer(timberKernel,"SiteAudit",trace??unused);
            cs.SetInt("TraceSlips",trace!=null&&trace.count>1?1:0);
            cs.SetInt("TimberReset14",contactTick==0?1:0);
            for(int i=0;i<timberStarts.Length-1;i++){
                int j=(contactTick&1)==0?i:timberStarts.Length-2-i;
                int count=timberStarts[j+1]-timberStarts[j];
                cs.SetInt("TimberFirst14",timberStarts[j]);
                cs.SetInt("TimberCount14",count);
                cs.Dispatch(timberKernel,(count+127)/128,1,1);
            }
        }
#if UNITY_EDITOR
        internal void TimberTotals14(){
            if(timberBalance==null||contactTick<1)return;
            var rows=new Vector4[timberBalance.count];
            timberBalance.GetData(rows);
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-timberAudit14")>=0){
                string file=Path.Combine(Application.dataPath,"..","..","bench","timber-map.bin");
                using var map=new BinaryReader(File.OpenRead(file));
                if(map.BaseStream.Length!=8L*rows.Length)throw new InvalidDataException("Stale timber index");
                // The editor audit reads the exact family stored by the
                // triangle baker. No extra per-tick buffers in the player.
                byte[] classes=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(file),"timber-class.bin"));
                if(classes.Length!=rows.Length)throw new InvalidDataException("Stale timber class map");
                const int families=9;
                var byClass=new int[families];var active=new int[families];var eventsByClass=new int[families];
                var supplied=new double[families];var taken=new double[families];
                int index=0;
                var count=new int[4];var used=new int[4];var moves=new int[4];
                var paid=new double[4];var received=new double[4];
                foreach(var e in rows){
                    int level=map.ReadUInt16()-1;
                    map.ReadUInt16();map.ReadUInt16();map.ReadUInt16();
                    if((uint)level>=4u)throw new InvalidDataException("Timber level outside survey");
                    int family=classes[index++];
                    if(family>=families)throw new InvalidDataException("Unknown timber family");
                    byClass[family]++;if(e.w>0)active[family]++;
                    supplied[family]+=e.x;taken[family]+=e.y;eventsByClass[family]+=(int)e.w;
                    count[level]++;if(e.w>0)used[level]++;
                    moves[level]+=(int)e.w;paid[level]+=e.x;received[level]+=e.y;
                }
                for(int f=0;f<families;f++)Debug.Log(FormattableString.Invariant(
                    $"SNOW_TIMBER_FAMILY tick={contactTick} family={f} count={byClass[f]} active={active[f]} moves={eventsByClass[f]} debit={supplied[f]:R} credit={taken[f]:R}"));
                for(int l=0;l<4;l++)Debug.Log(FormattableString.Invariant(
                    $"SNOW_TIMBER_STOREY tick={contactTick} level={l+1} count={count[l]} active={used[l]} moves={moves[l]} debit={paid[l]:R} credit={received[l]:R}"));
            }
            double debit=0,credit=0,abs=0;
            int faces=0,events=0;
            foreach(var r in rows){
                if(r.w>0)faces++;
                debit+=r.x;credit+=r.y;abs+=r.z;events+=(int)r.w;
            }
            Debug.Log(FormattableString.Invariant($"SNOW_TIMBER_BALANCE tick={contactTick} faces={faces} events={events} debit={debit:R} credit={credit:R} abs={abs:R}"));
        }
#endif
        bool resetAudit=true;
        void LoadContacts(ComputeBuffer bed,Lazy<byte[]> digest,float pitch,SupportedRisers risers){
            string path=Path.Combine(Application.streamingAssetsPath,"Flow14.bytes");
            if(!File.Exists(path)||Array.IndexOf(Environment.GetCommandLineArgs(),"-noFlow14")>=0)return;
            using var f=new BinaryReader(File.OpenRead(path));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXFLOW01"||Mathf.Abs(pitch-.02f)>.000001f)
                throw new InvalidDataException("Invalid flow header");
            foreach(byte b in digest.Value)if(b!=f.ReadByte())throw new InvalidDataException("Stale contact graph");
            if(f.ReadInt32()!=n)throw new InvalidDataException("Changed site count");
            int sets=f.ReadInt32();
            contactSize=f.ReadInt32();
            if(sets<1||sets>63||contactSize<1||contactSize>8*n)throw new InvalidDataException("Invalid flow set");
            starts=new int[sets+1];
            for(int i=0;i<sets;i++){
                int length=f.ReadInt32();
                if(length<1||length>n/2)throw new InvalidDataException("Invalid matching");
                starts[i+1]=checked(starts[i]+length);
            }
            if(starts[sets]!=contactSize||f.BaseStream.Length-f.BaseStream.Position!=16L*contactSize)
                throw new InvalidDataException("Truncated flow data");
            contactEdges=SnowInput.Load(f,checked(contactSize*4),risers);
            contactKernel=cs.FindKernel("ExchangeLoadedPack");
            cs.SetBuffer(contactKernel,"Bed",bed);
            cs.SetBuffer(contactKernel,"FlowLinks",contactEdges);
            contactLedger=new ComputeBuffer(1,8);
            var argv=Environment.GetCommandLineArgs();
            if(!Application.isBatchMode || Array.IndexOf(argv,"-wetControl14")<0)OpenWet(bed,digest.Value);
            OpenTimber(bed,digest.Value);
            material=new SnowMPM(cs,contactKernel,bed,contactEdges,n,contactSize,
                (groups>0||Array.IndexOf(argv,"-mpmClosed")>=0)&&Array.IndexOf(argv,"-noMPM14")<0,requests,digest.Value);
            Debug.Log($"SNOW_CONTACTS {contactSize} pairs {sets} matchings");
        }
#if UNITY_EDITOR
        // Isolated, closed-system replay. Bind the same immutable tick
        // history as Prepare without dispatching the weather kernels.
        internal void StepClosed(ComputeBuffer frozen,ComputeBuffer next,ComputeBuffer age,ComputeBuffer trace=null){
            if(!Connected||groups!=0||frozen==next||frozen.count!=n||next.count!=n)
                throw new InvalidOperationException("Invalid isolated contact replay");
            cs.SetBuffer(contactKernel,"Prev",frozen);
            Connect(next,age,trace);
        }
#endif
        void Connect(ComputeBuffer next,ComputeBuffer age,ComputeBuffer trace){
            if(!Connected)return;
            CoupleTimber(next,age,trace);
            CoupleWet(next,age,trace);
            material.Step(next,age,MaterialWind,trace??unused);
            bool audit=trace!=null;
            if(audit&&contactLedger.count!=contactSize){
                contactLedger.Dispose();contactLedger=new ComputeBuffer(contactSize,8);resetAudit=true;
            }
            cs.SetBuffer(contactKernel,"Out",next);
            cs.SetBuffer(contactKernel,"SnowAge",age);
            cs.SetBuffer(contactKernel,"SiteAudit",trace??unused);
            cs.SetBuffer(contactKernel,"FlowLedger",contactLedger);
            cs.SetInt("TraceSlips",audit&&trace.count>1?1:0);
            cs.SetInt("FlowAudit",audit?1:0);
            cs.SetInt("FlowReset",resetAudit?1:0);
            bool reverse=(contactTick++&1)!=0;
            for(int i=0;i<starts.Length-1;i++){
                int j=reverse?starts.Length-2-i:i;
                int length=starts[j+1]-starts[j];
                cs.SetInt("FlowFirst",starts[j]);
                cs.SetInt("FlowCount",length);
                cs.Dispatch(contactKernel,(length+127)/128,1,1);
            }
            material.Publish();
            resetAudit=!audit;
        }
        public void Clear(){material?.Clear();sequence=0;contactTick=0;resetAudit=true;if(groups>0)cs.Dispatch(kClear,(groups+127)/128,1,1);}
        public void Prepare(ComputeBuffer current){
            // The six-column contact stencil must see stable flank values
            // while ordered matchings write the next inventory.
            if(Connected)cs.SetBuffer(contactKernel,"Prev",current);
            cs.SetBuffer(kPrepare,"Prev",current);cs.Dispatch(kPrepare,(n+255)/256,1,1);
        }
        public void Commit(ComputeBuffer next,ComputeBuffer trace,SheetBonds joints,ComputeBuffer age){
            if(slip&&groups>0){
                cs.SetBuffer(queueBanks,"Published",next);
                cs.Dispatch(clearBanks,1,1,1);
                cs.Dispatch(queueBanks,(n+255)/256,1,1);
                cs.SetBuffer(flowBanks,"Out",next);
                cs.SetBuffer(flowBanks,"SiteAudit",trace??unused);
                cs.SetInt("TraceSlips",trace!=null&&trace.count>1?1:0);
                for(int s=0;s<20;s++){
                    cs.SetInt("BankPass",sweeps[(s+sequence)&15]);
                    cs.Dispatch(flowBanks,160,1,1);
                }
                sequence=(sequence+4)&15;
            }
            joints?.Settle(next,trace??unused);
            Connect(next,age,trace);
            if(groups==0)return;
            cs.SetBuffer(kRefine,"Published",next);cs.Dispatch(kRefine,(groups+127)/128,1,1);
        }
#if UNITY_EDITOR
        public void Audit(string path){
            material?.Audit();
            if(Connected&&!resetAudit&&contactLedger.count==contactSize){
            SnowInput.WritePublished(path+".transfers",contactLedger);
                Debug.Log($"SNOW_CONTACT_TICKS {contactTick}");
            }
            if(groups==0)return;
        SnowInput.WritePublished(path+".children",deviation);
        }
#endif
        public void Dispose(){
            timberPairs?.Dispose();timberBalance?.Dispose();
            wetEdges?.Dispose();wetLedger?.Dispose();
            material?.Dispose();contactEdges?.Dispose();contactLedger?.Dispose();
            if(!borrowed)requests?.Dispose();
            previousLeaves?.Dispose();deviation?.Dispose();lookup?.Dispose();owners?.Dispose();floors?.Dispose();
            bankArgs?.Dispose();unused?.Dispose();
        }
    }

    // One closed lip and one receiver on the same surveyed edge. Only take
    // ownership if the original open side and the live matching both agree.
    internal sealed class SupportedRisers {
        struct Pair {
            internal int source,dest,link,side;
        }
        readonly Pair[] sites,edges;
        int siteCursor,edgeCursor;
        internal static SupportedRisers Open(Lazy<byte[]> digest,int n){
            var root=Application.streamingAssetsPath;
            string file=Path.Combine(root,"Risers14.bytes");
            if(!File.Exists(file)||!File.Exists(Path.Combine(root,"Flow14.bytes"))
              ||Array.IndexOf(Environment.GetCommandLineArgs(),"-noFlow14")>=0
              ||Array.IndexOf(Environment.GetCommandLineArgs(),"-freeRisers14")>=0)return null;
            return new SupportedRisers(file,digest.Value,n);
        }
        SupportedRisers(string file,byte[] digest,int n){
            using var f=new BinaryReader(File.OpenRead(file));
            if(System.Text.Encoding.ASCII.GetString(f.ReadBytes(8))!="JXRISE01")throw new InvalidDataException("Riser version");
            foreach(byte b in digest)if(b!=f.ReadByte())throw new InvalidDataException("Stale riser map");
            if(f.ReadInt32()!=n)throw new InvalidDataException("Receiver count");
            int m=f.ReadInt32();
            if(m<=0||m>n||f.BaseStream.Length!=48L+16L*m)throw new InvalidDataException("Riser count");
            sites=new Pair[m];
            for(int i=0;i<m;i++){
                var p=new Pair{source=f.ReadInt32(),dest=f.ReadInt32(),link=f.ReadInt32(),side=f.ReadInt32()};
                if((uint)p.source>=n||(uint)p.dest>=n||p.dest==p.source||p.link<0||p.link>=8L*n||(uint)p.side>=4
                    ||(i>0&&sites[i-1].source>=p.source))throw new InvalidDataException("Riser site");
                sites[i]=p;
            }
            edges=(Pair[])sites.Clone();
            Array.Sort(edges,(a,b)=>a.link.CompareTo(b.link));
            for(int i=1;i<m;i++)if(edges[i-1].link==edges[i].link)throw new InvalidDataException("Duplicate riser edge");
        }
        internal void Close(int[] data,int at,int len){
            while(siteCursor<sites.Length&&sites[siteCursor].source<at+len){
                var p=sites[siteCursor++];
                int k=(p.source-at)*11,flags=data[k+5],open=0;
                for(int s=0;s<4;s++)if(data[k+7+s]<0&&(flags&(256<<s))==0)open|=1<<s;
                if(open!=(1<<p.side))throw new InvalidDataException("Changed riser exit");
                // All exits now accounted for. The delayed lip pass uses the
                // high byte as the fraction already handled, in twelfths.
                data[k+5]=(flags&0xffffff)|(256<<p.side)|(12<<24);
            }
        }
        internal void Attach(uint[] page,int first,int words){
            while(edgeCursor<edges.Length&&edges[edgeCursor].link<(first+words)/4){
                var p=edges[edgeCursor++];
                int k=p.link*4-first;
                if(k<0||page[k+2]!=2||!((page[k]==p.source&&page[k+1]==p.dest)||(page[k+1]==p.source&&page[k]==p.dest)))
                    throw new InvalidDataException("Riser pairing mismatch");
                page[k+2]=4;
            }
        }
        internal void Verify(){
            if(siteCursor!=sites.Length||edgeCursor!=edges.Length)throw new InvalidDataException("Incomplete riser registration");
            Debug.Log($"SNOW_RISERS {edgeCursor} internal transfers");
        }
    }

    // The survey mesh and the weather ledger share site IDs. Pair groups
    // are disjoint matchings, so transfers have exactly one writer per site.
    internal sealed class SheetBonds:IDisposable {
        // The policy list is consumed once while uploading the survey.
        int[] patch;
        readonly int[] counts;
        int cursor,kernel;
        ComputeBuffer pairs;
        ComputeShader cs;
        internal SheetBonds(string file,byte[] digest,int nodes){
            using var r=new BinaryReader(File.OpenRead(file));
            if(r.ReadUInt32()!=0x394a584a||r.ReadInt32()!=nodes)throw new InvalidDataException("Joint layout");
            int edits=r.ReadInt32(),sets=r.ReadInt32();
            if(edits<1||edits>nodes||sets<1||sets>8)throw new InvalidDataException("Joint count");
            foreach(byte b in digest)if(r.ReadByte()!=b)throw new InvalidDataException("Rebake joints");
            r.ReadBytes(32); // source signature
            patch=new int[edits*2];
            int last=-1;
            for(int i=0;i<patch.Length;i+=2){
                int site=r.ReadInt32(),policy=r.ReadInt32();
                if(site<=last||site>=nodes||((policy&255)==0&&(policy>>12)==0)||((policy>>8)&15)>12||(uint)(policy>>12)>64)
                    throw new InvalidDataException("Invalid seam");
                patch[i]=last=site;patch[i+1]=policy;
            }
            counts=new int[sets];int total=0;
            for(int i=0;i<sets;i++){
                int length=r.ReadInt32();
                if(length<1||length>nodes/2)throw new InvalidDataException("Matching overflow");
                counts[i]=length;total=checked(total+length);
            }
            if(r.BaseStream.Length-r.BaseStream.Position!=12L*total)throw new InvalidDataException("Pair count");
            // The survey header caps the building at 24-bit site IDs.
            // Retain every policy bit and the original matching order.
            // Compact one page at a time in the same array before upload.
            if(nodes>(1<<24))throw new InvalidDataException("Joint site range");
            const int batch=32768;
            var bytes=new byte[batch*12];
            var page=new uint[batch*3];
            pairs=new ComputeBuffer(checked(2*total),4,ComputeBufferType.Raw);
            try{
                for(int at=0;at<total;at+=batch){
                    int len=Math.Min(total-at,batch);
                    SnowInput.Fill(r,bytes,12*len);
                    Buffer.BlockCopy(bytes,0,page,0,12*len);
                    for(int i=0;i<len;i++){
                        uint x=page[3*i],y=page[3*i+1],policy=page[3*i+2];
                        if(x>=(uint)nodes||y>=(uint)nodes||policy>65535)
                            throw new InvalidDataException("Invalid contact record");
                        page[2*i]=x|(policy<<24);
                        page[2*i+1]=y|((policy>>8)<<24);
                    }
                    pairs.SetData(page,0,2*at,2*len);
                }
            }catch{pairs.Dispose();pairs=null;throw;}
            Debug.Log($"SNOW_JOINT_PACK pairs={total} bytes={8L*total} avoided={4L*total}");
        }
        public void Patch(int[] words,int first,int count){
            // The on-disk upper byte is not used by the GPU solver. In its
            // runtime copy it records the closed fraction in twelfths.
            for(int j=5;j<count*11;j+=11)words[j]&=0xffffff;
            if(patch==null)return;
            while(cursor<patch.Length&&patch[cursor]<first+count){
                int a=(patch[cursor]-first)*11;
                int policy=patch[cursor+1];
                int wall=(policy>>4)&15;
                if(wall!=0){
                    for(int d=0;d<4;d++)if((wall&(1<<d))!=0)words[a+7+d]=-1;
                    words[a+5]&=~(wall<<12);
                }
                int fetch=policy>>12;
                if(fetch!=0)words[a+5]=(words[a+5]&~126)|((fetch-1)<<1);
                words[a+5]|=(((policy&15)|wall)<<8)|(((policy>>8)&15)<<24);
                cursor+=2;
            }
            if(cursor==patch.Length)patch=null;
        }
        public void Bind(ComputeShader sh,ComputeBuffer bed){
            cs=sh;kernel=cs.FindKernel("SettleJoints");
            cs.SetBuffer(kernel,"Bed",bed);cs.SetBuffer(kernel,"JointPairs",pairs);
        }
        public void Settle(ComputeBuffer stock,ComputeBuffer trace){
            cs.SetBuffer(kernel,"Out",stock);cs.SetBuffer(kernel,"SiteAudit",trace);
            cs.SetInt("TraceSlips",trace.count>1?1:0);
            int first=0;
            foreach(int length in counts){
                cs.SetInt("PairStart",first);cs.SetInt("PairCount",length);
                cs.Dispatch(kernel,(length+127)/128,1,1);
                first+=length;
            }
        }
        public void Dispose()=>pairs?.Dispose();
    }
}