// Shared by the material solver and the conservative receiver matching.
// Keep position, grid velocity and reference centre in metres at full
// precision. Store bounded tensors, bed normal and local (not world) displacement as half.
struct Point14 {
    float4 x,v;
    float4 c0,c1,c2;
    float4 f0,f1,f2;
};
struct Slab14 {
    float4 x,v;
    uint4 a,b,c;
};
RWStructuredBuffer<Slab14> MaterialPoints;
// Per-fragment contact state, kept outside the 80-byte APIC record.
// contact = pending landing+1, list link, substep age, nominal destination+1.
// stats = hits, fracture events, subsequent hits, off-route deposits.
struct Fragment14 {
    uint4 contact,stats;
    float4 ledger; // released height, returned height, impact speed or -(1+landing Y), current height
};
RWStructuredBuffer<Fragment14> Fragments14;
uint2 pair14(float4 a){return f32tof16(a.xy)|(f32tof16(a.zw)<<16);}
float4 unpack14(uint2 v){return float4(f16tof32(v&65535u),f16tof32(v>>16));}
float3 startAt(Point14 p){return float3(p.f0.w,p.f1.w,p.f2.w);}
float3x3 affine(Point14 p){return float3x3(p.c0.xyz,p.c1.xyz,p.c2.xyz);}
float3x3 elastic(Point14 p){return float3x3(p.f0.xyz,p.f1.xyz,p.f2.xyz);}
static const float3x3 UnitM=float3x3(1,0,0,0,1,0,0,0,1);
Point14 unpackSlab14(Slab14 r){
    Point14 p;
    p.x=r.x;p.v=r.v;
    p.c0=unpack14(r.a.xy);p.c1=unpack14(r.a.zw);p.c2=unpack14(r.b.xy);
    // Encode the small departure from the rest frame.
    float4 a=unpack14(r.b.zw),b=unpack14(r.c.xy),c=unpack14(r.c.zw);
    p.f0=float4(a.xyz+UnitM[0],r.x.x+a.w);
    p.f1=float4(b.xyz+UnitM[1],r.x.y+b.w);
    p.f2=float4(c.xyz+UnitM[2],r.x.z+c.w);
    return p;
}
Slab14 packSlab14(Point14 p){
    Slab14 r;
    r.x=p.x;r.v=p.v;float3 offset=startAt(p)-p.x.xyz;
    r.a=uint4(pair14(p.c0),pair14(p.c1));
    r.b=uint4(pair14(p.c2),pair14(float4(p.f0.xyz-UnitM[0],offset.x)));
    r.c=uint4(pair14(float4(p.f1.xyz-UnitM[1],offset.y)),pair14(float4(p.f2.xyz-UnitM[2],offset.z)));
    return r;
}
Point14 fetchPoint14(uint k){return unpackSlab14(MaterialPoints[k]);}
void storePoint14(uint k,Point14 p){MaterialPoints[k]=packSlab14(p);}

// Logical IDs remain column + level*N, then the detached tail at 4*N.
// Only secondary, attached slabs are paged. Forest and arrival kernels
// continue addressing physical records directly, including both twins.
#ifdef JX_SPARSE14
#define FLIGHT_START14 (PointCount)
StructuredBuffer<uint2> LayerRead14;
StructuredBuffer<Slab14> UpperPrev14;
RWStructuredBuffer<Slab14> Upper14;
uint pageLocation14(uint page,uint layer){
    return (page>>2)+(layer-1u);
}
Point14 oldColumn14(uint owner,uint layer){
    Point14 result=(Point14)0;
    if(layer==0u)result=fetchPoint14(owner);
    else{
        uint p=LayerRead14[owner].x;
        [branch]if(layer<=(p&3u))result=unpackSlab14(UpperPrev14[pageLocation14(p,layer)]);
    }
    return result;
}
Point14 readColumn14(uint k){
    Point14 result=(Point14)0;
    if(k<PointCount)result=fetchPoint14(k);
    else if(k>=4u*PointCount)result=fetchPoint14(k-3u*PointCount);
    else{
        uint level=k/max(1u,PointCount);
        uint p=LayerRead14[k-level*PointCount].y;
        [branch]if(level<=(p&3u))result=unpackSlab14(Upper14[pageLocation14(p,level)]);
    }
    return result;
}
void writeColumn14(uint k,Point14 p){
    if(k<PointCount){storePoint14(k,p);return;}
    if(k>=4u*PointCount){storePoint14(k-3u*PointCount,p);return;}
    uint level=k/max(1u,PointCount);
    uint loc=LayerRead14[k-level*PointCount].y;
    // Seed writes exactly the planned levels. Advective writers
    // target an existing occupied layer or the dense base.
    Upper14[pageLocation14(loc,level)]=packSlab14(p);
}
#else
#define FLIGHT_START14 (4u*PointCount)
#define readColumn14 fetchPoint14
#define writeColumn14 storePoint14
#endif
float3x3 rotation14(float3x3 f){
    [unroll]for(int t=0;t<2;t++){
        float3x3 cof=float3x3(cross(f[1],f[2]),cross(f[2],f[0]),cross(f[0],f[1]));
        f=.5*(f+cof/max(.4,determinant(f)));
    }
    return f;
}
// Combine elastic stretches in a common polar frame. Opposed rotations
// must not collapse a singular value. The dominant parcel owns orientation.
Point14 mixParcel14(Point14 a,Point14 b,float amount){
    if(amount>0.){
        if(a.x.w<=0.){a=b;a.x.w=amount;}
        else{
            float share=amount/(amount+a.x.w);
            float3x3 fa=elastic(a),fb=elastic(b);
            float3x3 ra=rotation14(fa),rb=rotation14(fb);
            float3x3 stretch=lerp(mul(transpose(ra),fa),mul(transpose(rb),fb),share);
            float3x3 f=mul(share>.5?rb:ra,stretch);
            a.x.xyz=lerp(a.x.xyz,b.x.xyz,share);
            a.x.w+=amount;
            a.v=lerp(a.v,b.v,share);
            a.c0=lerp(a.c0,b.c0,share);a.c1=lerp(a.c1,b.c1,share);a.c2=lerp(a.c2,b.c2,share);
            a.f0=float4(f[0],lerp(a.f0.w,b.f0.w,share));
            a.f1=float4(f[1],lerp(a.f1.w,b.f1.w,share));
            a.f2=float4(f[2],lerp(a.f2.w,b.f2.w,share));
        }
    }
    return a;
}