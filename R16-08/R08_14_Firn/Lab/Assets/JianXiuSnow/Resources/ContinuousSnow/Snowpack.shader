Shader "JianXiu/Weather/Snowpack"
{
    Properties
    {
        [HideInInspector] _GraphEnabled("Graph ownership",Float)=0
        [HideInInspector] _GraphFloor("Floor supports",2D)="black" {}
        [HideInInspector] _GraphRoof("Roof strata",2D)="black" {}
        [HideInInspector] _GraphLocal("Local chart subset",Vector)=(0,0,0,0)
        [HideInInspector] _PowderShadow("Fractional contact shadow",Float)=0
        [HideInInspector] _ContactJoin("Powder contact join (m)",Float)=0
        [HideInInspector] _FacadeFilm("Porous facade film",Float)=0
        [HideInInspector] _LocalCrust("Uniform crust",Float)=0
        [HideInInspector] _SkinWind14("Sheet wind",Float)=-1
        [HideInInspector] _WorldStream("Absolute positions",Float)=0
        _Grains("Sintered ice grains",2D)="gray" {}
        _Packed("Packing",Range(0,1))=0
        _Crust("Wind crust",Range(0,1))=0
        _Ice("Glaze",Range(0,1))=0
        _UseState("Height field attributes",Float)=1
        [HideInInspector] _ZClip("ZClip",Float)=1
    }
    HLSLINCLUDE
    #pragma target 4.5
    #pragma only_renderers d3d11 vulkan metal
    #define PREFER_HALF 0
    #define _DISABLE_DECALS
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GeometricTools.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/FragInputs.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPass.cs.hlsl"
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/LitProperties.hlsl"
    ENDHLSL
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "RenderType"="HDLitShader" "Queue"="Geometry" }
        Pass
        {
            Name "GBuffer"
            Tags { "LightMode"="GBuffer" }
            ZWrite On Cull Back ZTest LEqual
            Stencil { WriteMask 3 Ref 2 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Frag
            #pragma multi_compile_fragment _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fragment _ SHADOWS_SHADOWMASK
            #pragma multi_compile_fragment _ RENDERING_LAYERS
            #define SHADERPASS SHADERPASS_GBUFFER
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "SnowOptics.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPassGBuffer.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On Cull Back
            Stencil { WriteMask 8 Ref 8 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Frag
            #pragma multi_compile _ WRITE_NORMAL_BUFFER
            #pragma multi_compile_fragment _ WRITE_MSAA_DEPTH
            #pragma multi_compile _ WRITE_DECAL_BUFFER WRITE_RENDERING_LAYER
            #define SHADERPASS SHADERPASS_DEPTH_ONLY
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "SnowOptics.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPassDepthOnly.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="Forward" }
            ZWrite On Cull Back ZTest LEqual
            Stencil { WriteMask 3 Ref 0 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Frag
            #pragma multi_compile_fragment _ PROBE_VOLUMES_L1 PROBE_VOLUMES_L2
            #pragma multi_compile_fragment SCREEN_SPACE_SHADOWS_OFF SCREEN_SPACE_SHADOWS_ON
            #pragma multi_compile_fragment PUNCTUAL_SHADOW_LOW PUNCTUAL_SHADOW_MEDIUM PUNCTUAL_SHADOW_HIGH
            #pragma multi_compile_fragment DIRECTIONAL_SHADOW_LOW DIRECTIONAL_SHADOW_MEDIUM DIRECTIONAL_SHADOW_HIGH
            #pragma multi_compile_fragment AREA_SHADOW_MEDIUM AREA_SHADOW_HIGH
            #pragma multi_compile_fragment USE_FPTL_LIGHTLIST USE_CLUSTERED_LIGHTLIST
            #ifndef SHADER_STAGE_FRAGMENT
            #define SHADOW_LOW
            #define USE_FPTL_LIGHTLIST
            #endif
            #define SHADERPASS SHADERPASS_FORWARD
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
            #define HAS_LIGHTLOOP
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoopDef.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/LightLoop/LightLoop.hlsl"
            #include "SnowOptics.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/ShaderPass/ShaderPassForward.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZClip [_ZClip] ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma multi_compile_instancing
            #pragma fragment ShadowPixel
            #define SHADERPASS SHADERPASS_SHADOWS
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Material.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Lit/Lit.hlsl"
            #include "SnowOptics.hlsl"
            // Same position and coverage as the lit pass. The shadow atlas needs
            // no tangent, lightmap, material or fabricated per-instance colour.
            struct CastInput {
                float3 p:POSITION;
                float3 n:NORMAL;
                float4 state:COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct CastVaryings {
                float4 clipPos:SV_POSITION;
                float4 pointDepth:TEXCOORD0;
                float3 normal:TEXCOORD1;
            };
            CastVaryings ShadowVertex(CastInput v){
                UNITY_SETUP_INSTANCE_ID(v);
                CastVaryings o;
                if(_WorldStream>.5)v.p=joinDeck(v.p,v.n);
                float3 p=_WorldStream>.5?GetCameraRelativePositionWS(v.p):TransformObjectToWorld(v.p);
                o.normal=_WorldStream>.5?normalize(v.n):TransformObjectToWorldNormal(v.n);
                o.clipPos=TransformWorldToHClip(p);
                o.pointDepth=float4(p,_WorldStream>.5?joinedSnowDepth(v.state.x,v.state.y):(_SkinWind14>=0.?v.state.y:v.state.w));
                return o;
            }
            void ShadowPixel(CastVaryings v){
                FragInputs input=(FragInputs)0;
                input.positionRWS=v.pointDepth.xyz;
                input.color.a=v.pointDepth.w;
                input.tangentToWorld[2]=v.normal;
                PositionInputs pos=(PositionInputs)0;
                pos.positionSS=(uint2)v.clipPos.xy;
                SurfaceData s;BuiltinData b;
                GetSurfaceAndBuiltinData(input,float3(0,0,1),pos,s,b);
            }
            ENDHLSL
        }
    }
    Fallback Off
}