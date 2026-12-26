using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.R16 {
    // Two fragment tracks per three-pad bough per weather tick. Fixed memory even in
    // continuous storms. Track hall imports and exports separately from terrain.
    internal sealed class ForestFall : IDisposable {
        internal ComputeBuffer Intake=>grove.intake;
        readonly Grove grove;
        // The weather and canopy dispatches are ordered on the graphics queue.
        // No request/landing work may overlap this temporary use of the grid.
        sealed class Grove : IDisposable {
            const int Capacity=1<<20;
            readonly ComputeShader m;
            internal readonly ComputeBuffer intake,points;
            readonly ComputeBuffer events,live,counters,dispatch,index,privateGrid;
            readonly int clear,init,seed,start,reset,prepare,scatter,gravity,gather,impact;
            internal readonly int count;
            readonly JianXiu.Snow.SnowRegion hall;
            readonly JianXiu.Snow.SnowMPM building;
            readonly ComputeBuffer book,court;
            readonly Vector2Int[] padsNear;
            readonly int extract=-1,forestPairs;
            readonly int cross=-1,seat=-1;
            readonly uint[] totals=new uint[4130];
            int Groups=>(count+255)/256;
            static ComputeBuffer Map(Vector3[] p){
                const int width=320;
                var offsets=new int[width*width+1];
                int Cell(float x)=>Mathf.Clamp(Mathf.FloorToInt(x)+160,0,width-1);
                int[] map=null;
                for(int pass=0;pass<2;pass++){
                    for(int i=0;i<p.Length;i+=5){
                        Vector3 lo=p[i],hi=p[i];
                        for(int j=1;j<4;j++){lo=Vector3.Min(lo,p[i+j]);hi=Vector3.Max(hi,p[i+j]);}
                        // Cover an inclined ellipse, sweep and grain radius.
                        float halo=.12f+.5f*Vector3.Distance(p[i+1],p[i+3]);
                        for(int z=Cell(lo.z-halo);z<=Cell(hi.z+halo);z++)
                        for(int x=Cell(lo.x-halo);x<=Cell(hi.x+halo);x++){
                            int k=z*width+x;
                            if(pass==0)offsets[k+1]++;else map[offsets[k]++]=i/5;
                        }
                    }
                    if(pass==0){
                        offsets[0]=offsets.Length;
                        for(int k=1;k<offsets.Length;k++)offsets[k]+=offsets[k-1];
                        map=new int[offsets[offsets.Length-1]];
                        Array.Copy(offsets,map,offsets.Length);
                    }
                }
                var buffer=new ComputeBuffer(map.Length,4);buffer.SetData(map);return buffer;
            }
            public Grove(ForestFall f,int pads,ComputeBuffer rest,ComputeBuffer storage,ComputeBuffer areas,Vector3[] shape,ComputeBuffer emitted){
                var ids=new System.Collections.Generic.List<Vector2Int>();
                if(f.hall.Material?.Layers!=null)
                    for(int i=0;i<pads;i++){
                        var root=shape[5*i];var tip=shape[5*i+2];
                        if(Mathf.Min(Mathf.Abs(root.x),Mathf.Abs(tip.x))<16.5f&&Mathf.Min(Mathf.Abs(root.z),Mathf.Abs(tip.z))<15.5f)
                            ids.Add(new Vector2Int(i,0));
                    }
                padsNear=ids.ToArray();
                forestPairs=(pads/3+4)/5;
                count=2*forestPairs+16*padsNear.Length;
                m=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/SnowMPM"));
                intake=new ComputeBuffer(pads,16);
                index=Map(shape);
                points=new ComputeBuffer(count,80);events=new ComputeBuffer(count,48);live=new ComputeBuffer(count,4);
                counters=new ComputeBuffer(8,4);dispatch=new ComputeBuffer(3,4,ComputeBufferType.IndirectArguments);
                var scratch=f.hall.BetweenWeatherSteps;
                if(scratch==null||scratch.stride!=16||scratch.count<2*Capacity)
                    scratch=privateGrid=new ComputeBuffer(2*Capacity,16);
                m.SetInt("PointCount",0);m.SetInt("HashMask",Capacity-1);m.SetInt("FragmentCount14",count);
                m.SetInt("GroveN14",f.n);m.SetInt("GroveBranches14",pads/3);
                clear=m.FindKernel("ClearGrid");init=m.FindKernel("ResetFlight14");seed=m.FindKernel("SeedFlight14");
                start=m.FindKernel("LaunchTree14");reset=m.FindKernel("ResetCount");prepare=m.FindKernel("PrepareCount");
                scatter=m.FindKernel("Scatter");gravity=m.FindKernel("AdvanceGrid");gather=m.FindKernel("Gather");impact=m.FindKernel("TreeImpact14");
                foreach(int k in new[]{reset,seed,prepare,scatter,gather})m.SetBuffer(k,"Totals",counters);
                foreach(int k in new[]{clear,gravity,scatter,gather})m.SetBuffer(k,"Grid",scratch);
                foreach(int k in new[]{init,seed,start,scatter,gather,impact})m.SetBuffer(k,"MaterialPoints",points);
                foreach(int k in new[]{init,start,scatter,gather,impact})m.SetBuffer(k,"Fragments14",events);
                foreach(int k in new[]{seed,scatter,gather})m.SetBuffer(k,"Live",live);
                m.SetBuffer(prepare,"DispatchSize",dispatch);m.SetBuffer(start,"GrovePackets14",f.packets);
                m.SetBuffer(impact,"TwigRest14",rest);m.SetBuffer(impact,"TwigLoad14",storage);
                m.SetBuffer(impact,"TwigArea14",areas);m.SetBuffer(impact,"TwigIndex14",index);
                m.SetBuffer(impact,"TwigIntake14",intake);m.SetBuffer(impact,"GroveHits14",f.hits);
                m.SetBuffer(impact,"GroveBed14",f.soil);m.SetBuffer(impact,"GroveStock14",f.mass);m.SetBuffer(impact,"GroveAxis14",f.axis);
                hall=f.hall;
                building=hall.Material;
                if(building?.Layers!=null){
                    book=new ComputeBuffer(count+totals.Length,4);
                    book.SetData(totals);
                    void Bind(ComputeShader target,int k){
                        target.SetBuffer(k,"TwigRest14",rest);target.SetBuffer(k,"TwigLoad14",storage);
                        target.SetBuffer(k,"TwigArea14",areas);target.SetBuffer(k,"TwigIndex14",index);
                        target.SetBuffer(k,"TwigIntake14",intake);target.SetBuffer(k,"BridgeBook14",book);
                    }
                    cross=m.FindKernel("CrossSurface14");seat=m.FindKernel("SeatCross14");
                    foreach(int k in new[]{cross,seat}){
                        building.BindSurvey(m,k);m.SetBuffer(k,"MaterialPoints",points);
                        m.SetBuffer(k,"Fragments14",events);m.SetBuffer(k,"BridgeBook14",book);
                    }
                    if(building.RoofClasses==null)throw new InvalidOperationException("Missing survey surface classes");
                    m.SetBuffer(seat,"HallRole14",building.RoofClasses);
                    m.SetBuffer(cross,"Support14",building.Layers);
                    Bind(m,cross);building.LinkForest(Bind);
                    if(padsNear.Length>0){
                        extract=m.FindKernel("LaunchCourt14");
                        court=new ComputeBuffer(padsNear.Length,8);
                        m.SetInt("CourtFirst14",2*forestPairs);m.SetInt("CourtCount14",padsNear.Length);
                        m.SetBuffer(extract,"CourtPads14",court);m.SetBuffer(extract,"CourtEject14",emitted);
                        m.SetBuffer(extract,"MaterialPoints",points);m.SetBuffer(extract,"Fragments14",events);
                        m.SetBuffer(extract,"TwigIntake14",intake);m.SetBuffer(extract,"TwigRest14",rest);m.SetBuffer(extract,"Totals",counters);
                    }
                }
                Debug.Log($"SNOW_GROVE pads={pads} pairs={count/2} atlas={index.count} shared={privateGrid==null} courtyard={padsNear.Length}");
            }
            public void Reset(){Array.Clear(totals,0,totals.Length);book?.SetData(totals);court?.SetData(padsNear);counters.SetData(new uint[8]);m.Dispatch(init,(count+127)/128,1,1);}
            public void Extract(Vector2 wind){
                m.SetVector("WindMPM",new Vector4(wind.x,wind.y,0,0));
                if(extract>=0)m.Dispatch(extract,(padsNear.Length+63)/64,1,1);
            }
            public void Step(int offset,Vector2 wind){
                m.SetInt("PacketOffset14",offset);m.SetVector("WindMPM",new Vector4(wind.x,wind.y,0,0));
                m.Dispatch(reset,1,1,1);m.Dispatch(start,(forestPairs+127)/128,1,1);
                m.Dispatch(seed,Groups,1,1);m.Dispatch(prepare,1,1,1);
                if(cross>=0){
                    m.SetBuffer(cross,"Published",hall.DisplayStock);
                    m.SetBuffer(seat,"LandingStock14",hall.DisplayStock);
                }
                for(int j=0;j<8;j++){
                    m.Dispatch(clear,Capacity/128,1,1);m.DispatchIndirect(scatter,dispatch);
                    m.Dispatch(gravity,Capacity/128,1,1);m.DispatchIndirect(gather,dispatch);
                    if(cross>=0)m.Dispatch(cross,Groups,1,1);
                    m.Dispatch(impact,Groups,1,1);
                    if(cross>=0)m.Dispatch(seat,32,1,1);
                }
            }
#if UNITY_EDITOR
            public void Audit(string phase,ref double air,ref int inAir,ref double escaped,out double recycled,out double landed,out double queued){
                uint[] data=new uint[8];counters.GetData(data);
                if((data[1]|data[2]|data[5]|data[6])!=0)throw new InvalidOperationException("Grove grid faults");
                var raw=new uint[2048*20];
                double input=0,flight=0,soil=0,caught=0,outside=0,pending=0;ulong hits=0,split=0;
                for(int j=0;j<count;j+=2048){
                    int len=Math.Min(count-j,2048);
                    points.GetData(raw,0,j*20,len*20);
                    for(int k=0;k<len;k++){
                        float h=BitConverter.Int32BitsToSingle((int)raw[k*20+3]);
                        if(h>0){flight+=h*.0004;inAir++;}
                    }
                    events.GetData(raw,0,j*12,len*12);
                    for(int k=0;k<len;k++){
                        int o=k*12;
                        hits+=raw[o+4];split+=raw[o+5];
                        input+=BitConverter.Int32BitsToSingle((int)raw[o+8]);
                        caught+=BitConverter.Int32BitsToSingle((int)raw[o+9]);
                        outside+=BitConverter.Int32BitsToSingle((int)raw[o+10]);
                        soil+=BitConverter.Int32BitsToSingle((int)raw[o+11]);
                    }
                }
                recycled=0;
                for(int j=0;j<intake.count;j+=2048){
                    int len=Math.Min(intake.count-j,2048);
                    intake.GetData(raw,0,j*4,len*4);
                    for(int k=0;k<len;k++){
                        pending+=raw[k*4]*1.0e-9;
                        recycled+=(raw[k*4+1]+4294967296.0*raw[k*4+2])*1.0e-9;
                    }
                }
                book?.GetData(totals,0,0,totals.Length);
                if(totals[0]!=0)throw new InvalidOperationException("Uncommitted canopy contact");
                double Volume(int j)=>(totals[j]+4294967296.0*totals[j+1])*1.0e-9;
                double imported=Volume(2);
                landed=Volume(4);
                queued=0;
                if(court!=null){
                    var held=new Vector2Int[padsNear.Length];court.GetData(held);
                    for(int j=0;j<held.Length;j++){
                        if(held[j].x!=padsNear[j].x)throw new InvalidOperationException("Pad attribution");
                        queued+=(uint)held[j].y*1.0e-9;
                    }
                }
                if(imported>Volume(4120)||landed>Volume(4114)||Volume(4120)>Volume(4118)||Volume(4114)+Volume(4116)>Volume(4112)+1e-10)
                    throw new InvalidOperationException("Cross contact demand mismatch");
                Debug.Log(FormattableString.Invariant($"SNOW_EXCHANGE {phase} hallIncident={Volume(4112):F9} hallWant={Volume(4114):F9} hallWall={Volume(4116):F9} twigIncident={Volume(4118):F9} twigWant={Volume(4120):F9} twigLimited={totals[4122]} twigFull={totals[4123]} roofSource={Volume(4124):F9} roofTarget={Volume(4126):F9} edgeTarget={Volume(4128):F9}"));
                if(Volume(4124)>imported || Volume(4128)>Volume(4126) || Volume(4126)>landed)
                    throw new InvalidOperationException("Roof transfer exceeded receiving account");
                recycled+=pending-imported;
                double diff=input-caught-outside-flight-soil-landed;
                Debug.Log(FormattableString.Invariant($"SNOW_BRIDGE {phase} linked={book!=null} hallHits={totals[1]} boughHits={totals[6]} boughSeats={totals[7]} wall={totals[8]} split={totals[9]} hallSeats={totals[12]} toTree={imported:F9} toHall={landed:F9} upper={Volume(10):F9} elevated={Volume(13):F9}"));
                Debug.Log(FormattableString.Invariant($"GROVE_MPM {phase} input={input:F9} flying={flight:F9} caught={caught:F9} pending={pending:F9} ground={soil:F9} exported={outside:F9} hits={hits} split={split} residual={diff:E6}"));
                if(!(Math.Abs(diff)<1.0e-7+.0001*input && Math.Abs(caught-recycled)<1.0e-7+.0001*input))
                    throw new InvalidOperationException("Grove intake balance");
                air+=flight;escaped+=outside;
            }
#endif
            public void Dispose(){
                building?.LinkForest(null);book?.Dispose();court?.Dispose();
                intake.Dispose();points.Dispose();events.Dispose();live.Dispose();index.Dispose();
                counters.Dispose();dispatch.Dispose();privateGrid?.Dispose();Object.Destroy(m);
            }
        }
        const int Slots=32;
        readonly ComputeBuffer soil,axis,packets,hits,mass,stage,loss,list;
        readonly GraphicsBuffer vertices,args,flightGroups;
        readonly ComputeBuffer airborne;
        readonly int clearList;
        readonly JianXiu.Snow.SnowRegion hall;
        readonly ComputeBuffer verge,carry;
        readonly Material motes;
        readonly ComputeShader cs;
        readonly int reset,launch,fall,land,creep,shape,clearDraw,cull,coat;
        readonly RenderTexture surface;
        readonly int n,boughs,capacity;
        readonly Bounds bounds;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] coeff=new Vector4[6];
        readonly Vector4[] drift=new Vector4[Slots];
        readonly Vector2[] momentum=new Vector2[Slots];
        int slot=-1;
        float dt;
        bool shown=true;
#if UNITY_EDITOR
        bool compareBare;
        ComputeBuffer zeroStock;
#endif
        public ForestFall(Mesh terrain,Vector3[] points,float[] coords,int pads,ComputeBuffer emitted,RenderTexture baseColor,Material valley,JianXiu.Snow.SnowRegion weather,ComputeBuffer rest,ComputeBuffer storage,ComputeBuffer areas,Vector3[] padsWorld){
            hall=weather;
            n=coords.Length;boughs=2*(pads/3);capacity=boughs*Slots;
            if(n*n!=points.Length||boughs*3!=2*pads||terrain.GetVertexBufferStride(0)!=32)
                throw new InvalidOperationException("Forest support layout mismatch");
            var cells=new Vector2[Math.Min(32768,points.Length)];
            float Span(int i)=>(coords[Math.Min(n-1,i+1)]-coords[Math.Max(0,i-1)])*.5f;
            vertices=terrain.GetVertexBuffer(0);
            soil=new ComputeBuffer(points.Length,8);
            for(int start=0;start<points.Length;start+=cells.Length){
                int len=Math.Min(cells.Length,points.Length-start);
                for(int j=0;j<len;j++){
                    int i=start+j;
                    cells[j]=new Vector2(points[i].y,Span(i%n)*Span(i/n));
                }
                soil.SetData(cells,0,start,len);
            }
            axis=new ComputeBuffer(n,4);axis.SetData(coords);
            packets=new ComputeBuffer(capacity,16);
            hits=new ComputeBuffer(points.Length,4);
            mass=new ComputeBuffer(points.Length,4);stage=new ComputeBuffer(points.Length,4);
            loss=new ComputeBuffer(boughs,4);
            carry=new ComputeBuffer(Math.Max(boughs,n*n),8);
            grove=new Grove(this,pads,rest,storage,areas,padsWorld,emitted);
            list=new ComputeBuffer(capacity+grove.count,4);
            args=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,16);
            flightGroups=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,16);
            airborne=new ComputeBuffer(capacity+grove.count+1,4);
            cs=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/ForestFall"));
            reset=cs.FindKernel("Reset");launch=cs.FindKernel("Launch");fall=cs.FindKernel("Fall");
            land=cs.FindKernel("Land");creep=cs.FindKernel("Creep");shape=cs.FindKernel("Shape");
            clearDraw=cs.FindKernel("ClearDraw");cull=cs.FindKernel("Cull");
            clearList=cs.FindKernel("ClearFlightList");
            foreach(int k in new[]{clearList,fall,clearDraw})cs.SetBuffer(k,"FlightGroups",flightGroups);
            foreach(int k in new[]{fall,clearDraw,cull})cs.SetBuffer(k,"Airborne",airborne);
            cs.SetInt("N",n);cs.SetInt("Boughs",boughs);cs.SetInt("Slots",Slots);
            cs.SetBuffer(launch,"Ejected",emitted);
            cs.SetInt("GroveCount14",grove.count);
            foreach(int k in new[]{fall,cull})cs.SetBuffer(k,"GrovePoints14",grove.points);
            foreach(int k in new[]{reset,fall,launch,land,cull})cs.SetBuffer(k,"Packets",packets);
            foreach(int k in new[]{reset,fall,land,creep,shape})cs.SetBuffer(k,"Stock",mass);
            foreach(int k in new[]{reset,fall,land})cs.SetBuffer(k,"Hits",hits);
            foreach(int k in new[]{fall,creep,shape})cs.SetBuffer(k,"Ground",soil);
            foreach(int k in new[]{fall,creep,shape})cs.SetBuffer(k,"Axis",axis);
            foreach(int k in new[]{land,creep})cs.SetBuffer(k,"Stage",stage);
            foreach(int k in new[]{reset,land,creep})cs.SetBuffer(k,"Carry",carry);
            foreach(int k in new[]{reset,land})cs.SetBuffer(k,"Escape",loss);
            cs.SetBuffer(shape,"Terrain",vertices);
            var border=new Vector2Int[points.Length];
            int touched=0;
            for(int i=0;i<points.Length;i++){
                var p=points[i];
                float d=Mathf.Max(Mathf.Abs(p.x)-15.15f,Mathf.Abs(p.z)-13.65f);
                if(d < -3.4f || d>2.95f)continue;
                int id=hall.Apron(Mathf.Clamp(p.x,-15.08f,15.08f),Mathf.Clamp(p.z,-13.58f,13.58f));
                if(id<0)continue;
                float gain=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-3.4f,-1.34f,d))*
                    (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.16f,2.95f,d)));
                border[i]=new Vector2Int(id,Mathf.RoundToInt(gain*65535));
                touched++;
            }
            Debug.Log($"FOREST_EDGE {touched} live bindings");
            verge=new ComputeBuffer(points.Length,8);verge.SetData(border);
            cs.SetBuffer(shape,"Border",verge);
            surface=new RenderTexture(baseColor.descriptor){name="林下浮雪",autoGenerateMips=false,
                wrapMode=TextureWrapMode.Clamp,anisoLevel=4,filterMode=FilterMode.Trilinear};
            surface.Create();valley.SetTexture("_BaseColorMap",surface);
            coat=cs.FindKernel("Coat");
            cs.SetBuffer(coat,"Ground",soil);cs.SetBuffer(coat,"Stock",mass);
            cs.SetTexture(coat,"BaseTint",baseColor);cs.SetTexture(coat,"SnowTint",surface);
            cs.SetBuffer(cull,"DrawList",list);
            cs.SetBuffer(cull,"Args",args);cs.SetBuffer(clearDraw,"Args",args);
            motes=new Material(Resources.Load<Shader>("ContinuousSnow/Spindrift")){enableInstancing=true};
            motes.SetBuffer("_SnowPackets",list);
            motes.SetBuffer("_PacketPositions",packets);motes.SetBuffer("_GrovePoints",grove.points);
            motes.SetInt("_PacketCount",capacity);motes.SetInt("_PerCohort",boughs);
            bounds=terrain.bounds;
            Clear();
        }
        void Form(){
            cs.SetInt("ShowSnow",shown?1:0);
            cs.SetFloat("ValleyDepth",slot<0||hall.Domain==null?0:(float)hall.Domain.IncidentDepth);
            cs.SetBuffer(shape,"Apron",hall.DisplayStock);
            cs.Dispatch(shape,(n*n+255)/256,1,1);
            cs.Dispatch(coat,(surface.width+7)/8,(surface.height+7)/8,1);
            surface.GenerateMips();
        }
        public void Clear(){
            slot=-1;dt=0;grove.Reset();
            cs.Dispatch(reset,(Math.Max(capacity,n*n)+255)/256,1,1);
            Form();
        }
        public void Advance(Vector2 wind,float step){
            dt=step;slot=(slot+1)%Slots;
            // All parcels in a launch cohort share wind history. Integrate
            // horizontal drag once per cohort rather than per packet.
            float decay=Mathf.Exp(-1.962f*step);
            float mean=(1-decay)/(1.962f*step);
            momentum[slot]=.32f*wind;
            for(int i=0;i<Slots;i++){
                var delta=momentum[i]-wind;
                var v=wind+mean*delta;
                momentum[i]=wind+decay*delta;
                drift[i]=new Vector4(v.x,v.y,0,0);
            }
            cs.SetVectorArray("CohortWind",drift);
            motes.SetVectorArray("_GroveWind",drift);motes.SetInt("_CohortSlot",slot);
            motes.SetFloat("_GroveStep",dt);
            cs.SetInt("Slot",slot);cs.SetFloat("Dt",step);
            cs.Dispatch(clearList,1,1,1);
            grove.Extract(wind);
            cs.Dispatch(launch,(boughs+127)/128,1,1);
            grove.Step(slot*boughs,wind);
            cs.Dispatch(fall,(capacity+grove.count+127)/128,1,1);
            cs.Dispatch(land,(Math.Max(boughs,n*n)+127)/128,1,1);
            cs.Dispatch(creep,(n*n+255)/256,1,1);
            Form();
        }
        public void Present(Camera eye,bool wet,float blend){
            bool refresh=wet!=shown;
            shown=wet;
#if UNITY_EDITOR
            // Hide only the fallen canopy layer. Preserve direct snowfall,
            // the building boundary and lighting in the comparison.
            if(compareBare!=SuppressBed){
                compareBare=SuppressBed;
                if(compareBare&&zeroStock==null){
                    zeroStock=new ComputeBuffer(n*n,4);
                    var zeros=new float[Math.Min(32768,n*n)];
                    for(int i=0;i<n*n;i+=zeros.Length)zeroStock.SetData(zeros,0,i,Math.Min(zeros.Length,n*n-i));
                }
                var drawStock=compareBare?zeroStock:mass;
                cs.SetBuffer(shape,"Stock",drawStock);
                cs.SetBuffer(coat,"Stock",drawStock);
                refresh=true;
                Debug.Log($"FOREST_LAYER_ONLY {compareBare}");
            }
#endif
            if(refresh)Form();
            if(!wet||slot<0||!eye)return;
            GeometryUtility.CalculateFrustumPlanes(eye.cullingMatrix,planes);
            for(int i=0;i<6;i++)coeff[i]=new Vector4(planes[i].normal.x,planes[i].normal.y,planes[i].normal.z,planes[i].distance);
            cs.SetVectorArray("Planes",coeff);
            cs.SetVector("Eye",eye.transform.position);cs.SetFloat("Blend",blend);
            cs.Dispatch(clearDraw,1,1,1);
            cs.DispatchIndirect(cull,flightGroups,0);
            motes.SetFloat("_Extrapolate",(1-blend)*dt);
            if(SuppressFlight)return;
            var rp=new RenderParams(motes){worldBounds=bounds,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
            Graphics.RenderPrimitivesIndirect(rp,MeshTopology.Triangles,args);
        }
        internal static bool SuppressFlight,SuppressBed;
#if UNITY_EDITOR
        internal static Vector3 Landing;
        public void Audit(string path,string label,double released){
            var air=new Vector4[16384];
            var bed=new float[32768];var cell=new Vector2[bed.Length];
            int LoadPage(int start){
                int count=Math.Min(bed.Length,n*n-start);
                mass.GetData(bed,0,start,count);soil.GetData(cell,0,start,count);
                return count;
            }
            if(dt>0){
                var check=new uint[4];args.GetData(check);
                Debug.Log($"FOREST_DRAW {label} {check[0]/3} packets");
            }
            double retained=0,flying=0,exported=0;
            int touched=0,inAir=0;float peak=0;
            for(int j=0;j<capacity;j+=air.Length){
                int len=Math.Min(air.Length,capacity-j);
                packets.GetData(air,0,j,len);
                for(int k=0;k<len;k++){
                    var p=air[k];
                    if(p.w>0){flying+=p.w;inAir++;}else exported-=p.w;
                }
            }
            grove.Audit(label,ref flying,ref inAir,ref exported,out double recycled,out double landed,out double queued);
            for(int start=0;start<boughs;start+=bed.Length){
                int len=Math.Min(bed.Length,boughs-start);
                loss.GetData(bed,0,start,len);
                for(int j=0;j<len;j++)exported+=bed[j];
            }
            for(int start=0;start<n*n;start+=bed.Length){
                int len=LoadPage(start);
                for(int i=0;i<len;i++){
                    if(!(bed[i]>=0&&float.IsFinite(bed[i])))throw new InvalidOperationException("Invalid ground mass");
                    retained+=bed[i];float h=bed[i]/cell[i].y;
                    peak=Math.Max(h,peak);if(h>.001f)touched++;
                }
            }
            double residual=released-flying-exported-retained-recycled-landed-queued;
            if(!(Math.Abs(residual)<.00015+released*2e-5))throw new InvalidOperationException("Forest balance "+residual);
            if(!System.IO.File.Exists(path))System.IO.File.WriteAllText(path,"stage,released_m3,flying_m3,ground_m3,export_m3,residual_m3,air_packets,wet_over_1mm,peak_mm,recaptured_m3,toHall_m3,queued_m3\n");
            System.IO.File.AppendAllText(path,FormattableString.Invariant($"{label},{released:F9},{flying:F9},{retained:F9},{exported:F9},{residual:F9},{inAir},{touched},{peak*1000:F5},{recycled:F9},{landed:F9},{queued:F9}\n"));
            if(label=="held")using(var w=new System.IO.BinaryWriter(System.IO.File.Create(path+".depth"))){
                var axisData=new float[n];axis.GetData(axisData);
                float best=0;
                for(int start=0;start<n*n;start+=bed.Length){
                    int len=LoadPage(start);
                    for(int j=0;j<len;j++){
                        int i=start+j;
                        float h=bed[j]/cell[j].y;
                        w.Write(h);
                        Vector3 p=new Vector3(axisData[i%n],cell[j].x+h,axisData[i/n]);
                        if(h>best&&Mathf.Abs(p.x-24.6f)<6&&Mathf.Abs(p.z+1.32f)<7){
                            best=h;Landing=p;
                        }
                    }
                }
                Debug.Log($"FOREST_TARGET {Landing} {best}");
            }
        }
#endif
        public void Dispose(){
            #if UNITY_EDITOR
            zeroStock?.Dispose();
#endif
            grove.Dispose();surface.Release();Object.Destroy(surface);
            flightGroups.Dispose();airborne.Dispose();carry.Dispose();verge.Dispose();vertices.Dispose();args.Dispose();soil.Dispose();axis.Dispose();packets.Dispose();hits.Dispose();
            mass.Dispose();stage.Dispose();loss.Dispose();list.Dispose();Object.Destroy(cs);Object.Destroy(motes);
        }
    }
}
