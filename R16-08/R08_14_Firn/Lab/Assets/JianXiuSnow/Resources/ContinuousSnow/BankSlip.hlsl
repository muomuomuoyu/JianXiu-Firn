// The reciprocal grid has disjoint even/odd edges on each axis. A pass owns
// both ends of each such edge, including a lower tread after the lip is buried.
// The active list reuses the proposal buffer AFTER the final transport slice.
RWStructuredBuffer<uint> BankArgs;
uint BankPass,TraceSlips;
[numthreads(1,1,1)]
void ClearBanks(uint lane:SV_DispatchThreadID){
    BankArgs[0]=0;BankArgs[1]=1;BankArgs[2]=1;BankArgs[3]=0;
}
groupshared uint localBanks,bankHead;
[numthreads(256,1,1)]
void QueueBanks(uint i:SV_DispatchThreadID,uint lane:SV_GroupIndex){
    if(lane==0)localBanks=0;
    GroupMemoryBarrierWithGroupSync();
    uint local=0;
    int j=-1,k=-1;
    bool use=false;
    if(i<Count){
        int4 ns=bedLinks14(i);
        j=ns.x;k=ns.z;
        float d=Published[i].x;
        float x=j>=0?Published[max(0,j)].x:0;
        float z=k>=0?Published[max(0,k)].x:0;
        float thick=max(d,max(x,z));
        use=thick>.105 && (j>=0||k>=0);
        if(use&&thick<.165){
            float y=site(i).y+d;
            use=(j>=0&&abs(y-site(max(0,j)).y-x)>.007)||
                (k>=0&&abs(y-site(max(0,k)).y-z)>.007);
        }
        if(use)InterlockedAdd(localBanks,1,local);
    }
    GroupMemoryBarrierWithGroupSync();
    if(lane==0&&localBanks)InterlockedAdd(BankArgs[3],localBanks,bankHead);
    GroupMemoryBarrierWithGroupSync();
    if(use){
        int2 grid=(int2)floor(site(i).xz/Step);
        uint parity=(grid.x&1)|((grid.y&1)<<1);
        RequestOut[bankHead+local]=float4(i,j,k,parity);
    }
}
void balancePair(uint lane){
    int4 edge=(int4)Requests[lane];
    uint axis=BankPass>>1;
    if((((uint)edge.w>>axis)&1u)!=(BankPass&1u))return;
    int i=edge.x,j=axis==0?edge.y:edge.z;
    if(j<0)return;
    float2 a=Out[i],b=Out[j];
    float4 p=site(i),q=site(j);
    float h=(p.y-q.y)+(a.x-b.x);
    float excess=abs(h)-lerp(.57,.34,smoothstep(.15,.31,max(a.x,b.x)))*Step;
    if(excess<=0)return;
    bool forward=h>0;
    float donor=forward?a.x:b.x;
    float room=forward?q.w-b.x:p.w-a.x;
    float bond=min(Accumulated*.33,SITE_BOND14(forward?i:j));
    // Supplement the ordinary creep only on mobile deep stock. No height
    // ceiling is imposed. Uphill transfer requires a submerged solid step.
    float motion=smoothstep(.082,.16,donor);
    float amount=motion*min(.455*excess,min(max(0,donor-bond),max(0,room)));
    if(amount<=0)return;
    float signedMove=forward?amount:-amount;
    Out[i]=float2(a.x-signedMove,a.y);
    Out[j]=float2(b.x+signedMove,b.y);
    if(TraceSlips){
        float4 transfer=float4(0,0,signedMove,signedMove)*(Step*Step);
        SiteAudit[i]-=transfer;SiteAudit[j]+=transfer;
    }
}
// Fixed grid, independent of the number of active pairs. Each parity pass
// consists of disjoint edges, so a lane can take a second edge without a
// global barrier. The next parity is a separate dispatch.
[numthreads(128,1,1)]
void BankFlow(uint lane:SV_DispatchThreadID){
    uint end=BankArgs[3];
    [loop]for(uint item=lane;item<end;item+=160u*128u)balancePair(item);
}
// Short cracks in a tread are internal contacts. Exchange equal volumes
// after deposition, before the child reconstruction. A dry gap cannot
// conduct until enough snow reaches its edges. No cross-storey links.
ByteAddressBuffer JointPairs;
uint PairStart,PairCount;
[numthreads(128,1,1)]
void SettleJoints(uint lane:SV_DispatchThreadID){
    if(lane>=PairCount)return;
    uint2 record14=JointPairs.Load2((PairStart+lane)*8);
    uint3 edge=uint3(record14&0xffffffu,(record14.x>>24)|((record14.y>>24)<<8));
    uint i=edge.x,j=edge.y;
    if(i>=Count||j>=Count)return;
    float2 a=Out[i],b=Out[j];
    float bulk=max(a.x,b.x);
    if(bulk<.0015)return;
    float4 p=site(i),q=site(j);
    bool roof=(edge.z&4u)!=0;
    float gap=(edge.z&3u)*Step;
    float delta=p.y-q.y+a.x-b.x;
    float supply=delta>0?a.x:b.x;
    float room=delta>0?q.w-b.x:p.w-a.x;
    bool tread=(edge.z&16u)!=0;
    bool across=(edge.z&32u)!=0;
    // A tile lap traps the first dusting. Once the depression fills,
    // a gravity-driven equalisation can cross it, limited by bed capacity.
    float full=smoothstep(.018,.083,bulk);
    float threshold=roof?max(lerp(.48,.29,full)*gap,abs(p.y-q.y)*lerp(.90,.36,full)):(edge.z==9?.105:across?.073:.165)*gap;
    float excess=max(0,abs(delta)-threshold);
    float bridge=smoothstep(.0015,.008+.55*(gap-Step),bulk);
    float packed=smoothstep(.026,.135,Accumulated);
    float bond=min(Accumulated*(tread?.082:roof?lerp(.24,.32,packed):.33),SITE_BOND14(delta>0?i:j));
    float release=min(max(0,supply-max(.0015,bond)),max(0,room));
    float flow=sign(delta)*bridge*min(release,excess*(roof?.32:(across?.48:.39)));
    Out[i]=float2(a.x-flow,a.y);
    Out[j]=float2(b.x+flow,b.y);
    if(TraceSlips){
        float4 transfer=float4(0,0,flow,flow)*(Step*Step);
        SiteAudit[i]-=transfer;SiteAudit[j]+=transfer;
    }
}
