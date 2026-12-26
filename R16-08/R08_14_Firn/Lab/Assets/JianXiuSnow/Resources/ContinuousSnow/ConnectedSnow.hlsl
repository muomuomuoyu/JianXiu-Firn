// Matchings have unique endpoints. Never consume a projected mesh or a camera mask.
// R = moisture age after this tick, Y stock is the last published value.
ByteAddressBuffer FlowLinks;
#ifdef MPM_REMAP14
StructuredBuffer<uint> ParticlePair, LipSupport14;
RWStructuredBuffer<float4> DisplacedSnow;
uint UseMPM;
uint PointCount;
#include "MaterialState14.hlsl"
// Integrate the lower run before deciding whether a riser is airborne.
// The return profile used by the stair solve has a mean of H/3 when
// it first reaches the lip, increasing to H/2 for a linear ramp. Only
// the connected reach within one repose length may contribute. Use
// immutable stock, never camera-dependent meshes or another lane's Out.
float toeStrip14(float3 upper,float3 lower,int offset) {
    float h=upper.y-lower.y;
    if(h<=.012)return 1.;
    int2 cell=int2(floor(lower.xz*50.))+512;
    int2 stepDir=int2(round((lower.xz-upper.xz)*50.));
    if(abs(stepDir.x)+abs(stepDir.y)!=1)return 0.;
    cell+=int2(-stepDir.y,stepDir.x)*offset;
    float sum=0.,reach=0.;
    float run=clamp(h/.56,Step,20.*Step);
    [loop]for(uint s=0;s<20u;s++,cell+=stepDir){
        if(reach>=run || any(cell<0) || any(cell>=1024))break;
        uint key=LipSupport14[uint(cell.y)*1024u+uint(cell.x)]&0x7fffffu;
        if(!key)break;
        float bedHeight=site(key-1u).y;
        if(abs(bedHeight-lower.y)>.012)break;
        float depth=Prev[key-1u].x;
        if(depth<.0012)break;
        float dl=min(Step,run-reach);
        reach+=dl;
        sum+=dl*max(0.,min(h,bedHeight+depth-lower.y));
    }
    return sum/(h*run);
}
float toeSupport14(float3 upper,float3 lower){
    float middle=toeStrip14(upper,lower,0);
    if(middle<=0.||middle>=.5)return middle;
    float left=toeStrip14(upper,lower,-1),right=toeStrip14(upper,lower,1);
    // A real slot open on both sides still sheds. The compression fan
    // spreads into wet neighbours behind a partially buried nosing.
    float flank=min(left,right);
    float bridge=min(middle*1.5,(middle+left+right)/3.);
    return max(middle,bridge+min(.12,flank*.52));
}
// One thread owns both columns for a matching. Move the free surface
// first. We transfer mass once (Out), and here transfer only its state.
// Subsequent matchings see the changed mobile reserves on both sides.
void advectParcel14(uint fromIndex,uint toIndex,float depth,float3 destination,float fill,uint slot,float3 launch,uint receiverKey){
    if(depth<=0.)return;
    Point14 moving=(Point14)0;
    float remaining=depth;
    [loop]for(int level=3;level>=0;--level){
        uint idx=fromIndex+uint(level)*PointCount;
        Point14 slab=readColumn14(idx);
        float take=min(remaining,slab.x.w);
        if(take<=0.)continue;
        moving=mixParcel14(moving,slab,take);
        remaining-=take;
        slab.x.w-=take;
        writeColumn14(idx,slab);
        if(remaining<=1.e-8)break;
    }
    // The pair is reserved before any debit. Only measured open
    // outlets can release; a blocked queue leaves stock on its bed.
    if(slot!=0xffffffffu){
        if(moving.x.w<depth){
            float remainingMass=depth-moving.x.w;
            Point14 loose=(Point14)0;
            loose.v.w=1.;loose.f0.x=loose.f1.y=loose.f2.z=1.;
            loose.x.xyz=launch;moving=mixParcel14(moving,loose,remainingMass);
        }
        moving.x=float4(launch,depth);
        float3 travel=destination-launch;
        float fallTime=sqrt(max(.002,2.*(-travel.y-fill)/9.81));
        // A lane describes the measured direction and available run,
        // never the impact address. Gravity and collisions decide that.
        float2 push=travel.xz/max(.06,fallTime);
        moving.v.xz+=push*min(.55,.53/max(.001,length(push)));
        moving.v.y=clamp(moving.v.y,-.32,.08);
        moving.c0.w=0.;moving.c1.w=1.;moving.c2.w=0.;
        moving.f0.w=launch.x;moving.f1.w=launch.y;moving.f2.w=launch.z;
        storePoint14(FLIGHT_START14+slot,moving);
        Fragment14 f=Fragments14[slot];
        f.contact=uint4(0,0,0,receiverKey+1u);
        f.ledger.x+=depth;f.ledger.w=depth;
        Fragments14[slot]=f;
        return;
    }
    if(moving.x.w<=0.)return;
    // The swept part enters at the incident face, not at the donor
    // centre. Dissipate inward normal motion on an actual impact.
    float3 arrived=destination;
    arrived.xz+=clamp(moving.x.xz-destination.xz,-.00995,.00995);
    arrived.y+=fill+.5*moving.x.w;
    float drop=max(0.,moving.x.y-arrived.y);
    float3 normal=float3(0,1,0);
    uint index=toIndex;
    [loop]for(uint s=1;s<4;s++){
        uint id=toIndex+s*PointCount;
        if(readColumn14(id).x.w<=0.)break;
        index=id;
    }
    Point14 receiver=readColumn14(index);
    if(receiver.x.w>0.)normal=normalize(float3(receiver.c0.w,receiver.c1.w,receiver.c2.w));
    if(drop>.012){
        float speed=sqrt(moving.v.y*moving.v.y+19.62*drop);
        float3 v=float3(moving.v.x,-speed,moving.v.z);
        v-=min(0.,dot(v,normal))*normal;
        moving.v.xyz=v*min(.73,1.08/max(.001,length(v)));
        moving.v.w=max(.65,moving.v.w*exp(-.027*speed));
    }
    moving.x.xyz=arrived;
    moving.f0.w=arrived.x;moving.f1.w=arrived.y;moving.f2.w=arrived.z;
    writeColumn14(index,mixParcel14(receiver,moving,moving.x.w));
}

#endif
RWStructuredBuffer<float2> FlowLedger;
uint FlowFirst,FlowCount,FlowAudit,FlowReset;
// Local 3-D control volume for a pair of finite-area receivers. Each of the
// two stations has three transverse strands. Cut the moving layer into eight
// vertical slabs. A floating off-axis strand may support just the top slabs,
// with an actual void below it. Never fill from a global height minimum.
// Side occupancy comes from the immutable start of the fixed tick, not Out:
// other disjoint pairs can write either flank in this very dispatch.
float2 flankInterval14(uint i,uint side) {
    int other=bedLinks14(i)[side];
    if(other<0 || (uint)other>=Count || (uint)other==i)return float2(0.,0.);
    float base=site(other).y;
    return float2(base,base+max(0.,Prev[other].x));
}
float slabFill14(float2 segment,float lo,float hi) {
    return saturate((min(hi,segment.y)-max(lo,segment.x))/max(hi-lo,1.e-7));
}
// Output is loose thickness that can collapse this tick and the fraction
// of the moving front bonded across the contact. No extra storage authority.
float2 avalanche14(uint i,uint j,float4 a,float4 b,float da,float db,
                   float sill,float hard,float bond,float span,bool chute) {
    float surface=a.y+da;
    float foot=b.y+db;
    float start=max(sill,a.y+bond);
    float loose=max(0.,surface-start);
    float head=surface-foot;
    float drop=max(0.,a.y-b.y);
    float overlapHeight=max(0.,min(surface,foot)-sill);
    float merge=smoothstep(.0008,min(.018,.85*Step),overlapHeight);
    if(loose<.0002 || head<.001)return float2(0.,merge);
    // A verified outlet admits a free fall; an ordinary bond only admits
    // material through a wet common aperture. Never discharge across air.
    if(!chute && overlapHeight<=.0008)return 0.;
    float2 run=abs(a.xz-b.xz);
    uint side=run.x>run.y?2u:0u;
    float2 am=flankInterval14(i,side),ap=flankInterval14(i,side+1u);
    float2 bm=flankInterval14(j,side),bp=flankInterval14(j,side+1u);
    float layer=loose*.125;
    float freeVolume=0.;
    // A free ledge fails under its own overburden. A submerged ledge
    // responds to the slope and retains more of its compacted core.
    float critical=span*lerp(.54,.79,saturate(hard/max(da,.0001)));
    float crest=foot+critical;
    float discharge=chute?smoothstep(.002,.032,drop-overlapHeight):0.;
    float lip=start+min(.014,.22*Step+.16*hard);
    [unroll]for(uint k=0;k<8;k++){
        float lo=start+layer*k,hi=start+layer*(k+1u);
        float2 back=float2(slabFill14(am,lo,hi),slabFill14(ap,lo,hi));
        float2 front=float2(slabFill14(bm,lo,hi),slabFill14(bp,lo,hi));
        float bearing=dot(back*front,float2(.5,.5));
        float sideBond=.25*dot(back+front,float2(1.,1.));
        float resistance=.38*sideBond+.27*bearing;
        float gate=lerp(crest,max(foot,lip),discharge*(1.-merge));
        // Integrate the cut cell analytically, avoiding vertical voxel steps.
        float failing=clamp(hi-max(lo,gate),0.,layer);
        freeVolume+=failing*(1.-resistance)*Step*Step;
    }
    float rate=lerp(.175,.31,smoothstep(.0,.11,head));
    float mobility=chute?1.:merge;
    return float2(rate*mobility*freeVolume/(Step*Step),merge);
}
float transfer14(uint i,uint j,float4 a,float4 b,float da,float db,float sill,uint mode,uint history){
    float occupied=a.y+da;
    float lower=b.y+db;
    float span=max(.5*Step,length(a.xz-b.xz));
    float settled=min(da,f16tof32(history&65535u));
    float hard=min(settled,f16tof32(history>>16));
    float bond=min(da,.0012+.05*settled+.33*hard);
    float budget=min(max(0.,da-bond),max(0.,b.w-db));
    if(budget<=0.)return 0.;
    float head=occupied-lower;
    float common=lower-sill;
    float wet=smoothstep(.0008,.011,min(da,db));
    float buried=smoothstep(-.002,.024,common);
    // Flow cannot climb through a dry obstacle. At a verified drop the
    // receiving side may be dry, but the upstream sill must be overtopped.
    float over=max(0.,occupied-sill);
    if(over<=0.)return 0.;
    float bulk=smoothstep(.015,.145,max(da,db));
    // Short, surveyed three-dimensional contacts. Keep the existing flat
    // seam diffusion and the long creep paths on their measured sills.
    if(mode!=0u && (mode==4u || mode==1u || span<.059)){
        bool chute=(mode==1u || mode==4u) && a.y>b.y+.012;
        float2 avalanche=avalanche14(i,j,a,b,da,db,sill,hard,bond,span,chute);
        float gravity=min(.46*max(0.,head),min(over,avalanche.x));
        if(mode==4u || mode==1u){
            // A long falling route is one of several independent lanes.
            // Avoid repeatedly discharging one donor through all of them.
            if(mode==1u){
                // Detached material takes time to clear the original shelf.
                // Keep the calibrated per-route release bound. A chute cannot
                // keep pouring once the deposit reaches its mouth.
                float distanceDown=max(0.,a.y-b.y);
                float adhesion=lerp(.018,.007,smoothstep(.18,.72,distanceDown/span));
                float outlet=max(0.,da-adhesion-.14*hard);
                float escape=1.-smoothstep(-.050,.005,common);
                float transit=.075*min(outlet,max(0.,head-.48*span))*escape;
                return min(budget,min(transit,gravity));
            }
            return min(budget,gravity);
        }
        // Keep sub-repose creep when a loaded contact has genuinely fused.
        float creep=min(.028*max(0.,head),.045*max(0.,common))*avalanche.y;
        return min(budget,min(over,max(gravity,creep)));
    }
    float exposed=abs(a.y-b.y);
    float repose=mode==0u?.024:(mode==3u?.36:lerp(.48,.225,bulk));
    float visible=mode==0u?1.:(mode==3u?wet*buried:lerp(wet,buried,smoothstep(.004,.031,exposed)));
    float crit=repose*span;
    float gain=mode==0u?.27:(mode==3u?.057:.116);
    // Once both snow columns stand well above the highest sampled sill,
    // a loose connected pack continues to creep below its avalanche angle.
    // Restricted to surveyed long paths, never short stair or roof cuts.
    // On a deeply buried shelf the additional head loads even the
    // older compacted layer. The mobile fraction remains bounded, and
    // only the shared depth above the sill contributes to overburden.
    float pressure=smoothstep(.135,.315,min(common,da));
    float creep=mode==2u?smoothstep(.058,.112,span)*smoothstep(.032,.132,common)
                    *(1.-lerp(.91,.42,pressure)*saturate(hard/max(da,.001))):0.;
    float drive=max(0.,head-crit)+.86*creep*clamp(head,0.,crit);
    return min(budget,min(over,drive*(gain+.155*creep)))*visible;
}
[numthreads(128,1,1)]
void ExchangeLoadedPack(uint lane:SV_DispatchThreadID){
    if(lane>=FlowCount)return;
    uint k=FlowFirst+lane;
    uint4 e=FlowLinks.Load4(k*16);
    if(e.x>=Count||e.y>=Count||e.x==e.y)return;
    float2 left=Out[e.x],right=Out[e.y];
    if(FlowAudit&&FlowReset)FlowLedger[k]=0.;
    if(max(left.x,right.x)<=.0012)return;
    float4 a=site(e.x),b=site(e.y);
    bool reverse=(a.y+left.x)<(b.y+right.x);
    if(reverse&&e.z==1u)return;
    uint i=reverse?e.y:e.x,j=reverse?e.x:e.y;
    float da=reverse?right.x:left.x,db=reverse?left.x:right.x;
    uint age=SnowAge[i];
    float q=transfer14(i,j,reverse?b:a,reverse?a:b,da,db,asfloat(e.w),e.z,age);
#ifdef MPM_REMAP14
    if(UseMPM!=0u && e.z!=0u){
        float4 from=reverse?b:a,to=reverse?a:b;
        float4 pointMotion=DisplacedSnow[ParticlePair[k*2+(reverse?1:0)]&0xfffffu];
        float sill=asfloat(e.w);
        float head=from.y+da-to.y-db;
        float wet=min(from.y+da,to.y+db)-sill;
        float span=length(from.xz-to.xz);
        bool chute=(e.z==1u||e.z==4u)&&from.y>to.y+.012;
        if((wet>.0008 || chute)&&span<.10 && pointMotion.w>0.){
            // Return the positive swept prism to this surveyed face. The
            // face is never allowed to draw from behind a dry sill. Use
            // one bounded exchange, not two overlapping gravity passes.
            float3 dir=float3(to.x-from.x,-min(.5*Step,max(0.,head)),to.z-from.z);
            float travel=max(0.,dot(pointMotion.xyz,dir)/max(.001,length(dir)));
            float volume=pointMotion.w*saturate(travel/max(span,Step));
            float dense=f16tof32(age>>16);
            float free=min(max(0.,da-.0013-.62*dense),max(0.,to.w-db));
            float through=min(max(0.,from.y+da-sill),.46*max(0.,head));
            if(chute)through=min(through,.075*max(0.,da-.008-.14*dense));
            float movement=min(min(free,through),volume);
            q=lerp(q,movement,chute?.33:.72);
        }
    }
#endif
    if(q<1.e-7)return;
    bool detached=false;
    #ifdef MPM_REMAP14
    if(UseMPM!=0u){
        uint sourcePair=k*2+(reverse?1u:0u);
        uint srcBits=ParticlePair[sourcePair],dstBits=ParticlePair[sourcePair^1u];
        uint source=srcBits&0xfffffu;
        uint slot=0xffffffffu;
        float3 launch=(reverse?b:a).xyz;
        float3 destination=(reverse?a:b).xyz;
        bool exposed=(e.z==1u||e.z==4u)&&launch.y>destination.y+db+.012;
        float supportRatio=0.;
        if(e.z==4u&&exposed){
            supportRatio=toeSupport14(launch,destination);
            // Once the supported wedge spans the lip, keep moving material
            // by conservative internal exchange. No launch or double debit.
            exposed=supportRatio<1./3.;
        }
        if(exposed){
            uint outlet=(ParticlePair[2*k]>>20)|((ParticlePair[2*k+1]>>20)<<12);
            if(outlet==0u || q<.000045)return;
            slot=(outlet-1u)*2u;
            uint at=FLIGHT_START14+slot;
            if(MaterialPoints[at].x.w>0.||MaterialPoints[at+1u].x.w>0.)return;
            // Do not debit a bonded layer which is absent from the mobile pool.
            float free=0.;
            [unroll]for(uint layer=0;layer<4;layer++)free+=readColumn14(source+layer*PointCount).x.w;
            q=min(q,free);
            // A lane points downhill but the receiving pack immediately beyond
            // the lip may already reach it. Sample the published previous step:
            // other threads can update Out at this third site in this matching.
            float2 heading=(reverse?a:b).xz-launch.xz;
            float reach=max(abs(heading.x),abs(heading.y));
            if(reach<.001)return;
            float2 exitPoint=launch.xz+.0106*heading/reach;
            int2 cell=int2(floor(exitPoint*50.))+512;
            if(any(cell<0)||any(cell>=1024))return;
            uint support=LipSupport14[uint(cell.y)*1024u+uint(cell.x)]&0x7fffffu;
            if(support==0u)return;
            float drop=launch.y-site(support-1).y;
            float floorStock=Prev[support-1].x;
            float gap=drop-floorStock;
            float crust=saturate(f16tof32(age>>16)/max(.001,da));
            float cohesion=.0028+.0052*crust;
            q*=smoothstep(.006,.036,gap);
            if(da<.008+cohesion || q<.00024+.00045*crust)return;
            // An unfilled wedge still resists shear. A thin adhering coat
            // cannot shed synchronous rows of grains at every time step.
            if(e.z==1u){
                // The long survey lane may end on the paving, with an
                // intervening square shoulder very close to the round bed.
                // Shear must first separate a coherent parcel from that
                // supported shoulder. Never infer free fall from the final
                // destination alone, or send a blocked parcel through it.
                float wedge=saturate(floorStock/max(.012,drop));
                float under=1.-smoothstep(.055,.185,drop);
                float resistance=max(smoothstep(.15,.55,wedge),under*.58);
                float mobile=max(0.,da-.016-.013*crust);
                q=min(q,.11*mobile)*(1.-resistance);
                if(q<.0011+.0008*crust)return;
            }
            if(e.z==4u){
                float arrest=smoothstep(.10,1./3.,supportRatio);
                // Current receiving depth, not just the previous snapshot.
                // A pressure-supported toe couples a shallow release back
                // into the slope before it can form a free clump.
                float wedge=abs(launch.y-destination.y);
                arrest=max(arrest,smoothstep(.12,.34,db/max(.012,wedge)));
                float excess=max(0.,da-.019-.013*crust);
                q=min(q,.11*excess)*(1.-arrest);
                if(q<.0011+.0008*crust)return;
            }
            launch.xz=exitPoint;
            launch.y+=da+pow(abs(.0004*q*.23873241),1./3.);
            detached=true;
        }
        advectParcel14(source,dstBits&0xfffffu,q,(reverse?a:b).xyz,db,slot,launch,j);
        // A displacement belongs to one publication. Adjacent matchings
        // sharing this donor must not spend the same swept prism twice.
        // Debit only its positive projection, retaining transverse motion.
        // Incoming snow already travelled and has no sweep until next Step.
        float4 residual=DisplacedSnow[source];
        if(residual.w>0.){
            float3 chord=(reverse?a:b).xyz-(reverse?b:a).xyz;
            chord.y=-min(.5*Step,max(0.,da-db-chord.y));
            float3 axis=chord/max(1.e-7,length(chord));
            float used=min(1.,q/residual.w);
            float reach=max(0.,dot(residual.xyz,axis));
            residual.xyz-=axis*min(reach,used*max(Step,length(chord.xz)));
            residual.w=max(0.,residual.w-q);
            DisplacedSnow[source]=residual;
        }
    }
    #endif
    float take=reverse?-q:q;
    if(!detached || !reverse)Out[e.x]=float2(left.x-take,left.y);
    if(!detached || reverse)Out[e.y]=float2(right.x+take,right.y);
    float remaining=da-q;
    float old=min(remaining,f16tof32(age&65535u));
    float dense=min(old,f16tof32(age>>16));
    SnowAge[i]=f32tof16(old)|(f32tof16(dense)<<16);
    // Landing is loose snow. Preserve the destination's compacted layer.
    if(FlowAudit)FlowLedger[k]+=float2(take,abs(take))*(Step*Step);
    if(TraceSlips){
        float4 delta=float4(0,0,take,take)*(Step*Step);
        if(!detached || !reverse)SiteAudit[e.x]-=delta;
        if(!detached || reverse)SiteAudit[e.y]+=delta;
    }
}