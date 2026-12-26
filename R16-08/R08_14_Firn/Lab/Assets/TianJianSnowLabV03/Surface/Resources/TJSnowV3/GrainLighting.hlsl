#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/ShaderPass/LitSharePass.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/BuiltinUtilities.hlsl"

TEXTURE2D(_Grains); SAMPLER(sampler_Grains);
float _Packed, _Crust, _Ice, _UseState;

void GetSurfaceAndBuiltinData(FragInputs input, float3 view, inout PositionInputs posInput,
    out SurfaceData s, out BuiltinData b)
{
    ZERO_INITIALIZE(SurfaceData,s);
    float3 world=GetAbsolutePositionWS(input.positionRWS);
    float3 geom=normalize(input.tangentToWorld[2]);
    float2 uv=world.xz + world.y*float2(.12,.20);
    float2 rotated=float2(.861*uv.x+.509*uv.y,-.509*uv.x+.861*uv.y);
    // At 512 texels per tile, this resolves millimetric ice clusters. Hardware mips integrate their normals at distance.
    float4 fine=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,uv*2.9);
    float4 bed=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,rotated*.57+float2(.16,.42));
    // Sample the sidewall in its own local tangent plane, preserving grain scale on steep cuts.
    float sideWeight=smoothstep(.22,.79,1-abs(geom.y));
    if(sideWeight>.015)
    {
        float sideMix=geom.x*geom.x/max(.0001,dot(geom.xz,geom.xz));
        float4 sideFine=lerp(SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.xy*2.73),SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.zy*2.73+float2(.24,.56)),sideMix);
        float4 sideBed=lerp(SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.xy*.62),SAMPLE_TEXTURE2D(_Grains,sampler_Grains,world.zy*.62+float2(.49,.27)),sideMix);
        fine=lerp(fine,sideFine,sideWeight);bed=lerp(bed,sideBed,sideWeight);
    }
    float4 drift=SAMPLE_TEXTURE2D(_Grains,sampler_Grains,float2(rotated.x*.095,rotated.y*.31));
    float4 state=input.color*_UseState;
    if(_UseState>.5)clip(state.a-.095-.19*bed.b);
    float packed=saturate(_Packed+state.r), crust=saturate(_Crust+state.b), glaze=saturate(_Ice+.34*packed*crust);
    float chipped=state.g;
    float2 slope=(fine.rg-.5)*(.82-.47*packed)+float2(.861*bed.r-.509*bed.g-.176,.509*bed.r+.861*bed.g-.685)*(.33+.20*chipped);
    float3 tangentSlope=float3(slope.x,slope.x*.37+slope.y*.61,slope.y);
    float3 shading=normalize(geom-tangentSlope+geom*dot(geom,tangentSlope));
    float pore=saturate(.6*bed.b+.4*fine.b);
    float sheltered=lerp(.4,1,float(geom.y>.12))*saturate((1-geom.y)*1.6)+packed*.21;
    float scatter=saturate(.76-.40*packed-.23*glaze+.17*pore);
    // Multiple scattering in loose grains saturates toward a bright neutral diffuse reflectance.
    // Longer paths through dense ice or a torn shadowed wall absorb more red and expose a cold core.
    float3 diffuse=lerp(float3(.45,.59,.65),float3(.88,.906,.91),scatter);
    float3 absorption=exp(-float3(.24,.116,.058)*saturate(.66*packed+.42*sheltered+.7*glaze));
    float inclusion=lerp(.90,1.025,pore)*lerp(.95,1.025,drift.b);
    s.baseColor=diffuse*absorption*inclusion;
    s.materialFeatures=MATERIALFEATUREFLAGS_LIT_STANDARD;
    s.geomNormalWS=geom; s.normalWS=shading;
    s.tangentWS=normalize(abs(shading.y)>.9?cross(shading,float3(0,0,1)):cross(shading,float3(0,1,0)));
    float facet=smoothstep(.57,.98,fine.a)*smoothstep(.41,.82,bed.b);
    s.perceptualSmoothness=saturate(.215+.14*crust+.17*packed+.22*glaze+(facet-.1)*(.46-.20*packed));
    s.ambientOcclusion=saturate(lerp(.74,1,pore)-.13*chipped-.06*packed);
    s.specularOcclusion=s.ambientOcclusion; s.ior=1.31; s.transmittanceColor=1;
    InitBuiltinData(posInput,1,s.normalWS,-s.geomNormalWS,0,0,b);
    PostInitBuiltinData(view,posInput,s,b);
}
