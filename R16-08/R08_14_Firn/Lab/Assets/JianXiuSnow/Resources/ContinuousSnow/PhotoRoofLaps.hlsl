// Matched low overlaps carry four genuine reciprocal stock neighbours. Wetting
// the higher sill on BOTH sides is required before a continuous free surface forms.
float2 lapSurface(uint id, float3 p){
    uint4 packed=Samples.Load4(id*120+96);
    float strength=float(packed.x>>24)/255.;
    if(strength<=0)return float2(0,0);
    float sill=float(packed.y>>24)*.0001;
    uint4 nodes=packed&0xffffffu;
    float4 y=0,h=0;float3 p0=asfloat(Bed.Load3(nodes.x*44));
    float3 p1=asfloat(Bed.Load3(nodes.w*44));
    float2 f=saturate((p.xz-p0.xz)/max(float2(.00001,.00001),p1.xz-p0.xz));
    [unroll]for(uint j=0;j<4;j++){
        y[j]=asfloat(Bed.Load(nodes[j]*44+4));
        float2 s=Stock[nodes[j]];h[j]=max(0,lerp(s.y,s.x,Blend));
    }
    float wet=min(min(h.x,h.y),min(h.z,h.w));
    uint2 witnesses=Samples.Load2(id*120+112);
    float2 a=Stock[witnesses.x],b=Stock[witnesses.y];
    wet=min(wet,min(lerp(a.y,a.x,Blend),lerp(b.y,b.x,Blend)));
    float joined=strength*smoothstep(sill+.001,2*sill+.004,wet);
    float4 w=float4((1-f.x)*(1-f.y),f.x*(1-f.y),(1-f.x)*f.y,f.x*f.y);
    if((packed.z>>24)>=2u){
        // Remove the cell's own tilt before comparing buried relief. On a
        // uniformly sloping plane the downhill snow need not clear the solid
        // elevation of its uphill neighbour for a connected layer to exist.
        float uncoveredRelief=max(0,p.y-dot(w,y));
        joined=strength*smoothstep(.018,.045,wet-uncoveredRelief);
    }
    return float2(joined,max(0,dot(w,y+h)-p.y));
}
float lapTop(uint id,float3 p,float ordinaryY,float localRoom){
    float2 sharedTop=lapSurface(id,p);
    if(sharedTop.x<=0)return ordinaryY;
    uint2 upper=Samples.Load2(id*120+104)>>24;
    // Behind the top tile the coincident underside is sub-visible. An independently
    // traced next ceiling prevents lifting this overlap through another object.
    // For a proved lap the receiver graph and the continuous original surface
    // supply a wide bearing. The separate narrow-edge estimate in ordinaryY
    // still handles unfunded or unsupported points. Use actual overhead here.
    float ceiling=(upper.x&1u)!=0 ? float(upper.y)*.005 : asfloat(Samples.Load(id*120+92));
    float inset=(upper.x&1u)!=0 ? .0008 : 0;
    float h=min(ceiling,max(0,sharedTop.y-inset));
    return lerp(ordinaryY,p.y+h,sharedTop.x);
}

float3 sharedSnowNormal(uint id,float3 p,float drawY,float3 localNormal){
    uint4 packed=Samples.Load4(id*120+96);
    if((packed.x>>24)==0)return localNormal;
    uint4 nodes=packed&0xffffffu;
    float3 lo=asfloat(Bed.Load3(nodes.x*44)),hi=asfloat(Bed.Load3(nodes.w*44));
    float2 span=max(float2(.00001,.00001),hi.xz-lo.xz);
    float2 f=saturate((p.xz-lo.xz)/span);
    float4 level=0,depth=0;
    [unroll]for(uint j=0;j<4;j++){
        float2 h=Stock[nodes[j]];
        depth[j]=max(0,lerp(h.y,h.x,Blend));
        level[j]=asfloat(Bed.Load(nodes[j]*44+4))+depth[j];
    }
    float wet=min(min(depth.x,depth.y),min(depth.z,depth.w));
    float top=lerp(lerp(level.x,level.y,f.x),lerp(level.z,level.w,f.x),f.y);
    // A submerged wrinkle shares the physical free-surface tangent across
    // both sides of the seam. A hanging lip keeps its actual local normal.
    float agreement=1-smoothstep(.001,.006+.045*wet,abs(drawY-top));
    float weight=agreement*smoothstep(.016,.040,wet)*float(packed.x>>24)/255.;
    float dx=lerp(level.y-level.x,level.w-level.z,f.y)/span.x;
    float dz=lerp(level.z-level.x,level.w-level.y,f.x)/span.y;
    return normalize(lerp(localNormal,normalize(float3(-dx,1,-dz)),weight));
}
