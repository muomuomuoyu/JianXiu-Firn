#ifndef JX_FACADE_FILM
#define JX_FACADE_FILM
// Spatial variations represent plaster/stone/wood contact texture at fixed physical scales.
// All terms modulate a physically supplied deposit. Dry or unreachable sites stay empty.
uint wallHash(int3 cell){
    uint h=asuint(cell.x)*0x8da6b343u ^ asuint(cell.y)*0xd8163841u ^ asuint(cell.z)*0xcb1ab31fu;
    h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;return h^(h>>16);
}
float wallValue(float3 p){
    int3 q=int3(floor(p));float3 t=frac(p);t=t*t*(3.-2.*t);
    float2 yz[2];
    [unroll]for(int z=0;z<2;z++)[unroll]for(int y=0;y<2;y++){
        int3 a=q+int3(0,y,z);
        yz[z][y]=lerp(float(wallHash(a)>>8),float(wallHash(a+int3(1,0,0))>>8),t.x)*(1./16777216.);
    }
    return lerp(lerp(yz[0].x,yz[0].y,t.y),lerp(yz[1].x,yz[1].y,t.y),t.z);
}
// Estimate the subgrid topography of an unscanned contact surface in metres.
float2 wallPlane(float3 p,float3 n){
    float3 side=cross(float3(0,1,0),n);
    float3 tangent=dot(side,side)>1.e-8 ? normalize(side) : float3(1,0,0);
    float depth=dot(p,n);
    return float2(dot(p,tangent),dot(p,cross(n,tangent)))+depth*float2(.389,-.287);
}
// A subgrid surface is represented by compact positive relief elements. Their
// signed derivatives are dimensionless local slopes, defined in the tangent
// frame whose vertical axis is the projection of gravity. Centres, tilt and
// size vary independently. The estimate is used when actual relief is missing.
float2 wallReliefGradient(float2 uv,float spacing,int seed,float width,float footprint){
    float filter=1-smoothstep(.12,.60,footprint/spacing);
    if(filter<=0)return 0;
    float2 q=uv/spacing;
    // Jitter local scatter density continuously. The hashed cells still have
    // finite support; no large-scale repeating lattice sets the snow pattern.
    float2 jitter=float2(wallValue(float3(q*.39,seed)),wallValue(float3(q*.33,seed+59)));
    q+=.74*(jitter-.5);
    int2 base=int2(floor(q));
    float2 slope=0;
    [unroll]for(int j=-1;j<=1;++j)[unroll]for(int i=-1;i<=1;++i){
        int2 cell=base+int2(i,j);
        uint h=wallHash(int3(cell,seed)),k=wallHash(int3(cell,seed+37));
        float2 centre=float2(cell)+float2((h&65535u)+.5,(h>>16)+.5)/65536.;
        float turn=(float(k&255u)/255.-.5)*.70;
        float2 axis=float2(rsqrt(1+turn*turn),0);axis.y=turn*axis.x;
        float2 up=float2(-axis.y,axis.x);
        float a=(.49+.39*float((k>>8)&255u)/255.);
        float b=(.20+.26*float((k>>16)&255u)/255.)*width;
        float2 delta=q-centre;
        float2 r=float2(dot(delta,axis)/a,dot(delta,up)/b);
        float t=saturate(1-dot(r,r));
        float amp=(.06+.12*float(k>>24)/255.);
        slope+=4*amp*t*(r.x/a*axis+r.y/b*up);
    }
    return slope*filter;
}
// The cone integral is dimensionless incident volume per unit receiver area.
// Stock is the normal-equivalent layer thickness. Capture cannot exceed input.
float wallAdvance(float old,float3 n,float rough,float flux,float shear,float dt){
    flux=max(flux,0);
    if(n.y>.7)return min(.4,old+flux);
    float sites=rough*rough;
    float capture=.0015+.043*sites;
    float capacity=.00008+.00285*sites;
    // Cohesion depends on the existing finish. Wind can detach grains only
    // where the near-horizontal air path is open. A dry interval still erodes.
    // Keep the existing finish response per metre of excess air travel.
    float erosion=(.001+.009*(1-rough))*(shear/3.5);
    // Integrate simultaneous finite-capacity capture and loss exactly for
    // constant forcing over this time slice; repeated half steps agree.
    float deposit=flux*capture/capacity;
    float loss=max(dt,0)*erosion;
    float rate=deposit+loss;
    float integrated=rate<.001 ? 1-rate*.5+rate*rate/6. : (1-exp(-rate))/max(rate,.001);
    return old+(capacity*deposit-rate*old)*integrated;

}
// A continuous random field with approximately normal marginal distribution.
// Normalizing the interpolation weights prevents loss of contrast between cells.
float wallGaussianNode(int2 ij,int seed){
    uint h=wallHash(int3(ij,seed));
    uint h2=wallHash(int3(ij,seed+719));
    float u=(float((h>>8))+.5)*(1./16777216.);
    float a=(float((h2>>8))+.5)*(6.2831853/16777216.);
    return sqrt(-2*log(max(u,1.e-8)))*cos(a);
}
// Surface value and its slope on the same triangular lattice. Resolve the
// derivative analytically so glints and shadows are attached to each cluster.
float3 wallGaussianGradient(float2 p,int seed){
    const float skew=.36602540378, unskew=.2113248654;
    int2 cell=int2(floor(p+(p.x+p.y)*skew));
    float2 r0=p-(float2(cell)-(cell.x+cell.y)*unskew);
    int2 offset=r0.x>r0.y?int2(1,0):int2(0,1);
    float2 r1=r0-float2(offset)+unskew, r2=r0-1+2*unskew;
    float3 r=max(0,.5-float3(dot(r0,r0),dot(r1,r1),dot(r2,r2)));
    float3 w=r*r;
    float3 g=float3(wallGaussianNode(cell,seed),wallGaussianNode(cell+offset,seed),
                    wallGaussianNode(cell+1,seed));
    float inv=rsqrt(max(1e-8,dot(w,w)));
    float3 unit=w*inv;
    float value=dot(unit,g);
    float3 coefficients=-4*r*(g-unit*value)*inv;
    return float3(value,coefficients.x*r0+coefficients.y*r1+coefficients.z*r2);
}
float wallGaussian(float2 p,int seed){return wallGaussianGradient(p,seed).x;}
// Bounded approximation to the inverse normal CDF. Each deposited aggregate
// obscures part of the substrate. The unresolved part contributes its area.
float wallNormalQuantile(float probability){
    float x=clamp(2*probability-1,-.999999,.999999);
    float l=log(1-x*x);
    float t=4.33074675+.5*l;
    return sign(x)*1.41421356*sqrt(max(0,sqrt(max(0,t*t-l/.147))-t));
}
float wallNormalCDF(float z){
    return 1/(1+exp(-clamp(z*(1.5976+.070566*z*z),-18.,18.)));
}
float wallAggregateArea(float2 uv,float area,float footprint,float aspect,out float2 snowSlope){
    snowSlope=0;
    if(area<1.e-6 || area>.999999)return area;
    // Physical decorrelation lengths of clusters, fragments and micrograins.
    float3 frequency=float3(59.,162.,790.);
    // Isotropic square-pixel approximation. A smooth low-pass fitted against
    // pixel-area integration avoids the abrupt disappearance of entire bands.
    float3 span=frequency*max(footprint,0.);
    float3 resolved=exp(-.42*span*span);
    float3 w=float3(.64,.44,.57)*resolved;
    if(dot(w,w)<.00001)return area;
    float total=0;
    float2 metricGradient=0;
    if(w.x>.0009){
        float2 stretch=float2(1/aspect,aspect)*frequency.x;
        float3 g=wallGaussianGradient(uv*stretch,807);
        total+=w.x*g.x;
        metricGradient+=w.x*g.yz*stretch;
    }
    if(w.y>.0009){
        float2 rot=float2(.8*uv.x+.6*uv.y,-.6*uv.x+.8*uv.y);
        float3 g=wallGaussianGradient(rot*frequency.y,911);
        total+=w.y*g.x;
        metricGradient+=w.y*frequency.y*float2(.8*g.y-.6*g.z,.6*g.y+.8*g.z);
    }
    if(w.z>.0009){
        float3 g=wallGaussianGradient((uv.yx+float2(.47,-.31))*frequency.z,523);
        total+=w.z*g.x;
        metricGradient+=w.z*frequency.z*g.zy;
    }
    float unresolved=sqrt(max(.035,1-dot(w,w)));
    float score=total+wallNormalQuantile(area);
    float fraction=wallNormalCDF(score/unresolved);
    // A smooth truncated-height profile gives a rounded grain shoulder.
    // Only the air-facing part of that profile contributes to its normal.
    snowSlope=metricGradient*smoothstep(-.55,.60,score);
    return fraction;
}
// The thin film sits one known normal offset in front of its opaque support.
// A sampled normal must belong to a compatible face at that support depth.
float3 wallContactNormal(float3 geom,float3 candidate,float planeDistance,float h,float footprint){
    float lift=min(h,.004)+.00022;
    float tolerance=.00028+min(.0007,.1*max(0,footprint));
    float distanceWeight=1-smoothstep(tolerance,2*tolerance,abs(planeDistance-lift));
    float facing=smoothstep(.43,.68,dot(geom,candidate));
    return normalize(geom+(candidate-geom)*(distanceWeight*facing));
}
float3 wallLitNormal(float3 geom,float3 contact,float h){
    float influence=.68*exp(-max(0,h)*750.);
    return normalize(geom+(contact-geom)*influence);
}
// Normal-equivalent stock arrives from the weather solver. Optical coverage
// and its local shading sample the same receiver and metric grain field.
float4 wallDeposit(float3 p,float3 n,float3 contact,float h,float footprint,float rough){
    if(h<=0)return float4(n,0);
    rough=saturate(rough);
    p-=n*(min(h,.004)+.00022);
    float2 uv=wallPlane(p,n);
    float2 coarse=wallReliefGradient(uv,1.12,993,0.55,footprint);
    float2 fractured=wallReliefGradient(uv,.235,431,0.72,footprint);
    float2 grit=wallReliefGradient(uv,.052,251,1.04,footprint);
    float2 predicted=.34*coarse+.42*fractured+.24*grit;
    float3 delta=contact-n;
    float measured=smoothstep(.04,.38,length(delta));
    float2 relief=rough*predicted;
    float3 lateral=cross(float3(0,1,0),n);
    float3 t=dot(lateral,lateral)>1e-8?normalize(lateral):float3(1,0,0);
    float3 vertical=cross(n,t);
    float rise=relief.y;
    // Variation in resolved asperity density is a material property. It
    // changes both the probability of small attached clusters and their gaps.
    float2 macro=uv*float2(0.68,1.54);
    float2 jitter=float2(wallValue(float3(macro*.76,78)),wallValue(float3(macro*.65,269)));
    macro+=1.3*(jitter-.5);
    float2 turned=float2(.91*macro.x+.415*macro.y,-.415*macro.x+.91*macro.y);
    float corr=.79*wallGaussian(macro,239)+.61*wallGaussian(turned*1.47,547);
    float density=rough*clamp(corr,-2.5,2.5)*1.33;
    float retained=exp2(clamp(6.0*rise+density+4.*delta.y,-3.8,3.2));
    // Powder on a steep face collects mostly on upward-facing asperities.
    float ledge=smoothstep(.02,.65,max(0,contact.y)+max(0,rise)*.58);
    // Sparse crystals cannot form an opaque film on polished vertical
    // faces. Keep the footholds where the actual relief faces upward.
    float pinning=lerp(.007+.035*rough*rough,1.,ledge*ledge);
    pinning*=lerp(.52,1.,smoothstep(.002,.016,h));
    pinning=lerp(pinning,1.,ledge*ledge*ledge);
    float optical=254.*h*retained*pinning;
    float expected=1-exp(-optical);
    // Aggregates resting on rough, near-vertical surfaces tend to follow
    // the horizontal contact ledges. Keep the grains isotropic on a finish
    // with negligible relief and preserve projected aggregate area.
    float aspect=1+0.98*rough*(1-abs(n.y));
    float2 aggregateSlope;
    float area=wallAggregateArea(uv,expected,footprint,aspect,aggregateSlope);
    float normalInfluence=(1-measured)*.68*exp(-h*750.);
    float3 lit=normalize(wallLitNormal(n,contact,h)+normalInfluence*(t*relief.x+vertical*relief.y));
    // The height scale shrinks with scarce material and represents a fraction
    // of local snow volume divided by covered area. Cap the local gradient
    // continuously to approximate unresolved porous-grain contact.
    float heightScale=min(.0008,.27*h/max(.12,expected));
    float2 grad=aggregateSlope*heightScale;
    grad*=rsqrt(1+dot(grad,grad)/(.65*.65));
    lit=normalize(lit-grad.x*t-grad.y*vertical);
    return float4(lit,saturate(area));
}
float wallFilmOnReceiver(float3 p,float3 n,float3 contact,float h,float footprint){
    return wallDeposit(p,n,contact,h,footprint,.65).w;
}
float wallFilmOpacity(float3 p,float3 n,float h,float footprint){
    return wallFilmOnReceiver(p,n,n,h,footprint);
}
#endif
