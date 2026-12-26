using System;
using System.IO;
using UnityEngine;
using Object=UnityEngine.Object;

namespace JianXiu.Snow {
    // All surveyed contacts share one world-space grid. Graph colour is
    // relevant only when returning advected material to the weather stock.
    internal sealed class SnowMPM : IDisposable {
        const int Capacity=1<<21, Strata=4;
        readonly uint[] counters=new uint[8],zeros=new uint[8];
        ComputeShader m;
        ComputeBuffer points,live,grid,ids,totals,dispatch,pairs,transport;
        int resetCount,reset,seed,prepare,scatter,gravity,gather,clear,finish,groups;
        ComputeBuffer fragments,atlas;
        internal ComputeBuffer RoofClasses {get;private set;}
        int roof,clearLand,spanBins;
        int cross=-1;
        internal ComputeBuffer Survey {get;private set;}
        int surveyLayout;
        // The base and detached twins have stable physical addresses. Only
        // the additional APIC records move. Keep previous history intact
        // until Seed has consumed it, even when the new pool must grow.
        ComputeBuffer pages14,previousUpper14,upper14;
        ComputeShader climate14;
        int contact14,planner14,ownerCount14;
        readonly uint[] upperCount14=new uint[1];
        long maxPoolBytes14;
        double maxPlanMs14;
        void BindUpper14(int kernel){
            m.SetBuffer(kernel,"LayerRead14",pages14);
            m.SetBuffer(kernel,"Upper14",upper14);
        }
        void PlanUpper14(ComputeBuffer next,ComputeBuffer history){
            m.SetBuffer(planner14,"Published",next);m.SetBuffer(planner14,"History",history);
            m.Dispatch(planner14,groups,1,1);
            // One scalar at a physics tick, never a camera or substep
            // readback. The survey is completed before the first write.
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            totals.GetData(upperCount14,0,3,1);
            double wait=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            maxPlanMs14=Math.Max(maxPlanMs14,wait);
            int required=checked((int)upperCount14[0]);
            int bound=checked(3*ownerCount14);
            if(required>bound)throw new InvalidDataException("Invalid MPM upper-layer census");
            var idle=previousUpper14;previousUpper14=upper14;upper14=idle;
            if(upper14.count<required){
                // The old work page is never read again. Allocate a
                // multiple of 8192 records without a simulation cutoff.
                var larger=new ComputeBuffer(Math.Min(bound,checked((required+8191)&~8191)),80);
                upper14.Dispose();upper14=larger;
            }
            m.SetBuffer(seed,"UpperPrev14",previousUpper14);
            BindUpper14(seed);BindUpper14(scatter);BindUpper14(gather);BindUpper14(finish);
            climate14.SetBuffer(contact14,"Upper14",upper14);
            long bytes=80L*(upper14.count+previousUpper14.count)+8L*ownerCount14;
            if(bytes>maxPoolBytes14){
                maxPoolBytes14=bytes;
                if(diagnostic)Debug.Log($"SNOW_MPM_PAGES tick={steps+1} needed={required} bytes={bytes} saved={240L*ownerCount14-bytes} waitMaxMs={maxPlanMs14:F2}");
            }
        }

        // The forest owns another instance of this shader. Buffer bindings
        // and record layout must travel together, including after re-link.
        internal void BindSurvey(ComputeShader target,int kernel){
            target.SetInt("ShortBed14",surveyLayout);
            target.SetBuffer(kernel,"Bed",Survey);
        }
        internal ComputeBuffer Layers=>atlas;
        internal void LinkForest(Action<ComputeShader,int> bind){
            cross=-1;
            if(bind==null||!m||atlas==null)return;
            int k=m.FindKernel("CrossSurface14");
            BindSurvey(m,k);m.SetBuffer(k,"Support14",atlas);
            m.SetBuffer(k,"Fragments14",fragments);m.SetBuffer(k,"MaterialPoints",points);
            bind(m,k);
            cross=k;
        }
        int resetFlight,seedFlight,impact,queue,land,fragmentCount,steps;
        uint[] report;
        const int FootCells=1024*1024;
        // Grid is an alias of the transport request buffer and is never disposed here.
        readonly bool diagnostic=Application.isBatchMode;
        internal SnowMPM(ComputeShader weather,int contact,ComputeBuffer bed,ComputeBuffer links,
                         int count,int faces,bool enabled,ComputeBuffer scratch,byte[] digest){
            try{
                if(!enabled){
                    pairs=new ComputeBuffer(2,4);transport=new ComputeBuffer(1,16);points=new ComputeBuffer(1,80);fragments=new ComputeBuffer(1,48);
                }else{
                    // Build compact owner indices once from the authenticated
                    // contact graph, including both ends of a bidirectional pair.
                    var words=new int[4*16384];
                    int n=0,outlets=0;
                    // Do not overlap the CPU map with the particle/atlas allocation.
                    {
                        using var mapStorage=new Unity.Collections.NativeArray<int>(count,Unity.Collections.Allocator.Persistent);
                        using var ownerStorage=new Unity.Collections.NativeArray<int>(Math.Min(1<<20,Math.Min(2*faces,count)),Unity.Collections.Allocator.Persistent);
                        var refs=new int[2*16384];
                        using var outletStorage=new Unity.Collections.NativeArray<int>(ownerStorage.Length,Unity.Collections.Allocator.Persistent);
                        // Writable views share the allocation disposed by each using declaration.
                        var map=mapStorage;var owners=ownerStorage;var outletByOwner=outletStorage;
                        pairs=new ComputeBuffer(faces*2,4);
                        for(int i=0;i<faces;i+=16384){
                            int length=Math.Min(16384,faces-i);
                            links.GetData(words,0,i*4,length*4);
                            for(int j=0;j<length;j++){
                                for(int s=0;s<2;s++){
                                int id=words[j*4+s];
                                if((uint)id>=count)throw new InvalidOperationException("MPM invalid receiver");
                                if(map[id]==0){
                                    if(n==owners.Length)throw new InvalidDataException("MPM owner index exceeds 20 bits");
                                    owners[n]=id;map[id]=++n;
                                }
                                refs[2*j+s]=map[id]-1;
                                }
                                if(words[j*4+2]==1){
                                    int owner=refs[j*2];
                                    if(outletByOwner[owner]==0)outletByOwner[owner]=++outlets;
                                    int code=outletByOwner[owner];
                                    refs[2*j]|=code<<20;refs[2*j+1]|=(code>>12)<<20;
                                }else if(words[j*4+2]==4){
                                    int code=++outlets;
                                    refs[2*j]|=code<<20;refs[2*j+1]|=(code>>12)<<20;
                                }
                            }
                            pairs.SetData(refs,0,i*2,length*2);
                        }
                        ids=new ComputeBuffer(n,4);ids.SetData(owners,0,0,n);
                        if(n>(1<<20)||count>=1<<23||outlets==0||outlets>=1<<23)throw new InvalidDataException("MPM graph limits");
                    }
                    // Upload a small page at a time; the CPU never holds the full atlas.
                    using(var file=new BinaryReader(File.OpenRead(Path.Combine(Application.streamingAssetsPath,"Spans14.bytes")))){
                        if(System.Text.Encoding.ASCII.GetString(file.ReadBytes(8))!="JXSPAN02")throw new InvalidDataException("Column index version");
                        foreach(byte b in digest)if(file.ReadByte()!=b)throw new InvalidDataException("Stale column index");
                        if(file.ReadInt32()!=count || file.ReadInt32()!=1536*1536)throw new InvalidDataException("Column extent");
                        int sources=file.ReadInt32();spanBins=file.ReadInt32();
                        int entries=checked(count+1536*1536+sources*3+spanBins*2);
                        if(spanBins<=0 || spanBins>sources || file.BaseStream.Length!=56L+4L*entries)throw new InvalidDataException("Column data size");
                        Survey=bed;
                        using(var roles=new BinaryReader(File.OpenRead(Path.Combine(Application.streamingAssetsPath,"JointRoof14.bytes")))){
                            if(System.Text.Encoding.ASCII.GetString(roles.ReadBytes(8))!="JXJNT001")
                                throw new InvalidDataException("Roof ownership version");
                            foreach(byte b in digest)if(roles.ReadByte()!=b)throw new InvalidDataException("Stale roof ownership");
                            if(roles.ReadInt32()!=count||roles.ReadInt32()!=sources)throw new InvalidDataException("Roof ownership dimensions");
                            int seats=roles.ReadInt32(),edges=roles.ReadInt32(),size=(count+15)/16;
                            if(edges<1||edges>sources||seats<edges||seats>count||roles.BaseStream.Length!=56L+4L*size)
                                throw new InvalidDataException("Roof attribution size");
                            RoofClasses=SnowInput.Load(roles,size);
                            Debug.Log($"SNOW_ROOF_CLASSES seats={seats} edges={edges} bytes={size*4}");
                        }
                    atlas=new ComputeBuffer(FootCells+entries,4);
                        var page=new byte[words.Length*4];
                        for(int i=0;i<entries;i+=words.Length){
                            int len=Math.Min(entries-i,words.Length);
                            SnowInput.Fill(file,page,len*4);Buffer.BlockCopy(page,0,words,0,len*4);
                            atlas.SetData(words,0,FootCells+i,len);
                        }
                        Debug.Log($"SNOW_SPANS entries={entries} sources={sources} bins={spanBins} firstSlot={2*outlets}");
                    }
                    fragmentCount=2*(outlets+spanBins);
                    fragments=new ComputeBuffer(fragmentCount,48);

                    bool sparse=Array.IndexOf(Environment.GetCommandLineArgs(),"-mpmStream14")>=0 &&
                        Array.IndexOf(Environment.GetCommandLineArgs(),"-jxDenseMPM14")<0;
                    points=new ComputeBuffer(n*(sparse?1:Strata)+fragmentCount,80);
                    weather.SetInt("PointCount",n);
                    int slots=checked(n*Strata+fragmentCount);
                    bool tail=scratch.count>=2*Capacity+slots;
                    if(!tail)live=new ComputeBuffer(slots,4);
                    transport=new ComputeBuffer(n,16);
                    if(scratch.count<count||scratch.count<2*Capacity||scratch.stride!=16)throw new InvalidOperationException("MPM shared scratch capacity");
                    grid=scratch;
                    totals=new ComputeBuffer(8,4);
                    dispatch=new ComputeBuffer(3,4,ComputeBufferType.IndirectArguments);
                    m=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/SnowMPM"));
                    surveyLayout=MeshCatchment.SurveyLayout14(bed,count);
                    m.SetInt("Strata",Strata);m.SetInt("PointCount",n);m.SetInt("Count",count);m.SetInt("HashMask",Capacity-1);
                    if(tail)m.EnableKeyword("JX_GRID_TAIL14");
                    if(sparse){
                        m.EnableKeyword("JX_SPARSE14");weather.EnableKeyword("JX_SPARSE14");
                        ownerCount14=n;climate14=weather;contact14=contact;
                        pages14=new ComputeBuffer(n,8);
                        previousUpper14=new ComputeBuffer(1,80);upper14=new ComputeBuffer(1,80);
                        planner14=m.FindKernel("PlanLayers14");
                        m.SetBuffer(planner14,"Owners",ids);m.SetBuffer(planner14,"Totals",totals);
                        m.SetBuffer(planner14,"LayerBuild14",pages14);
                        weather.SetBuffer(contact,"LayerRead14",pages14);
                        weather.SetBuffer(contact,"Upper14",upper14);
                    }
                    Debug.Log($"SNOW_ACTIVE_POOL shared={tail} avoided={(tail?4L*slots:0)} slots={slots}");
                    groups=(n+127)/128;
                    resetCount=m.FindKernel("ResetCount");m.SetBuffer(resetCount,"Totals",totals);
                    reset=m.FindKernel("ClearMaterial");seed=m.FindKernel("Seed");prepare=m.FindKernel("PrepareCount");
                    scatter=m.FindKernel("Scatter");gather=m.FindKernel("Gather");gravity=m.FindKernel("AdvanceGrid");
                    clear=m.FindKernel("ClearGrid");finish=m.FindKernel("Finish");
                    foreach(int k in new[]{seed,scatter,gather,finish}){
                        m.SetBuffer(k,tail?"Grid":"Live",tail?grid:live);m.SetBuffer(k,"Totals",totals);m.SetBuffer(k,"MaterialPoints",points);
                    }
                    foreach(int k in new[]{clear,scatter,gravity,gather})m.SetBuffer(k,"Grid",grid);
                    foreach(int k in new[]{reset,seed,finish})m.SetBuffer(k,"Transport",transport);
                    m.SetBuffer(reset,"MaterialPoints",points);
                    if(sparse)m.SetBuffer(reset,"LayerBuild14",pages14);
                    m.SetBuffer(seed,"Owners",ids);BindSurvey(m,seed);
                    m.SetBuffer(prepare,"Totals",totals);m.SetBuffer(prepare,"DispatchSize",dispatch);
                    m.SetInt("FragmentCount14",fragmentCount);
                    int empty=m.FindKernel("ResetAtlas14"),build=m.FindKernel("RegisterAtlas14");
                    resetFlight=m.FindKernel("ResetFlight14");seedFlight=m.FindKernel("SeedFlight14");
                    impact=m.FindKernel("Impact14");queue=m.FindKernel("QueueLand14");land=m.FindKernel("Land14");
                    foreach(int k in new[]{empty,build,impact})m.SetBuffer(k,"Support14",atlas);
                    foreach(int k in new[]{build,impact,queue,land})BindSurvey(m,k);
                    foreach(int k in new[]{resetFlight,seedFlight,impact,land})m.SetBuffer(k,"MaterialPoints",points);
                    foreach(int k in new[]{scatter,gather,impact,queue,resetFlight,land})m.SetBuffer(k,"Fragments14",fragments);
                    m.SetBuffer(seedFlight,tail?"Grid":"Live",tail?grid:live);m.SetBuffer(seedFlight,"Totals",totals);
                    roof=m.FindKernel("LaunchRoof14");clearLand=m.FindKernel("ClearLand14");
                    m.SetInt("SpanBins14",spanBins);
                    m.SetBuffer(clearLand,"Fragments14",fragments);m.SetBuffer(clearLand,"Grid",grid);
                    m.SetBuffer(roof,"Fragments14",fragments);m.SetBuffer(roof,"MaterialPoints",points);
                    m.SetBuffer(roof,"HallRole14",RoofClasses);m.SetBuffer(roof,"Support14",atlas);BindSurvey(m,roof);
                    m.SetBuffer(queue,"Grid",grid);m.SetBuffer(land,"Grid",grid);
                    m.Dispatch(empty,FootCells/128,1,1);
                    m.Dispatch(build,(count+127)/128,1,1);
                    Clear();
                    Debug.Log($"SNOW_MPM sites={n} links={faces} grid={Capacity} substeps=8 layers={Strata} slots={fragmentCount} sharedScratch={2L*Capacity*16} explicitBytes={(84L*Strata+20)*n+132L*fragmentCount+4L*atlas.count+8L*faces+44-(tail?4L*slots:0)-(sparse?232L*n-160:0)}");
                }
                weather.SetInt("UseMPM",enabled?1:0);
                weather.SetBuffer(contact,"MaterialPoints",points);weather.SetBuffer(contact,"Fragments14",fragments);
                weather.SetBuffer(contact,"LipSupport14",atlas??pairs);
        weather.SetBuffer(contact,"ParticlePair",pairs);weather.SetBuffer(contact,"DisplacedSnow",transport);
            }catch{Dispose();throw;}
        }
        internal void Clear(){
            steps=0;
            if(m){totals.SetData(zeros);m.Dispatch(reset,groups,1,1);m.Dispatch(resetFlight,(fragmentCount+127)/128,1,1);}
        }
        internal void Step(ComputeBuffer next,ComputeBuffer history,Vector2 wind,ComputeBuffer audit){
            if(!m)return;
            m.Dispatch(resetCount,1,1,1);
            m.SetInt("SpanClock14",steps);
            m.SetBuffer(roof,"LandingStock14",next);m.SetBuffer(roof,"LandingAge14",history);
            m.SetInt("TraceLand14",audit.count>1?1:0);m.SetBuffer(roof,"LandingTrace14",audit);
            m.SetVector("WindMPM",new Vector4(wind.x,wind.y,0,0));
            m.SetBuffer(seed,"Published",next);m.SetBuffer(seed,"History",history);
            m.SetBuffer(impact,"Published",next);
            if(cross>=0)m.SetBuffer(cross,"Published",next);
            m.Dispatch(roof,(spanBins+127)/128,1,1);
            if(pages14!=null)PlanUpper14(next,history);
            m.Dispatch(seed,groups,1,1);
            m.Dispatch(seedFlight,(fragmentCount+255)/256,1,1);
            m.Dispatch(prepare,1,1,1);
            for(int j=0;j<8;j++){
                m.Dispatch(clear,Capacity/128,1,1);
                m.DispatchIndirect(scatter,dispatch);
                m.Dispatch(gravity,Capacity/128,1,1);
                m.DispatchIndirect(gather,dispatch);
                if(cross>=0)m.Dispatch(cross,(fragmentCount+255)/256,1,1);
                m.Dispatch(impact,(fragmentCount+255)/256,1,1);
            }
            m.DispatchIndirect(finish,dispatch);
            // No weather kernel reads requests again until the next Prepare.
            m.Dispatch(clearLand,(fragmentCount+127)/128,1,1);
            m.Dispatch(queue,(fragmentCount+127)/128,1,1);
            m.SetBuffer(land,"LandingStock14",next);m.SetBuffer(land,"LandingAge14",history);
            m.SetInt("TraceLand14",audit.count>1?1:0);m.SetBuffer(land,"LandingTrace14",audit);
            m.Dispatch(land,(fragmentCount+127)/128,1,1);
            steps++;
            if(diagnostic && (steps<=8||steps%32==0))Audit();
        }
        internal void Audit(){
            if(!m||!diagnostic||steps==0)return;
            totals.GetData(counters);
            Debug.Log($"MPM_STEP {steps} active={counters[0]} columns={counters[7]} overflow={counters[1]+counters[5]} invalid={counters[2]+counters[6]} moved={counters[3]} plastic={counters[4]}");
            if((counters[1]|counters[2]|counters[5]|counters[6])!=0)
                throw new InvalidOperationException("MPM sparse grid or material invalid");
        }
        // Diagnostic readback only, never on a camera change or per render frame.
        public double Airborne(string path=null){
            if(!m)return 0;
            report??=new uint[fragmentCount*12];
            fragments.GetData(report);
            double released=0,landed=0,held=0;
            long hits=0,fractures=0,repeated=0,diverted=0;
            int moving=0,across=0,visible=0;
            for(int j=0;j<report.Length;j+=12){
                float Read(int i)=>BitConverter.Int32BitsToSingle((int)report[j+i]);
                released+=Read(8);landed+=Read(9);held+=Read(11);
                hits+=report[j+4];fractures+=report[j+5];repeated+=report[j+6];diverted+=report[j+7];
                if(Read(11)>0){moving++;if((report[j+2]&65535u)>0&&(report[j+2]&262144u)==0)visible++;if((report[j+2]&65535u)>=8)across++;}
            }
            if(!(Math.Abs(released-landed-held)<=Math.Max(.00002,.00001*released)))
                throw new InvalidDataException("MPM detached budget");
            if(path!=null){
                var blob=new byte[128*1024];
                using(var stream=File.Create(path)){
                    for(int offset=0;offset<report.Length*4;offset+=blob.Length){
                        int bytes=Math.Min(blob.Length,report.Length*4-offset);
                        Buffer.BlockCopy(report,offset,blob,0,bytes);
                        stream.Write(blob,0,bytes);
                    }
                }
                // Only the detached tail. Do not copy every attached slab.
                var read=UnityEngine.Rendering.AsyncGPUReadback.Request(points,fragmentCount*80,(points.count-fragmentCount)*80);
                read.WaitForCompletion();
                if(read.hasError)throw new IOException("Detached particle state");
                var payload=read.GetData<byte>();
                using(var stream=File.Create(path+".apic")){
                    for(int offset=0;offset<payload.Length;offset+=blob.Length){
                        int bytes=Math.Min(blob.Length,payload.Length-offset);
                        Unity.Collections.NativeArray<byte>.Copy(payload,offset,blob,0,bytes);
                        stream.Write(blob,0,bytes);
                    }
                }
                if(arguments!=null){
                    var count=new GraphicsBuffer.IndirectDrawIndexedArgs[1];
                    arguments.GetData(count);
                    if(count[0].indexCountPerInstance!=60u*visible)throw new InvalidDataException("Stale clump mesh");
                    Debug.Log($"SNOW_CLUMP_DRAW {visible} pieces {count[0].indexCountPerInstance/3} faces");
                }
            }
            Debug.Log(FormattableString.Invariant($"MPM_FLIGHT tick={steps} active={moving} multi={across} released={released*.0004:R} deposited={landed*.0004:R} held={held*.0004:R} hits={hits} split={fractures} repeat={repeated} diverted={diverted}"));
            return held;
        }
        Mesh flakeMesh;
        GraphicsBuffer vertices,arguments;
        int resetDraw,emitDraw;
        public void InitDraw(){
            if(!m || flakeMesh)return;
            flakeMesh=new Mesh{name="离体雪块",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,hideFlags=HideFlags.HideAndDontSave};
            flakeMesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            flakeMesh.SetVertexBufferParams(fragmentCount*12,
                new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Position),
                new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Normal,UnityEngine.Rendering.VertexAttributeFormat.SNorm8,4),
                new UnityEngine.Rendering.VertexAttributeDescriptor(UnityEngine.Rendering.VertexAttribute.Color,UnityEngine.Rendering.VertexAttributeFormat.Float16,2));
            if(flakeMesh.GetVertexBufferStride(0)!=20)throw new InvalidDataException("Fragment stream format");
            flakeMesh.SetIndexBufferParams(fragmentCount*60,UnityEngine.Rendering.IndexFormat.UInt32);
            const int batch=4096;
            var page=new int[batch*60];
        int[] hull={0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,
            3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1};
            const UnityEngine.Rendering.MeshUpdateFlags flags=UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds|UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices;
            for(int offset=0;offset<fragmentCount;offset+=batch){
                int n=Math.Min(fragmentCount-offset,batch);
                int at=0;
            for(int i=0;i<n;i++)foreach(int v in hull)page[at++]=(offset+i)*12+v;
            flakeMesh.SetIndexBufferData(page,0,offset*60,at,flags);
            }
            flakeMesh.subMeshCount=1;
            flakeMesh.SetSubMesh(0,new UnityEngine.Rendering.SubMeshDescriptor(0,fragmentCount*60),flags);
            flakeMesh.bounds=new Bounds(new Vector3(0,10,0),new Vector3(32,23,30));
            flakeMesh.UploadMeshData(true);
            vertices=flakeMesh.GetVertexBuffer(0);
            arguments=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
            emitDraw=m.FindKernel("EmitFragments14");resetDraw=m.FindKernel("ResetFragmentsDraw14");
            m.SetBuffer(resetDraw,"FlakeArgs14",arguments);m.SetBuffer(emitDraw,"FlakeArgs14",arguments);
            m.SetBuffer(emitDraw,"Fragments14",fragments);
        m.SetBuffer(emitDraw,"FlakeVertices14",vertices);m.SetBuffer(emitDraw,"MaterialPoints",points);
            m.Dispatch(resetDraw,1,1,1);
            Debug.Log($"SNOW_FRAGMENTS capacity={fragmentCount} drawBytes={480L*fragmentCount+20}");
        }
        public void Submit(Material pack){
            if(!flakeMesh||!pack||steps==0)return;
            var rp=new RenderParams(pack){worldBounds=flakeMesh.bounds,shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On,
                receiveShadows=true,motionVectorMode=MotionVectorGenerationMode.ForceNoMotion};
            Graphics.RenderMeshIndirect(rp,flakeMesh,arguments);
        }
        public void Publish(){
            if(!flakeMesh)return;
            m.Dispatch(resetDraw,1,1,1);m.Dispatch(emitDraw,(fragmentCount+127)/128,1,1);
        }
        public void Dispose(){
            vertices?.Dispose();arguments?.Dispose();if(flakeMesh)Object.Destroy(flakeMesh);
            if(climate14)climate14.DisableKeyword("JX_SPARSE14");
            pages14?.Dispose();previousUpper14?.Dispose();upper14?.Dispose();
            points?.Dispose();live?.Dispose();fragments?.Dispose();RoofClasses?.Dispose();atlas?.Dispose();ids?.Dispose();totals?.Dispose();
            dispatch?.Dispose();pairs?.Dispose();transport?.Dispose();if(m)Object.Destroy(m);
        }
    }
}