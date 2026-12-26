
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/ShaderPass/LitSharePass.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/BuiltinUtilities.hlsl"

#include "SnowCoverage.hlsl"
#include "FacadeFilm.hlsl"
float _FacadeFilm;
float _GraphEnabled;
float4 _GraphLocal;
TEXTURE2D(_GraphFloor);
TEXTURE2D(_GraphFoot);
TEXTURE2D(_GraphRoof);
// One owner for color, depth and shadows. Index by a world-space support
// interval, not a screen-space stencil. Lower storeys remain independent.
// The deck and terrain sheets must terminate *under* their replacement.
// Clipping two independently displaced surfaces where they have equal
// plan coordinates leaves daylight between them on a grazing view.
float joinDistance(float3 p){
    return min(p.z-_GraphLocal.y,_GraphLocal.z-p.z);
}
// Both ends of the flight publish the current surface, not a single
// elevation extended horizontally. The outside sheet approaches the
// same tangent before the overlap becomes hidden below the new owner.
float3 joinLanding14(float3 p,inout float3 normal){
    if(abs(_GraphEnabled)<.5||p.y>2.25||_GraphLocal.x>1.5||abs(p.x)>_GraphLocal.w)return p;
    float inside=joinDistance(p);
    if(inside<-.48||inside>.21)return p;
    bool front=p.z-_GraphLocal.y<_GraphLocal.z-p.z;
    float x=clamp((p.x+11.)*100.,0.,2198.99);
    float z=clamp(inside*100.,8.,15.99);
    int2 cell=int2(floor(x),floor(z)+(front?0:17));
    float4 a=LOAD_TEXTURE2D(_GraphFoot,cell);
    float4 b=LOAD_TEXTURE2D(_GraphFoot,cell+int2(1,0));
    float4 c=LOAD_TEXTURE2D(_GraphFoot,cell+int2(0,1));
    float4 e=LOAD_TEXTURE2D(_GraphFoot,cell+int2(1,1));
    float4 target=lerp(lerp(a,b,frac(x)),lerp(c,e,frac(x)),frac(z));
    float floorMin=min(min(a.w,b.w),min(c.w,e.w));
    float floorMax=max(max(a.w,b.w),max(c.w,e.w));
    float gap=p.y-target.w;
    float rise=target.x-target.w;
    if(floorMin>-.5&&floorMax-floorMin<.022&&rise>.001&&gap>.0001&&gap<.69){
        float3 n=normalize(float3(target.y,sqrt(max(.001,1.-dot(target.yz,target.yz))),target.z));
        float fade=smoothstep(.001,.036,min(gap,rise))*(1.-smoothstep(.195,.31,abs(target.x-p.y)));
        // At the toe the overlap starts at the last untrimmed flight
        // sample. Continue its measured tangent out onto the pavement.
        // Match value and derivative at both ends of a finite Hermite arc.
        float signZ=front?1.:-1.;
        float along=-n.z*signZ/max(n.y,.2);
        float outside=min(0.,inside-.08);
        float span=front?lerp(.205,.43,smoothstep(.015,.18,rise)):.36;
        float u=saturate(1.+outside/span);
        // Integrate a nonnegative grade. Differentiating the original
        // distance times u^2 reverses the slope on two thirds of the apron.
        // Fall back to the original landing behind the upper threshold.
        float dz=front?span*(u*u*u-1.)/3.:outside*u*u;
        float continuation=front?u*u:u*(3.*u-2.);
        float slope=clamp(along,-.60,.60);
        // Give the continuous yard sole ownership through the trimmed
        // samples. Taper its separation to zero where the slopes agree.
        float seal=smoothstep(.04,.12,rise)*smoothstep(.028,.092,gap);
        float bias=lerp(-.0015,.00075,seal*(front?1.:smoothstep(.012,.049,inside)));
        float aim=target.x+slope*dz+bias;
        float width=front?min(.535,span+.11):.535;
        float t=saturate(1.+(inside-.065)/width);
        float mix=t*t*(3.-2.*t)*fade;
        // d/dz of the blend matters over uneven drifts. Lighting must
        // follow the bent surface rather than its old undeformed normals.
        float3 targetGradient=n/max(.2,n.y);
        float sideTerm=0.;
        if(outside<0. || (front && inside<.12)){
            if(outside<0.)targetGradient.z=-signZ*slope*continuation;
            if(front){
                // The pavement runs on a coarser lattice than the foot.
                // Match the projected slope on both sides of this vertex.
                // Do not differentiate an unclamped tangent across one
                // centimetre of support and then apply it to a longer run.
                int column=clamp(int(round(x)),2,2197);
                // Continue the transverse derivative through the handoff.
                // Inside, follow the *moving* foot row until the ground
                // disappears under the flight. Outside, z stays pinned at 8.
                float4 l=LOAD_TEXTURE2D(_GraphFoot,int2(column-2,cell.y));
                float4 r=LOAD_TEXTURE2D(_GraphFoot,int2(column+2,cell.y));
                if(inside>.08){
                    l=lerp(l,LOAD_TEXTURE2D(_GraphFoot,int2(column-2,cell.y+1)),frac(z));
                    r=lerp(r,LOAD_TEXTURE2D(_GraphFoot,int2(column+2,cell.y+1)),frac(z));
                }
                if(abs(l.w-target.w)<.001 && abs(r.w-target.w)<.001 &&
                   min(l.x-l.w,r.x-r.w)>.001){
                    float slopeL=clamp(-l.z*rsqrt(max(.04,1.-dot(l.yz,l.yz))),-.60,.60);
                    float slopeR=clamp(-r.z*rsqrt(max(.04,1.-dot(r.yz,r.yz))),-.60,.60);
                    float2 spanLR=lerp(.205,.43,smoothstep(.015,.18,float2(l.x-l.w,r.x-r.w)));
                    float2 ratio=saturate(1.+outside/spanLR);
                    float2 arc=float2(slopeL,slopeR)*spanLR*(ratio*ratio*ratio-1.)/3.;
                    // Partial burial changes the blend width, seal and
                    // falloff across the pavement. Differentiate the full
                    // displacement, including the original ground grade.
                    float2 surface=float2(l.x,r.x),bed=float2(l.w,r.w);
                    float2 ground=p.y+float2(.02,-.02)*normal.x/max(.2,normal.y);
                    float2 layer=surface-bed,cover=ground-bed;
                    float2 strength=smoothstep(.001,.036,min(cover,layer))*
                        (1.-smoothstep(.195,.31,abs(surface-ground)));
                    float2 edgeSeal=smoothstep(.04,.12,layer)*smoothstep(.028,.092,cover);
                    float2 wt=saturate(1.+(inside-.065)/min(.535,spanLR+.11));
                    float2 offsets=surface+arc+lerp(-.0015,.00075,edgeSeal)-ground;
                    float2 lifted=ground+offsets*(wt*wt*(3.-2.*wt)*strength);
                    float current=lerp(normal.x/max(.2,normal.y),targetGradient.x,mix);
                    sideTerm=clamp(25.*(lifted.x-lifted.y)-current,-.34,.34)*(1.-smoothstep(.096,.12,inside));
                }
            }
        }
        float3 bend=lerp(normal/max(.2,normal.y),targetGradient,mix);
        bend.x+=sideTerm;
        bend.z-=signZ*(aim-p.y)*6.*t*(1.-t)*fade/width;
        normal=normalize(bend);
        p.y=lerp(p.y,aim,mix);
    }
    if(inside<0.)return p;
    int2 at=(int2)floor((p.xz+float2(11.,10.))*100.);
    float base=LOAD_TEXTURE2D(_GraphFloor,at).x;
    if(base<-.1||p.y<base||p.y>base+.64)return p;
    // At the last coping vertex the ground chart ends a cell early.
    // There is no overlap at a three-way corner into which it can sink.
    float room=_GraphLocal.w-abs(p.x);
    float under=smoothstep(.099,.149,inside)*smoothstep(.018,.11,room);
    p.y=lerp(p.y,base-.002,under);
    return p;
}
// Match only a wet, low, outside surface. Do not bend the exposed
// ledges or the return behind a dry sill. The silhouette is read after
// shoulder redistribution; the same deformation runs in the shadow pass.
float3 joinDeck(float3 p,inout float3 normal){
    float side=abs(p.x)-_GraphLocal.w;
    float inside=joinDistance(p);
    if(_GraphEnabled>-.5 || side<-.015 || side>.22 || inside<0. || p.y>.78)
        return joinLanding14(p,normal);
    float row=(p.z-_GraphLocal.y)*100.;
    int2 cell=int2(floor(row),p.x>0.?34:36);
    float4 a=LOAD_TEXTURE2D(_GraphFoot,cell);
    float4 b=LOAD_TEXTURE2D(_GraphFoot,cell+int2(1,0));
    // The stair shoulder can retreat by one survey pitch along a
    // sloping rail. Intersect the live contour, not the chart rectangle.
    // The outside pavement ends in a half-cell at the stone face.
    bool inset=side<-.0002;
    if(min(a.w,b.w)<-.01 || max(a.w,b.w)>.64 ||
       max(abs(abs(a.x)-_GraphLocal.w),abs(abs(b.x)-_GraphLocal.w))>.015){
        if(inset)return joinLanding14(p,normal);
        return p;
    }
    float4 hit=lerp(a,b,frac(row));
    float gapX=abs(p.x)-abs(hit.x);
    if(inset && gapX<-.0002)return joinLanding14(p,normal);
    float4 slope=lerp(LOAD_TEXTURE2D(_GraphFoot,cell+int2(0,1)),
                      LOAD_TEXTURE2D(_GraphFoot,cell+int2(1,1)),frac(row));
    // The thin first rows are the hidden edge of the longitudinal
    // overlap, not a physical free surface on the flank.
    if(hit.w<.001 && slope.w<.04 && p.y>hit.y+.04)return p;
    float overlap=min(slope.w,p.y-hit.w);
    float wet=smoothstep(.0012,.012,overlap);
    if(wet<=0.){
        if(inset)return joinLanding14(p,normal);
        return p;
    }
    // The first half-cell meets the supported edge. Keep the next full
    // column in place, so the extension has positive area and no second
    // overlap when the contour moves inwards. A dry joint stays open.
    float weld=side<=.0002?min(0.,-gapX-.0002):0.;
    float lateral=max(0.,gapX+weld);
    float reach=clamp(.035+.94*overlap,.052,.21);
    float t=saturate(1.-lateral/reach);
    float mix=wet*t*t*(3.-2.*t);
    float3 n=slope.xyz/max(.45,slope.y);
    float aim=hit.y-clamp(n.x,-.42,.42)*sign(p.x)*lateral;
    float3 tangent=lerp(normal/max(.24,normal.y),n,mix);
    tangent.x+=sign(p.x)*(aim-p.y)*6.*t*(1.-t)*wet/reach;
    normal=normalize(tangent);
    p.y=lerp(p.y,aim,mix);
    // Keep the outside strip ordered even on a convex roll. Its first
    // column reaches the true tangent point at the actual support.
    p.x+=sign(p.x)*weld*mix;
    p.z+=clamp(hit.z-p.z,-.003,.003)*mix;
    return p;
}
void clipClaimedSurface(float3 world,float rise){
    if(_GraphEnabled<.5)return;
    int2 at=(int2)floor((world.xz+float2(11.,10.))*100.);
    if(any(at<0)||any(at>=int2(2200,2000)))return;
    if(world.y<3.6){
        float h=LOAD_TEXTURE2D(_GraphFloor,at).x;
        if(_GraphLocal.x==2 || (_GraphLocal.x==1&&world.z> -5.59) || (_GraphLocal.x==3&&world.z< -5.84))return;
        // A single replacement covers the elevated paved storey. Keep
        // its underside and distant ground, and leave the stair apron
        // alone until the first sampled row of paving.
        if((_GraphLocal.x<-.5||_GraphLocal.x==3)&&h>1.1&&world.z>=_GraphLocal.z-.166){
            float bedY=world.y-clamp(rise,0.,.94);
            if(bedY>h-.20 && bedY<h+.34)clip(-1);
            return;
        }
        if(abs(world.x)<=_GraphLocal.w&&joinDistance(world)<.151)return;
        if(world.y>h-.22&&world.y<h+1.28)clip(-1);
    }else{
        float4 roof=LOAD_TEXTURE2D(_GraphRoof,at);
        if(_GraphLocal.x==2)roof.xzw=-100;
        if(_GraphLocal.x==1||_GraphLocal.x==3)return;
        float4 d=world.y-roof;
        float climb=clamp(rise,0.,.74);
        if(any((d>-.19)&(d<.083+climb)))clip(-1);
        // Embossed tile ends project beyond the load-bearing crown.
        // Test a narrow lateral band of the same storey before accepting
        // a second snow layer on a medallion, pendant or fascia.
        if(world.y>5.45 && all(at>=5)&&all(at<int2(2195,1995))){
            float4 fringe=max(max(LOAD_TEXTURE2D(_GraphRoof,at+int2(4,0)),LOAD_TEXTURE2D(_GraphRoof,at-int2(4,0))),
                              max(LOAD_TEXTURE2D(_GraphRoof,at+int2(0,4)),LOAD_TEXTURE2D(_GraphRoof,at-int2(0,4))));
            if(_GraphLocal.x==2)fringe.xzw=-100;
            float4 gap=world.y-fringe;
            if(any((gap>-.198)&(gap<.052+climb)))clip(-1);
        }
    }
}
float _JXInspectSurface,_SnowProbe14,_VerticalFilm14,_VistaHorizon;
TEXTURE2D(_Grains); SAMPLER(sampler_Grains);
#include "SnowPowder.hlsl"
#include "SnowPath14.hlsl"

float _SkinWind14;
float _WorldStream,_LocalCrust,_ContactJoin,_PowderShadow,_RimeOptics14;
// The buried banks share an optical column. A vertical storage
// discontinuity at a submerged nose is not an exposed contact with air.
// Keep the original depth for the inspection pass, including thin frost.
float joinedSnowDepth(float tag,float vertical) {
    float h=snowStreamDepth(tag,vertical);
    // A buried riser can have 4 mm of vertical clearance inside a
    // continuous 7 cm mantle. Keep it on the same opaque draw as the
    // adjoining snow. Only a fully covered sample may cross the split.
    if(_GraphEnabled<.5 && tag>=4. && tag<5. && h>=SnowFullCoverageDepth)
        h=max(h,min(tag-4.,1.5*_ContactJoin));
    if(_GraphEnabled<.5 && tag>=2. && tag<4. && !hasRoofPath14(tag))
        h=lerp(h,max(h,tag-2.),smoothstep(.0008,SnowFullCoverageDepth,h));
    return h;
}
// Reconstruct the analytic tangent and the two spatially constant channels.
// The position, normal, lip factor and depth stay at full float precision.
#define HAVE_MESH_MODIFICATION
AttributesMesh ApplyMeshModification(AttributesMesh a,float3 t){
    // FacadeFilm.compute supplies float4(0,roughness,0,depth). The
    // two-channel sheet decoder would interpret roughness as metres.
#if !defined(JX_WALL_OPTICAL)
    if(_WorldStream>.5){
        // Source-conforming geometry packs vertical rise and true normal
        // thickness separately. The latter governs visible grain coverage.
        float depth=snowStreamDepth(a.color.x,a.color.y);
        float pathTag=a.color.x;
        a.color.x=roofFace14(pathTag);
        // Decode before interpolation. The graph interior has no exposed
        // lip. Its spare channel carries a scattering path, never coverage.
        bool diffused=a.color.x>=2. && _GraphEnabled<.5;
        float path=diffused?a.color.x-(a.color.x>=4.?4.:2.):(_GraphEnabled<.5?depth:max(a.color.y,0));
        path=roofPath14(pathTag,path);
        bool convex=a.color.x>1. && a.color.x<2. && _GraphEnabled<.5;
        float contact=convex?1.-a.color.x:(diffused?0.:max(a.color.x,0));
        a.color=float4(path,contact,_LocalCrust,_SnowProbe14>.5&&_SnowProbe14<1.5?depth:joinedSnowDepth(a.color.x,a.color.y));
        a.positionOS=joinDeck(a.positionOS,a.normalOS);
    }else if(_SkinWind14>=0.){
        a.color=float4(0.,a.color.x,_SkinWind14,a.color.y);
    }
#endif
    // All streams shade from the geometric normal and a world-space grain field.
    a.tangentOS=float4(snowPerpendicularTangent(a.normalOS),-1);
    return a;
}
#define HAVE_VERTEX_MODIFICATION
void ApplyVertexModification(AttributesMesh input,float3 normalWS,inout float3 pos,float3 time){
    if(_WorldStream>.5)pos=GetCameraRelativePositionWS(input.positionOS);
}
float _Packed, _Crust, _Ice, _UseState;

void GetSurfaceAndBuiltinData(FragInputs input, float3 view, inout PositionInputs posInput,
    out SurfaceData s, out BuiltinData b)
{
    ZERO_INITIALIZE(SurfaceData,s);
    float3 world=GetAbsolutePositionWS(input.positionRWS);
    clipClaimedSurface(world,max(input.color.a,input.color.r));
    float3 geom=normalize(input.tangentToWorld[2]);
    float3 litGeom=geom;
    float4 state=input.color*_UseState;
    if(_WorldStream>.5)state.r=0.;
#if SHADERPASS == SHADERPASS_SHADOWS
    // The opaque draw owns the shadow map for a split powder surface. Quantize
    // projected area at shadow texels, which the normal shadow filter averages.
    if(_PowderShadow>.5 && _ContactJoin>0){
        ZERO_INITIALIZE(BuiltinData,b);
        float3 contactDx=ddx(world),contactDy=ddy(world);
        if(state.a<_ContactJoin){
            float coverage=(_WorldStream>.5 && _GraphEnabled==0. && state.g<0.)?input.color.r*_UseState:state.a;
            float opacity=snowContactPixel(world,coverage,contactDx,contactDy,_ContactJoin);
            clip(opacity-snowShadowThreshold(posInput.positionSS));
        }
        return;
    }
#endif
#if defined(JX_WALL_OPTICAL)
    bool facade=true;
    float supportPixel=max(length(ddx(world)),length(ddy(world)));
    float3 contact=geom;
#if defined(JX_OPAQUE_WALL_CONTACT) && defined(SHADER_STAGE_FRAGMENT)
    // The normal buffer already contains the original material's tangent-space
    // map resolved in world space, with its actual UV mapping and instance scale.
    float rawSupportDepth=LoadCameraDepth(posInput.positionSS);
    if(rawSupportDepth!=UNITY_RAW_FAR_CLIP_VALUE){
        float4 encoded=LOAD_TEXTURE2D_X(_NormalBufferTexture,posInput.positionSS);
        if(any(encoded.rgb>0)){
            NormalData surface;
            DecodeFromNormalBuffer(encoded,surface);
            float3 opaqueRWS=ComputeWorldSpacePosition(posInput.positionNDC,rawSupportDepth,UNITY_MATRIX_I_VP);
            float signedGap=dot(input.positionRWS-opaqueRWS,geom);
            contact=wallContactNormal(geom,surface.normalWS,signedGap,state.a,supportPixel);
        }
    }
#endif
    float4 wallLayer=wallDeposit(world,geom,contact,state.a,supportPixel,state.g);
    float filmAlpha=wallLayer.a;
    litGeom=wallLayer.xyz;
    clip(filmAlpha-.0001);
#else
    bool facade=false;
    float filmAlpha=1;
#if defined(JX_POWDER_CONTACT)
    float3 contactDx=ddx(world),contactDy=ddy(world);
    clip(state.a<_ContactJoin?1.:-1.);
    // Vista stores a vertical column, unlike a conforming edge which
    // already accounts for view incidence. Attenuate along the line of
    // sight, bounding the path to the measured patch. Keep the opaque
    // split, geometric displacement and shadow caster in physical units.
    float sightDepth=(_WorldStream>.5 && _GraphEnabled==0. && state.g<0.)?input.color.r*_UseState:state.a;
#if defined(JX_PROBE_VISTA)
    if(_VerticalFilm14==1.){
        float gain=clamp(saturate(geom.y)/max(.21,abs(dot(geom,view))),1.,3.8);
        float continuous=smoothstep(.00045,.0019,state.a)*smoothstep(.20,.68,geom.y);
        sightDepth*=lerp(1.,gain,continuous*_VerticalFilm14);
    }
#endif
    // The thin residue on vertical stone is stored normal to the
    // real face. Integrate the visible chord through the layer. The
    // finite width of a pinned grain limits grazing amplification.
    if(_RimeOptics14>.5){
        float cosine=abs(dot(geom,view));
        sightDepth*=rsqrt(.105+.895*cosine*cosine);
    }
    filmAlpha=snowContactPixel(world,sightDepth,contactDx,contactDy,_ContactJoin);
#if defined(JX_PROBE_VISTA)
    if(_VerticalFilm14==2. || _VerticalFilm14==4.){
        // Integrate over the finite footprint of one projected grid
        // interval. Only under-resolved translucent coverage changes.
        float span=max(length(contactDx),length(contactDy));
        float resolved=saturate(.014/max(.014,span));
        filmAlpha*=lerp(resolved,1.,smoothstep(.64,1.,state.a/_ContactJoin));
    }
#endif
    clip(filmAlpha-.00001);
#else
    clip(state.a-max(_ContactJoin,SnowMinVisibleDepth));
#endif
#endif
#if SHADERPASS == SHADERPASS_SHADOWS
    // Above the maximum optical threshold every grain casts. Shadow depth
    // then needs neither the seven texture reads nor the lighting model.
    ZERO_INITIALIZE(BuiltinData,b);
    UNITY_BRANCH if(state.a>=SnowFullCoverageDepth)return;
#endif
    float2 uv=world.xz + world.y*float2(.12,.20);
    float2 rotated=float2(.861*uv.x+.509*uv.y,-.509*uv.x+.861*uv.y);
    // At 512 texels per tile, this resolves millimetric ice clusters. Hardware mips integrate their normals at distance.
    float4 fine=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,uv*3.65);
    float4 bed=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,rotated*.80+float2(.16,.42));
    float planBedPattern=bed.b;
    float2 planeFineSlope=fine.rg-.5;
    // UV axes are actual world-space gradients. In particular a vertical surface
    // normal to Z has its horizontal grain variation along X, not along Z.
    float3 fineSlope=float3(planeFineSlope.x, dot(planeFineSlope,float2(.12,.20)), planeFineSlope.y);
    // Sample the sidewall in its own local tangent plane, preserving grain scale on steep cuts.
    float sideWeight=smoothstep(.22,.79,1-abs(geom.y));
    if(sideWeight>.015)
    {
        float sideMix=geom.x*geom.x/max(.0001,dot(geom.xz,geom.xz));
        float4 xyFine=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.xy*2.73);
        float4 zyFine=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.zy*2.73+float2(.24,.56));
        float4 sideFine=lerp(xyFine,zyFine,sideMix);
        float3 sideSlope=lerp(float3(xyFine.r-.5,xyFine.g-.5,0),float3(0,zyFine.g-.5,zyFine.r-.5),sideMix);
        fineSlope=lerp(fineSlope,sideSlope,sideWeight);
        float4 sideBed=lerp(SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.xy*.62),SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.zy*.62+float2(.49,.27)),sideMix);
        fine=lerp(fine,sideFine,sideWeight);bed=lerp(bed,sideBed,sideWeight);
    }
    float4 drift=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,float2(rotated.x*.095,rotated.y*.31));
    // A second, decorrelated crystal scale. Rotate slopes back to the surface basis.
    float4 ice=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,rotated*6.31+float2(.21,.63));
    float2 crystal=ice.rg-.5;
    float2 crystalSlope=float2(.861*crystal.x-.509*crystal.y,.509*crystal.x+.861*crystal.y);
    // World-stable nucleation. A uniform flux must not brighten a whole face
    // in one weather tick. Keep the same contact test in depth, lit and shadow.
    // Keep the deposit on one material coordinate across source-triangle normal seams.
    float bedPattern=_WorldStream>.5?planBedPattern:bed.b;
    float deposit=saturate(.46*bedPattern+.34*ice.b+.20*drift.b);
    float nucleation=snowGrainThreshold(deposit,bed.g,drift.b,_WorldStream,sideWeight);
#if !defined(JX_POWDER_CONTACT)
    if(!facade && _ContactJoin<=0)clip(state.a-nucleation);
#endif

#if SHADERPASS == SHADERPASS_SHADOWS
    return;
#endif
    // Coverage, shadow and diagnostic paths keep the real vertical depth.
    float lightPath=_WorldStream>.5 && _GraphEnabled<.5 ? input.color.r*_UseState : state.a;
    // A convex return sees open sky. Do not count its slope and its
    // lip parameter as two occluders. Shadow maps keep the true surface.
    float freeBank=saturate(-state.g);
    state.g=max(state.g,0.);
    float packed=saturate(_Packed+state.r), crust=saturate(_Crust+state.b), glaze=saturate(_Ice+.34*packed*crust);
    // Dense old layers transmit a shorter, bluer path. Exposed lips retain
    // a diffuse, lighter surface. Keep grains fixed in metric coordinates.
    float erosion=saturate(.38+(.5-drift.b)*.7+(.5-bed.b)*.31);
    packed=saturate(.71*packed+smoothstep(.007,.124,lightPath)*(.14+.24*erosion));
    crust*=.62+.48*erosion;
    if(freeBank>0. && !facade){
        float scatterRadius=freeBank*(1.-.56*glaze)*(1.-exp2(-118.*lightPath));
        float bend=.34*scatterRadius*saturate(1.-litGeom.y);
        litGeom=normalize(litGeom+float3(0,bend,0));
    }
    float3 smallSlope=float3(crystalSlope.x,dot(crystalSlope,float2(.12,.20)),crystalSlope.y);
    float pore=saturate(.12*bed.b+.53*fine.b+.35*ice.b);
    float facet=smoothstep(.64,.94,ice.a)*smoothstep(.37,.73,fine.b);
    float footprint=max(length(ddx(world)),length(ddy(world)));
    float3 shading,albedo;
    float smoothness,ao;
    snowSurfaceSample(world,litGeom,footprint,lightPath,packed,crust,glaze,fineSlope,
        smallSlope,pore,facet,shading,albedo,smoothness,ao);
    // Wind sorting at the intermediate scale between the granular BRDF
    // and the resolved surface. Mip gradients fade instead of sparkling at distance.
    if(!facade){
        float4 ridge=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,rotated*float2(.19,.42)+drift.rg*.035);
        float2 slope=(ridge.rg-.5)*float2(.18,.31)+(drift.rg-.5)*float2(.073,.135);
        float3 across=float3(dot(slope,float2(.861,-.509)),0,dot(slope,float2(.509,.861)));
        float detailWeight=(1.-smoothstep(.012,.068,footprint))*smoothstep(.0008,.013,lightPath);
        shading=normalize(shading+(across-litGeom*dot(across,litGeom))*detailWeight);
        float shelter=saturate((1.-freeBank)*(1-litGeom.y)*1.7+.45*state.g+.40*(1-ao));
        albedo*=lerp(float3(1.,.997,.989),float3(.88,.934,.982),shelter);
        albedo*=1+detailWeight*((ridge.b-.5)*.064+(drift.b-.5)*.048);
        // Centimetre clumps are distinct from the sub-mm ice crystals.
        // Tangent-plane gradients disappear with the projected footprint.
        float clumps=(1.-smoothstep(.004,.016,footprint))*detailWeight;
        if(clumps>.001){
            float4 piles=snowAggregate(world*float3(25.,40.,55.)+float3(3.2,17.5,23.2));
            float3 clumpSlope=piles.xyz-dot(piles.xyz,litGeom)*litGeom;
            shading=normalize(shading-.040*clumps*clumpSlope);
            albedo*=1+.036*(piles.w-.5)*clumps;
        }
        // Short blue paths in the compressed layer and pale granular
        // crests. Fade the grazing sheen at subpixel crystal scales.
        float cut=1-smoothstep(.001,.036,lightPath);
        float microShade=saturate(.64*cut+.35*state.g+.44*(1.-freeBank)*(1-litGeom.y));
        // Optical path through a finite coat. Thin polished layers
        // transmit more of the warm substrate, thicker wind-packed
        // snow absorbs more of the red end of the spectrum.
        float cosine=saturate(dot(litGeom,view));
        float distanceInSnow=max(0.,lightPath)*lerp(1.,1.62,packed)/( .60+.40*cosine);
        float diffusePath=1.-exp2(-distanceInSnow*46.);
        float scatter=pow(1.-cosine,3.)*diffusePath*(1.-.56*glaze);
        float3 transmission=exp2(-min(distanceInSnow,.22)*float3(.56,.23,.055));
        albedo*=lerp(float3(.964,.965,.957),transmission,diffusePath);
        float resolved=1.-smoothstep(.0007,.0034,footprint);
        smoothness=lerp(smoothness,min(.83,smoothness+.24),facet*resolved*(1.-.55*packed));
        albedo*=lerp(float3(1,.995,.982),float3(.78,.863,.947),microShade);
        albedo=lerp(albedo,min(1,albedo*float3(1.09,1.08,1.07)),scatter*.55);
        ao*=1-.11*microShade;
        smoothness=saturate(smoothness+detailWeight*.15*(ridge.b-.5)+.043*cut);
    }
    if(_JXInspectSurface>.5){
        albedo=.68;shading=geom;smoothness=.12;ao=1.;
    }
    if(_SnowProbe14>.5){
        float3 face=cross(ddx(world),ddy(world));
        face=dot(face,face)>1e-18?normalize(face):geom;
        if(dot(face,geom)<0.)face=-face;
        float3 diagnostic=_SnowProbe14<1.5?saturate(state.a/float3(.012,.065,.19)):
            _SnowProbe14<2.5?face*.5+.5:_SnowProbe14<3.5?shading*.5+.5:
            _SnowProbe14<4.5?ao.xxx:ice.rgb;
        albedo=diagnostic;ao=1.;smoothness=.02;
    }
#if defined(JX_POWDER_CONTACT)
    if(_VistaHorizon>0.){
        // A smoothed normal can point behind the horizon of the eye
        // even on a visible facet. Restrict its tangent plane to the
        // visible hemisphere, leaving the other two components intact.
        float limit=_VistaHorizon;
        // For rough powder an oblique ray sees the projected, eye-facing
        // part of the microfacet distribution. Smoothly approach its
        // conditional mean. Preserve the limit at the opaque junction.
        float match=1.-smoothstep(.56,1.,state.a/_ContactJoin);
        float minNV=limit*match;
#if defined(JX_PROBE_VISTA)
        if(_VerticalFilm14==3. || _VerticalFilm14==4.){
            geom=normalize(geom+view*max(0.,minNV-dot(view,geom)));
            shading=normalize(shading+view*max(0.,minNV-dot(view,shading)));
        }else
#endif
        {
            float s=dot(geom,view);
            float a=dot(shading,view);
            float width=.38*limit;
            float b=max(width-abs(minNV-s),0.);
            float c=max(width-abs(minNV-a),0.);
            float2 corr=float2(b*b,c*c)*(.25/max(width,.001));
            geom=normalize(geom+view*(max(0.,minNV-s)+corr.x)*match);
            shading=normalize(shading+view*(max(0.,minNV-a)+corr.y)*match);
        }
    }
#endif
    s.baseColor=albedo;
    s.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD | MATERIALFEATUREFLAGS_LIT_SPECULAR_COLOR;
    s.specularColor=snowIceFresnel0().xxx;
    s.geomNormalWS=geom; s.normalWS=shading;
    s.tangentWS=snowPerpendicularTangent(shading);
    s.perceptualSmoothness=smoothness;
    s.ambientOcclusion=ao;
    s.specularOcclusion=s.ambientOcclusion; s.ior=SnowIceIOR; s.transmittanceColor=1;
    InitBuiltinData(posInput,filmAlpha,s.normalWS,-s.geomNormalWS,0,0,b);
    PostInitBuiltinData(view,posInput,s,b);
}