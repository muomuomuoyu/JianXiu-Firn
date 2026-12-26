#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/ShaderPass/LitSharePass.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/BuiltinUtilities.hlsl"

TEXTURE2D_ARRAY(_TJSnowPages); SAMPLER(sampler_TJSnowPages);
TEXTURE2D(_TJAlphaMask); SAMPLER(sampler_TJAlphaMask);
float4 _TJSnowKeys[128], _TJSnowTileInfo[128];
float4 _TJSnowColor, _TJPackedColor, _TJAlphaST;
float3 _TJSnowFocus, _TJSnowLocalWind;
float _TJSnowPixels, _TJSnowClock, _TJSnowReady, _TJSnowReceiver;
float _TJSnowGeomRange, _TJSnowThickness, _TJSnowAmount, _TJSnowRetention;
float _TJSnowAdhesion, _TJSnowExposure, _TJSnowFallbackExposure, _TJSnowUseBaked, _TJAlphaThreshold;
float _TJSnowSubdivision, _TJSnowEdge;
float4 _TJDepositWind;
float _TJDepositKind, _TJGroundEdges;

float4 ReadSnow(float2 uv,float2 page)
{
    float4 state=SAMPLE_TEXTURE2D_ARRAY_LOD(_TJSnowPages,sampler_TJSnowPages,uv,page.x,0);
    return max(0,state-(_TJSnowClock-page.y)*float4(1,.68,1.35,1));
}
float RelativeHeight(float4 state) {return saturate(1-.97*state.r-state.a)+.43*state.b;}
float4 SnowState(float3 world,out float2 heightGradient)
{
    heightGradient=0;
    if (_TJSnowReady<.5 || distance(world,_TJSnowFocus)>_TJSnowGeomRange+3) return 0;
    float2 tile=world.xz/3;
    int4 k=int4(floor(tile),floor((world.y+.001)*8),_TJSnowReceiver);
    int bucket=(k.x*17+k.y*31+k.z*13+k.w*7)&127;
    [loop] for (int i=0;i<128;i++)
    {
        float4 v=_TJSnowKeys[bucket];
        if (v.w==0) break;
        if (all((int4)v==k))
        {
            float2 uv=(frac(tile)*_TJSnowPixels+1)/(_TJSnowPixels+2);
            float2 page=_TJSnowTileInfo[bucket].xy;
            float2 d=float2(1.02/(_TJSnowPixels+2),0);
            float4 l=ReadSnow(uv-d.xy,page), r=ReadSnow(uv+d.xy,page);
            float4 b=ReadSnow(uv-d.yx,page), f=ReadSnow(uv+d.yx,page);
            float4 bl=ReadSnow(uv-d.xx,page), fr=ReadSnow(uv+d.xx,page);
            float4 br=ReadSnow(uv+float2(d.x,-d.x),page), fl=ReadSnow(uv+float2(-d.x,d.x),page);
            float dx=2*(RelativeHeight(r)-RelativeHeight(l))+RelativeHeight(fr)+RelativeHeight(br)-RelativeHeight(fl)-RelativeHeight(bl);
            float dz=2*(RelativeHeight(f)-RelativeHeight(b))+RelativeHeight(fr)+RelativeHeight(fl)-RelativeHeight(br)-RelativeHeight(bl);
            heightGradient=float2(dx,dz)*(_TJSnowPixels/(24*1.02));
            return .25*ReadSnow(uv,page)+.125*(l+r+b+f)+.0625*(bl+br+fl+fr);
        }
        bucket=(bucket+1)&127;
    }
    return 0;
}
float SnowHash(int2 v)
{
    uint h=(uint)v.x*0x8da6b343u ^ (uint)v.y*0xd8163841u;
    h ^= h>>16; h *= 0x7feb352du; h ^= h>>15;
    return (h & 0x00ffffffu)*(1.0/16777216.0);
}
float SnowNoise(float2 p);
// Long, broken deposits along the prevailing wind. Coordinates stay attached to the surface during gusts.
float DriftDepth(float3 p)
{
    float2 wind=_TJDepositWind.xy;
    float2 horizontal=p.xz+p.y*float2(.37,.23);
    float2 uv=float2(dot(horizontal,wind),dot(horizontal,float2(-wind.y,wind.x)));
    float basin=SnowNoise(uv*float2(.48,1.52));
    float phase=uv.y*8.3+2.7*SnowNoise(uv*float2(.67,1.7))+.8*sin(uv.x*1.12);
    float ridge=saturate(.5+.5*cos(phase)); ridge*=ridge;
    return .69+.51*basin+.25*ridge*(.28+.72*basin)*_TJDepositWind.z;
}
float RoundedCap(float edge,float3 p)
{
    float relief=(_TJDepositKind==1 ? .07 : _TJDepositKind==3 ? .56 : .41);
    return 1-relief*(1-smoothstep(0,.84,edge))*(.67+.33*SnowNoise(p.xz*4.9));
}
float SnowNoise(float2 p)
{
    float2 cell=floor(p), t=frac(p);
    t=t*t*(3-2*t);
    return lerp(lerp(SnowHash(cell),SnowHash(cell+float2(1,0)),t.x),
        lerp(SnowHash(cell+float2(0,1)),SnowHash(cell+1),t.x),t.y);
}
float Coverage(float3 world,float3 n,float exposed)
{
    float windSpeed=length(_TJSnowLocalWind);
    float lee=-dot(n,_TJSnowLocalWind/max(.01,windSpeed))*saturate(windSpeed/24);
    float slope=smoothstep(.08,.86,n.y+lee*.13);
    float adhesion=_TJSnowAdhesion*smoothstep(-.25,.04,n.y)*saturate(.6+lee);
    float retained=_TJSnowRetention;
    if (_TJDepositKind==4)
    {
        float2 p=world.xz+world.y*float2(.37,.23);
        float patch=.72*SnowNoise(p*1.1)+.28*SnowNoise(p*4.3);
        float windFace=saturate(-dot(n.xz,_TJDepositWind.xy));
        float scour=smoothstep(.42,.77,.61*patch+.66*windFace+.15*(1-n.y));
        retained*=1-.94*scour*_TJDepositWind.z;
    }
    return saturate(_TJSnowAmount*retained*_TJSnowExposure*exposed*(slope+adhesion));
}
AttributesMesh ApplyMeshModification(AttributesMesh input,float3 timeParameters)
{
    float3 world=GetAbsolutePositionWS(TransformObjectToWorld(input.positionOS));
    input.uv1=world.xz; input.uv2=float2(world.y,lerp(_TJSnowFallbackExposure,input.color.r,_TJSnowUseBaked));
    return input;
}
float GetMaxDisplacement() { return _TJSnowThickness*2.35+.003; }
float GetTessellationFactor(AttributesMesh input)
{
    float3 world=GetAbsolutePositionWS(TransformObjectToWorld(input.positionOS));
    float distanceToDetail=min(distance(world,_WorldSpaceCameraPos),distance(world,_TJSnowFocus)+1.4);
    float nearWeight=1-smoothstep(3,8,distanceToDetail);
    float baseEdge=lerp(_TJSnowEdge,1.5*input.color.a,_TJGroundEdges);
    return lerp(1,clamp(baseEdge/.018,1,_TJSnowSubdivision),nearWeight);
}
VaryingsMeshToDS ApplyTessellationModification(VaryingsMeshToDS input,float3 timeParameters)
{
    // Reuse the undeformed vertex coordinates for all passes, including exactly horizontal tile boundaries.
    float3 world=float3(input.texCoord1.x,input.texCoord2.x,input.texCoord1.y);
    float3 n=normalize(input.normalWS);
    float cover=Coverage(world,n,input.texCoord2.y);
    float2 unusedGradient;
    float4 state=SnowState(world,unusedGradient);
    float relief=RelativeHeight(state);
    float nearWeight=1-smoothstep(_TJSnowGeomRange,_TJSnowGeomRange*2+2,distance(world,_TJSnowFocus));
    float edge=lerp(1,input.color.a,_TJSnowUseBaked*(1-_TJGroundEdges));
    float offset=.0015+cover*_TJSnowThickness*DriftDepth(world)*RoundedCap(edge,world)*relief*nearWeight;
    input.positionRWS+=n*offset*lerp(1,input.color.g,_TJSnowUseBaked);
    return input;
}
void GetSurfaceAndBuiltinData(FragInputs input,float3 V,inout PositionInputs posInput,
    out SurfaceData s,out BuiltinData b)
{
    float3 world=float3(input.texCoord1.x,input.texCoord2.x,input.texCoord1.y);
    float3 n=normalize(input.tangentToWorld[2]);
    float cover=Coverage(world,n,input.texCoord2.y);
    float2 noiseUV=world.xz+world.y*float2(.37,.23);
    float drift=.7*SnowNoise(noiseUV*1.6)+.3*SnowNoise(noiseUV*8);
    float edge=lerp(1,input.color.a,_TJSnowUseBaked*(1-_TJGroundEdges));
    float2 heightGradient;
    float4 state=SnowState(world,heightGradient);
    clip(_TJSnowReady-.5);
    clip(cover*(1-state.a)-(.025+.35*drift));
    if (_TJAlphaThreshold>=0)
        clip(SAMPLE_TEXTURE2D(_TJAlphaMask,sampler_TJAlphaMask,input.texCoord0.xy*_TJAlphaST.xy+_TJAlphaST.zw).a-_TJAlphaThreshold);
    ZERO_INITIALIZE(SurfaceData,s);
    s.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD;
    s.geomNormalWS=n;
    // Fade detail below the pixel footprint so the crystals remain stable as the game camera walks.
    float pixelWidth=max(length(ddx(noiseUV)),length(ddy(noiseUV)));
    float grainWeight=1-smoothstep(.002,.011,pixelWidth);
    float grain=lerp(.5,SnowNoise(noiseUV*145),grainWeight);
    float close=1-smoothstep(3,18,distance(world,_TJSnowFocus));
    float capShape=DriftDepth(world)*RoundedCap(edge,world);
    float volume=cover*_TJSnowThickness*capShape;
    float virtualHeight=volume
        +close*((grain-.5)*.0019 + (SnowNoise(noiseUV*36)-.5)*.0027)*(1-.73*state.g);
    // Reconstruct from the original surface to include sub-vertex depressions once.
    float3 relief=world+n*virtualHeight;
    float3 reconstructed=cross(ddy(relief),ddx(relief));
    if (dot(reconstructed,reconstructed)>1e-14)
    {
        reconstructed=normalize(reconstructed);
        if (dot(reconstructed,n)<0) reconstructed=-reconstructed;
        float3 tangentSlope=float3(heightGradient.x,0,heightGradient.y)*volume;
        tangentSlope-=n*dot(n,tangentSlope);
        tangentSlope*=rsqrt(1+.31*dot(tangentSlope,tangentSlope));
        n=normalize(lerp(n,reconstructed,.92)-tangentSlope);
    }
    if (_TJSnowUseBaked>.5 && input.color.b<.5)
    {
        float3 side=cross(ddy(input.positionRWS),ddx(input.positionRWS));
        if (dot(side,side)>1e-14) { n=normalize(side); if(dot(n,V)<0) n=-n; }
        s.geomNormalWS=n;
    }
    s.normalWS=n; s.tangentWS=normalize(abs(n.y)>.9 ? cross(n,float3(0,0,1)) : cross(n,float3(0,1,0)));
    float compressed=saturate(.90*state.g+.25*state.r+.38*state.a);
    float3 snow=_TJSnowColor.rgb*lerp(float3(.81,.88,.99),float3(1,.99,.96),saturate((capShape-.63)*1.6));
    float3 strata=lerp(float3(.57,.71,.83),float3(.88,.94,1),smoothstep(.07,.87,input.color.g));
    if (_TJSnowUseBaked>.5 && input.color.b<.5) snow*=strata*(.95+.05*SnowNoise(noiseUV*29));
    float bed=smoothstep(.18,.75,state.g)*smoothstep(.08,.51,state.r);
    float3 packed=_TJPackedColor.rgb*lerp(float3(.82,.88,.94),float3(.70,.80,.89),bed);
    s.baseColor=lerp(snow,packed,compressed)
        *(.92+.09*drift+.06*(grain-.5)*close*(1-.83*bed)+.035*state.b);
    s.ambientOcclusion=saturate(1-.42*state.r-.07*bed+.08*state.b);
    s.specularOcclusion=1;
    s.perceptualSmoothness=saturate(.22+.39*state.g+.105*bed+.085*drift+.20*smoothstep(.78,.97,grain)*close*(1-bed));
    s.ior=1.31; s.transmittanceColor=1;
    InitBuiltinData(posInput,1,s.normalWS,-s.geomNormalWS,0,0,b);
    PostInitBuiltinData(V,posInput,s,b);
}
