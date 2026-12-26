Shader "JianXiu/Weather/PowderContactFilm"
{
    Properties
    {
        [HideInInspector] _RimeOptics14("Pinned snow",Float)=0
        [HideInInspector] _GraphEnabled("Graph ownership",Float)=0
        [HideInInspector] _GraphFloor("Floor supports",2D)="black" {}
        [HideInInspector] _GraphRoof("Roof strata",2D)="black" {}
        [HideInInspector] _GraphLocal("Local chart subset",Vector)=(0,0,0,0)
        [HideInInspector] _VistaHorizon("Vista horizon smoothing",Float)=0
        [HideInInspector] _VerticalFilm14("Lab ablation",Float)=0
        [HideInInspector] _OwnDepth14("Keep nearest snow interface",Float)=0
        [HideInInspector] _ContactJoin("Powder contact join (m)",Float)=.01
        [HideInInspector] _SurfaceType("Surface",Float)=1
        [HideInInspector] _BlendMode("Blend",Float)=0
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
    #define _SURFACE_TYPE_TRANSPARENT 1
    #define JX_POWDER_CONTACT 1
    #define _ENABLE_FOG_ON_TRANSPARENT 1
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
        Tags { "RenderPipeline"="HDRenderPipeline" "RenderType"="HDLitShader" "Queue"="Transparent" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="Forward" }
            ZWrite [_OwnDepth14] Cull Back ZTest LEqual
            Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha
            
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Frag
            #pragma shader_feature_local_fragment _ JX_PROBE_VISTA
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
    }
    Fallback Off
}