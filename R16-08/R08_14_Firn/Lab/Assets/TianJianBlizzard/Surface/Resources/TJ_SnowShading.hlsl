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

float4 SnowState(float3 world)
{
    if (_TJSnowReady<.5 || distance(world,_TJSnowFocus)>_TJSnowGeomRange+3) return 0;
    float2 tile=world.xz/3;
    int4 k=int4(floor(tile),floor(world.y*8),_TJSnowReceiver);
    int bucket=(k.x*17+k.y*31+k.z*13+k.w*7)&127;
    [loop] for (int i=0;i<128;i++)
    {
        float4 v=_TJSnowKeys[bucket];
        if (v.w==0) break;
        if (all((int4)v==k))
        {
            float2 uv=(frac(tile)*_TJSnowPixels+1)/(_TJSnowPixels+2);
            float2 page=_TJSnowTileInfo[bucket].xy;
            float4 state=SAMPLE_TEXTURE2D_ARRAY_LOD(_TJSnowPages,sampler_TJSnowPages,uv,page.x,0);
            return max(0,state-(_TJSnowClock-page.y)*float4(1,.68,1.35,1));
        }
        bucket=(bucket+1)&127;
    }
    return 0;
}
float SnowHash(float2 v)
{
    float3 p=frac(float3(v.xyx)*float3(.1031,.1030,.0973));
    p+=dot(p,p.yzx+33.33);
    return frac((p.x+p.y)*p.z);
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
    return saturate(_TJSnowAmount*_TJSnowRetention*_TJSnowExposure*exposed*(slope+adhesion));
}
AttributesMesh ApplyMeshModification(AttributesMesh input,float3 timeParameters)
{
    float3 world=GetAbsolutePositionWS(TransformObjectToWorld(input.positionOS));
    input.uv1=world.xz; input.uv2=float2(world.y,lerp(_TJSnowFallbackExposure,input.color.r,_TJSnowUseBaked));
    return input;
}
float GetMaxDisplacement() { return _TJSnowThickness*1.4+.002; }
float GetTessellationFactor(AttributesMesh input)
{
    float3 world=GetAbsolutePositionWS(TransformObjectToWorld(input.positionOS));
    float nearWeight=1-smoothstep(2.5,6.0,distance(world,_TJSnowFocus));
    return lerp(1,clamp(_TJSnowEdge/.035,1,_TJSnowSubdivision),nearWeight);
}
VaryingsMeshToDS ApplyTessellationModification(VaryingsMeshToDS input,float3 timeParameters)
{
    float3 world=GetAbsolutePositionWS(input.positionRWS);
    float3 n=normalize(input.normalWS);
    float cover=Coverage(world,n,input.texCoord2.y);
    float4 state=SnowState(world);
    float relief=saturate(1-.94*state.r-state.a)+.38*state.b;
    float nearWeight=1-smoothstep(_TJSnowGeomRange,_TJSnowGeomRange*2+2,distance(world,_TJSnowFocus));
    float offset=.0015+cover*_TJSnowThickness*relief*nearWeight;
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
    float4 state=SnowState(world);
    clip(_TJSnowReady-.5);
    clip(cover*(1-state.a)-(.025+.35*drift));
    if (_TJAlphaThreshold>=0)
        clip(SAMPLE_TEXTURE2D(_TJAlphaMask,sampler_TJAlphaMask,input.texCoord0.xy*_TJAlphaST.xy+_TJAlphaST.zw).a-_TJAlphaThreshold);
    ZERO_INITIALIZE(SurfaceData,s);
    s.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD;
    s.geomNormalWS=n;
    float grain=SnowNoise(noiseUV*170);
    float close=1-smoothstep(3,18,distance(world,_TJSnowFocus));
    float virtualHeight=cover*_TJSnowThickness*(1-.94*state.r-state.a+.38*state.b)
        + close*(grain-.5)*.0009 + (drift-.5)*.012;
    // Reconstruct from the original surface to include sub-vertex depressions once.
    float3 relief=world+n*virtualHeight;
    float3 reconstructed=cross(ddy(relief),ddx(relief));
    if (dot(reconstructed,reconstructed)>1e-14)
    {
        reconstructed=normalize(reconstructed);
        if (dot(reconstructed,n)<0) reconstructed=-reconstructed;
        n=normalize(lerp(n,reconstructed,.84));
    }
    if (_TJSnowUseBaked>.5 && input.color.b<.5)
    {
        float3 side=cross(ddy(input.positionRWS),ddx(input.positionRWS));
        if (dot(side,side)>1e-14) n=normalize(side);
        s.geomNormalWS=n;
    }
    s.normalWS=n; s.tangentWS=normalize(abs(n.y)>.9 ? cross(n,float3(0,0,1)) : cross(n,float3(0,1,0)));
    s.baseColor=lerp(_TJSnowColor.rgb,_TJPackedColor.rgb,saturate(state.g*.93+state.a*.5))
        *(.92+.075*drift+.04*grain*close);
    s.ambientOcclusion=1-.23*state.r;
    s.specularOcclusion=1;
    s.perceptualSmoothness=saturate(.29+.27*state.g+.11*smoothstep(.83,1,grain)*close);
    s.ior=1.31; s.transmittanceColor=1;
    InitBuiltinData(posInput,1,s.normalWS,-s.geomNormalWS,0,0,b);
    PostInitBuiltinData(V,posInput,s,b);
}
