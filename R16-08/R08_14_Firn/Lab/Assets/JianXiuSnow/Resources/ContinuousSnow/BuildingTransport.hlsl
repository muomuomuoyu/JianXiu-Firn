// The volume law is shared with the R16 polygon experiment. Each face request
// is divided by its control area here: distances in mm, flux in mm per tick.
// Inventory, bed offsets and saved deviations are in metres.
#include "../../../R16/SubcellStockMath.hlsl"
#include "LeafRank14.hlsl"
StructuredBuffer<uint> LeafIndex,GroupOwner;
StructuredBuffer<float4> FloorOffsets,Deviation;
RWStructuredBuffer<float4> DetailOut;
#ifdef JX_CAPTURE_LEAVES
RWStructuredBuffer<float4> HistoryOut;
#endif
StructuredBuffer<float2> Published;
uint GroupCount;
uint PairedOwners14;
uint parentIndex14(uint g){
    if(PairedOwners14==0u)return GroupOwner[g];
    uint start=(g>>8u)*129u;
    uint pair=GroupOwner[start+1u+((g&255u)>>1u)];
    return GroupOwner[start]+((pair>>((g&1u)*16u))&65535u);
}
RWStructuredBuffer<float4> RequestOut;
StructuredBuffer<float4> Requests;

float2 facing(float4 v,uint k){
    if(k==0)return v.yw;
    if(k==1)return v.xz;
    if(k==2)return v.zw;
    return v.xy;
}
float paired(float a,float b,float drop,float pitch,float wind){
    return scRequest(a*1000,b*1000,1,1,drop*1000,0,pitch*1000,1,wind)*.001;
}
float edgeRequest(uint i,uint j,uint k,float a,float b,float drop,float wind,bool riser){
    float request=paired(a,b,drop,Step,wind);
    if(GroupCount!=0u){
        uint row=JX_LEAF_AT14(LeafIndex,i),other=JX_LEAF_AT14(LeafIndex,j);
        [branch]if(row!=0u&&other!=0u){
            // Two half faces share one parent edge. Reversing the traversal
            // keeps the pairing and flips both gravity and wind.
            float2 left=max(0,a+facing(Deviation[row-1],k));
            float2 right=max(0,b+facing(Deviation[other-1],k^1u));
            float2 floorDelta=drop+(facing(FloorOffsets[row-1],k)-facing(FloorOffsets[other-1],k^1u));
            float sub=paired(left.x,right.x,floorDelta.x,.5*Step,wind)
                     +paired(left.y,right.y,floorDelta.y,.5*Step,wind);
            // Each fine control area represents 1/4 of its parent.
            request=lerp(request,.25*sub,.60);
        }
    }
    if(riser && request*drop<0){
        float low=drop>0?b:a;
        request*=scSmooth(abs(drop),abs(drop)+.25*Step,low);
    }
    return request;
}
[numthreads(256,1,1)]
void ResolveLimits(uint i:SV_DispatchThreadID){
    if(i>=Count)return;
    float d=Prev[i].x;
    int4 links=bedLinks14(i);
    // Prefetch all four depths together. An empty neighbourhood requests zero
    // in both directions. Keep its outgoing scaler at scOutScale(...,0)==1.
    float4 adj=float4(Prev[max(0,links.x)].x,Prev[max(0,links.y)].x,
                      Prev[max(0,links.z)].x,Prev[max(0,links.w)].x);
    adj*=float4(links>=0);
    [branch]if(d==0 && !any(adj>0)){
        RequestOut[i]=float4(0,0,1,0);return;
    }
    float4 p=site(i);
    uint flags=bedFlags14(i);
    float2 flow=velocity(bedColumn14(bedOffset14(i)));
    float bonded=min(Accumulated*.33,SITE_BOND14(i));
    float4 demand=0;
    float shed=0;
    [loop]for(uint k=0;k<4;k++){
        int j=links[k];
        if(j<0){
            if((flags&(256u<<k))==0)shed+=releasedLipDepth(d,bonded,flags,Step);
            continue;
        }
        float other=adj[k];
        if(max(d,other)<=0)continue;
        float2 mid=(flow+velocity(bedColumn14(bedOffset14(j))))*.5;
        float along=k==0?mid.x:k==1?-mid.x:k==2?mid.y:-mid.y;
        float q=edgeRequest(i,j,k,d,other,p.y-site(j).y,along,(flags&(4096u<<k))!=0);
        demand=withNeighbour(demand,k,q);
    }
    float give=dot(max(0,demand),float4(1,1,1,1));
    float take=dot(max(0,-demand),float4(1,1,1,1));
    // Reserve the exact lip packets first. The same allocation applies to
    // all neighbours, including neighbours outside the active camera.
    // Store one orientation for every edge. Both endpoints read the exact
    // same request and opposite signs. An empty receiver with no inflow
    // explicitly marks itself idle for the deposition pass.
    float accept=(d==0&&take==0)?0:scInScale(d,1,p.w,take);
    RequestOut[i]=float4(demand.x,demand.z,scOutScale(d,1,bonded+shed,give),accept);
}
[numthreads(128,1,1)]
void ClearLeaves(uint group:SV_DispatchThreadID){
    if(group<GroupCount){
        DetailOut[group]=0;
#ifdef JX_CAPTURE_LEAVES
        HistoryOut[group]=0;
#endif
    }
}
float4 centerLimited(float4 h,float mean,float cap){
    // Project the four deviations back onto the parent inventory. A common
    // scale enforces both bounds without relocating the centre of mass vertically.
    float4 r=h-dot(h,float4(.25,.25,.25,.25));
    float lo=min(min(r.x,r.y),min(r.z,r.w)),hi=max(max(r.x,r.y),max(r.z,r.w));
    float scale=min(1,min(mean/max(1e-10,-lo),max(0,cap-mean)/max(1e-10,hi)));
    return r*scale;
}
[numthreads(128,1,1)]
void Refine(uint g:SV_DispatchThreadID){
    if(g>=GroupCount)return;
    uint i=parentIndex14(g);
#ifdef JX_CAPTURE_LEAVES
    HistoryOut[g]=DetailOut[g];
#endif
    float2 states=Published[i];
    float mean=states.x,previous=states.y;
    if(mean<=0){DetailOut[g]=0;return;}
    float cap=site(i).w;
    float4 y=FloorOffsets[g];
    float2 flow=velocity(bedColumn14(bedOffset14(i)));
    // Removal draws from existing stock proportionally. Partition only the
    // net gain. No child has a separate precipitation or landing input.
    float4 h=max(0,previous+DetailOut[g])*min(1,mean/max(previous,1.e-10));
    float pitch=Step*.5;
    float4 dx=(y.yyww-y.xxzz)/pitch;
    float4 dz=(y.zwzw-y.xyxy)/pitch;
    float4 weight=clamp(1+dx*flow.x+dz*flow.y,.1,3);
    h+=max(0,mean-previous)*weight/dot(weight,float4(.25,.25,.25,.25));
    h=mean+centerLimited(h,mean,cap);
    // Four internal edges 01, 02, 13, 23. Limit all donors and receivers
    // from a single snapshot, then commit each accepted transfer exactly once.
    float4 q=float4(paired(h.x,h.y,y.x-y.y,pitch,flow.x),
                    paired(h.x,h.z,y.x-y.z,pitch,flow.y),
                    paired(h.y,h.w,y.y-y.w,pitch,flow.y),
                    paired(h.z,h.w,y.z-y.w,pitch,flow.x));
    float4 f=float4(q.x,-q.x,-q.y,-q.z);
    float4 s=float4(q.y,q.z,q.w,-q.w);
    float4 incoming=max(-f,0)+max(-s,0),outgoing=max(f,0)+max(s,0);
    float bond=min(Accumulated*.33,SITE_BOND14(i));
    float4 give=saturate(max(0,h-bond)/max(1.e-12,outgoing));
    float4 take=saturate(max(0,cap-h)/max(1.e-12,incoming));
    float u=scAcceptedEdge(q.x,give.x,take.x,give.y,take.y);
    float v=scAcceptedEdge(q.y,give.x,take.x,give.z,take.z);
    float w=scAcceptedEdge(q.z,give.y,take.y,give.w,take.w);
    float t=scAcceptedEdge(q.w,give.z,take.z,give.w,take.w);
    DetailOut[g]=centerLimited(h+float4(-u-v,u-w,v-t,w+t),mean,cap);
}
