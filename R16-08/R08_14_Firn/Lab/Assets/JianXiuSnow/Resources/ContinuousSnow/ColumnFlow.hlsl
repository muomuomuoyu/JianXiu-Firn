// Same cylinder dipole, convected vortices and simultaneous wall constraints as ColumnWind.Sample.
// Rainfall and transport read this one immutable free-surface solution throughout a physics tick.
StructuredBuffer<uint2> WindRows;     // receiver row, offset into the packed candidate bins
StructuredBuffer<uint> WindBins;      // count, followed by indices into WindShape
StructuredBuffer<float4> WindShape;   // (x,z,bottom,radius), (top,centre residual x,z,unused)
StructuredBuffer<float4> WindWake;    // four (streamwise,crosswise,circulation,unused) vortices per body
RWStructuredBuffer<float2> ResolvedAir;
uint WindRowsCount;

void columnSite(uint encoded,float2 p,float y,out float2 radial,out float r2,out float cover,out bool inside){
    uint id=encoded&0x3fffffffu;
    float4 a=WindShape[2*id],b=WindShape[2*id+1];
    radial=((p-a.xy)-b.yz)/a.w;r2=dot(radial,radial);
    cover=saturate(1+min(y-a.z,b.x-y)/a.w);
    inside=(encoded&0xc0000000u)!=0 ? ((encoded&0x80000000u)!=0) : r2<=1;
}
float wallWeight(float r2,float mask){
    float t=saturate(2*(sqrt(r2)-1)),strength=mask*(1-t*t*(3-2*t));
    return strength/max(1e-6,1-strength);
}
float2 disturbance(uint id,float2 radial,float rr,float mask,float speed,float2 along,float2 across){
    float a=dot(radial,along),t=dot(radial,across),inv=1/rr;
    float2 change=float2(t*t-a*a,-2*a*t)*inv*inv;
    if(a>.75){
        float gate=saturate((rr-1)*1.15)*saturate((a-.75)*1.6);
        float2 wake=float2(-1.12/(1+.22*(a-1.55)*(a-1.55)+1.95*t*t),0);
        [unroll]for(int k=0;k<4;k++){
            float3 v=WindWake[4*id+k].xyz;
            float2 delta=float2(a,t)-v.xy;
            float q=dot(delta,delta),omega=v.z/((.31+q)*(1+.34*q));
            wake+=float2(-delta.y,delta.x)*omega;
        }
        change+=gate*wake;
    }
    return (mask*speed*saturate((64-rr)/28))*(along*change.x+across*change.y);
}
float2 columnVelocity(uint span,float2 p,float y){
    float speed=length(Wind);
    if(speed<1e-8)return Wind;
    uint count=WindBins[span++];
    float2 along=Wind/speed,across=float2(-along.y,along.x);
    if(count==1){
        uint entry=WindBins[span];
        float2 r;float rr,mask;bool inside;
        columnSite(entry,p,y,r,rr,mask,inside);
        if(mask<=0||rr>=64)return Wind;
        if(inside)return (1-mask)*Wind;
        return Wind+disturbance(entry&0x3fffffffu,r,rr,mask,speed,along,across);
    }
    float occupancy=0,best=0;
    float2 normalAxis=float2(1,0);
    // Rotate the 2 x 2 normal equations into the strongest wall's frame before
    // summing. In world axes a 1e6 wall weight can erase the free tangent in float32.
    [loop]for(uint j=0;j<count;j++){
        float2 r;float rr,mask;bool inside;
        columnSite(WindBins[span+j],p,y,r,rr,mask,inside);
        if(mask<=0||rr>=64)continue;
        if(inside){
            if(mask>=1)return 0;
            occupancy=max(occupancy,mask);
        }else if(rr<2.25){
            float w=wallWeight(rr,mask);
            if(w>best){best=w;normalAxis=normalize(r);}
        }
    }
    float2 tangent=float2(-normalAxis.y,normalAxis.x);
    float2 flow=Wind,rhs=0;
    float xx=1,xz=0,zz=1;
    uint active=0;
    [loop]for(uint k=0;k<count;k++){
        uint entry=WindBins[span+k];
        float2 r;float rr,mask;bool inside;
        columnSite(entry,p,y,r,rr,mask,inside);
        if(mask<=0||rr>=64||inside)continue;
        active++;
        float2 delta=disturbance(entry&0x3fffffffu,r,rr,mask,speed,along,across);
        flow+=delta;
        if(rr<2.25){
            float2 n=normalize(r),slope=float2(dot(n,normalAxis),dot(n,tangent));
            float weight=wallWeight(rr,mask);
            xx+=weight*slope.x*slope.x;xz+=weight*slope.x*slope.y;zz+=weight*slope.y*slope.y;
            rhs+=(weight*dot(Wind+delta,n))*slope;
        }
    }
    if(active>1&&best>0){
        rhs+=float2(dot(flow,normalAxis),dot(flow,tangent));
        float det=xx*zz-xz*xz;
        flow=(zz*rhs.x-xz*rhs.y)/det*normalAxis+(xx*rhs.y-xz*rhs.x)/det*tangent;
    }
    return (1-occupancy)*flow;
}

[numthreads(256,1,1)]
void ResolveColumnWind(uint slot:SV_DispatchThreadID){
    if(slot>=WindRowsCount)return;
    uint2 row=WindRows[slot];
    float3 p=bedSite14(row.x).xyz;
    ResolvedAir[slot]=columnVelocity(row.y,p.xz,p.y+Prev[row.x].x+.5*Step);
}
