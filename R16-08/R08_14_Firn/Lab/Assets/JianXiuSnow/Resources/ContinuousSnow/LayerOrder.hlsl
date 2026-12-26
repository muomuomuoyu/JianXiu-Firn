// Baked witnesses come from the positive-area XZ intersection of two separated source facets.
// IDs refer to the original close-up samples; triangle orientation and solver stocks are immutable.
ByteAddressBuffer LayerPairs;
RWStructuredBuffer<uint> LayerShift;
float LayerBudget, LayerJoin;

[numthreads(128,1,1)]
void ClearLayerShift(uint lane:SV_DispatchThreadID){
    uint row=StartNode+lane;
    if(row>=Count)return;
    uint id=BearingRows.Load(row*48);
    LayerShift[id]=0;
}

float3 unpackWitness(uint bits){
    float2 uv=float2(bits&65535u,bits>>16)*(1./65535.);
    return float3(1.-uv.x-uv.y,uv);
}

float drawnOptical(uint id){
    float2 cover=asfloat(Vertex.Load2(id*32+24));
    return cover.y*(cover.x<0?saturate(-cover.x-1.):1.);
}

[numthreads(128,1,1)]
void MeasureLayerOrder(uint lane:SV_DispatchThreadID){
    uint i=StartNode+lane;
    if(i>=Count)return;
    uint address=i*76u;
    uint3 lower=LayerPairs.Load3(address),upper=LayerPairs.Load3(address+12);
    float3 hL=0,hU=0,eligible=0;
    float confidence=1., minLower=1.e9, maxUpper=0.;
    // Preserve open or weakly supported edges. Adjust only a fully seated, optically thicker inner sheet.
    [unroll]for(uint j=0;j<3;j++){
        uint low=lower[j],high=upper[j];
        float lowDepth=drawnOptical(low),highDepth=drawnOptical(high);
        minLower=min(minLower,lowDepth);maxUpper=max(maxUpper,highDepth);
        float gate=min(asfloat(ModifiedVertices.Load(low*4)),asfloat(ModifiedVertices.Load(high*4)));
        if(gate<1.)return;
        hL[j]=asfloat(Vertex.Load(low*32+4));hU[j]=asfloat(Vertex.Load(high*32+4));
        float lowest=asfloat(Samples.Load(low*120+4)),clearance=asfloat(Samples.Load(low*120+92));
        eligible[j]=(clearance>0 && clearance<1.2 && hL[j]-lowest>clearance+LayerBudget)?1.:0.;
        confidence=min(confidence,saturate((min(lowDepth,highDepth)-LayerJoin)/LayerBudget));
    }
    confidence*=saturate((minLower-maxUpper)/LayerBudget);
    if(confidence<=0||!any(eligible))return;
    // Relative heights avoid world-origin cancellation at sub-millimetre distances.
    float ref=hL.x;hL-=ref;hU-=ref;
    float down=0,ordered=0;
    uint witnesses=LayerPairs.Load(address+24);
    for(uint w=0;w<witnesses;w++){
        uint2 stored=LayerPairs.Load2(address+28+w*8);
        float3 l=unpackWitness(stored.x),u=unpackWitness(stored.y);
        float difference=dot(hL,l)-dot(hU,u);
        float allowed=dot(l,eligible);
        if(allowed>0) down=max(down,difference/allowed);
        ordered=max(ordered,-difference);
    }
    float request=min(LayerBudget,down)*saturate(ordered/LayerBudget)*confidence;
    // A much deeper inversion is ambiguous; a grain-scale allowance cannot close it.
    request*=1.-smoothstep(LayerBudget,2.*LayerBudget,down);
    if(request<=0)return;
    [unroll]for(uint k=0;k<3;k++)if(eligible[k]>0)InterlockedMax(LayerShift[lower[k]],asuint(request));
}

[numthreads(128,1,1)]
void ApplyLayerOrder(uint lane:SV_DispatchThreadID){
    uint row=StartNode+lane;
    if(row>=Count)return;
    uint id=BearingRows.Load(row*48);
    float delta=asfloat(LayerShift[id]);if(delta<=0)return;
    uint dst=id*32;
    float y=asfloat(Vertex.Load(dst+4)),floor=asfloat(Samples.Load(id*120+4));
    float newY=max(floor,y-delta),rise=newY-floor;
    float normalY=asfloat(Samples.Load(id*120+20));
    float optical=max(0.,drawnOptical(id)-(y-newY)*saturate(normalY));
    Vertex.Store(dst+4,asuint(newY));
    Vertex.Store2(dst+24,asuint(float2(-1.-saturate(optical/max(1.e-7,rise)),rise)));
}
