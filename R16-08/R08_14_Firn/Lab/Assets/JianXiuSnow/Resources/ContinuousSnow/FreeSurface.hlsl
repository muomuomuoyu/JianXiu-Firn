// Upper surface shared by already-supported source charts in world metres.
// Receiver IDs and fitted curvature are baked; weather mass and burial are live.
bool hasFreeSurface(uint id) { return (Samples.Load(id*120+104)&0x80000000u)!=0; }
struct FreeCap { float top,blend; float3 normal; };
FreeCap freeCap(uint id,float3 p,float originalY,float ownDepth) {
    uint address=id*120;
    uint4 pack=Samples.Load4(address+96),nodes=pack&0xffffffu;
    uint2 params=Samples.Load2(address+112);
    float3 w=float3(float((pack.x>>24)-1u)/254.,float(pack.y>>24)/255.,float((pack.z>>24)&127)/127.);
    float4 weights=float4(w,max(0,1-dot(w,float3(1,1,1))));weights/=dot(weights,float4(1,1,1,1));
    float4 depth;
    [unroll] for(uint k=0;k<4;k++){
        float2 value=Stock[nodes[k]];
        depth[k]=max(0,lerp(value.y,value.x,Blend));
    }
    float h=dot(weights,depth);
    float relief=f16tof32(params.x&65535),run=max(0,f16tof32(params.x>>16));
    uint margin=params.x>>16;
    bool hasMargin=(margin&0x8000u)!=0;
    if(hasMargin)run=float(margin&255u)*.001;
    float room=f16tof32(params.y>>16);
    float2 slope=float2(params.y&255,(params.y>>8)&255)*(8./255.)-4.;
    float angle=float((pack.w>>24)&127u)*(6.2831853/127.);
    float2 inward=float2(cos(angle),sin(angle));
    float depthScale=smoothstep(.004,.040,h);
    bool chart=(pack.w&0x80000000u)!=0;
    float thickness=max(0,h+clamp(relief,-.95*h,.95*h)*depthScale);
    if(chart){
        float4 freeHeight;
        [unroll] for(uint c=0;c<4;c++)freeHeight[c]=depth[c]+asfloat(Bed.Load(nodes[c]*44+4));
        float2 uv=saturate(float2(weights.y+weights.w,weights.z+weights.w));
        float pitch=max(.06,3*StockStep);
        // Bicubic Hermite with shared substrate tangents. Actual snow heights
        // remain the four endpoints. This removes visible bands caused by a
        // different geometric normal on each side of a bilinear lattice line.
        float2 e=uv*uv*(3-2*uv),derivative=6*uv*(1-uv);
        float4 sw=float4((1-e.x)*(1-e.y),e.x*(1-e.y),(1-e.x)*e.y,e.x*e.y);
        float2 tangent=slope;
        float2 secant=float2(lerp(freeHeight.y-freeHeight.x,freeHeight.w-freeHeight.z,e.y),
                             lerp(freeHeight.z-freeHeight.x,freeHeight.w-freeHeight.y,e.x))/pitch;
        // Limit steep corrective tangents to the range supported by this pack.
        // The area of a triangle stays tied to its own receivers and true lip.
        tangent=sign(secant)*min(max(0,tangent*sign(secant)),2*abs(secant));
        float level=dot(sw,freeHeight-p.y)+pitch*dot(uv-e,tangent);
        thickness=lerp(h,max(0,level),depthScale);
        slope=lerp(tangent,secant,derivative);
    }
    float width=max(.004,.92*thickness),t=saturate(run/width);
    float shoulder=t*sqrt(3-2*t);
    float cap=min(room,thickness*shoulder);
    FreeCap o;
    o.top=p.y+cap;
    // A donor from across a dry edge cannot fund snow on an empty receiver.
    // Thin deposits stay on their exact substrate; only a thick pack adopts the common top.
    o.blend=smoothstep(.005,.030,min(ownDepth,h));
    if(chart && relief>0)o.blend*=smoothstep(relief+.001,relief+.006,min(ownDepth,h));
    if(hasMargin){
        // A broad fitted top must meet the contact solver continuously on
        // small carved shoulders. Bound both lateral and vertical transition.
        float distanceToSeam=float((margin>>8)&127u)*.002;
        float width=max(.021,1.9*max(abs(o.top-originalY),.5*thickness));
        o.blend*=smoothstep(0,width,distanceToSeam);
    }
    float grade=t<1?3*(1-t)/max(.01,sqrt(3-2*t))*(thickness/width):0;
    // Smooth a broad top independently of how a substrate triangle was split.
    // A near-horizontal dry margin falls back to its genuine source normal.
    slope+=inward*grade;
    o.normal=normalize(float3(-slope.x,1,-slope.y));
    return o;
}
