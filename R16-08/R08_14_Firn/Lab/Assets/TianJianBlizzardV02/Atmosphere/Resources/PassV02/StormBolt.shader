Shader "TianJian/BlizzardV02/Lightning"
{
    Properties { _Cloud ("In-cloud light scattering",Range(0,1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "RenderPipeline"="HDRenderPipeline" }
        Pass
        {
            Name "Discharge"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha One, Zero One
            Cull Off ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            float _TJStormFlash;
            CBUFFER_START(UnityPerMaterial)
                float _Cloud;
            CBUFFER_END
            struct A { float3 pos:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct V { float4 pos:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            V Vert(A a) { V o; o.pos=TransformObjectToHClip(a.pos); o.color=a.color; o.uv=a.uv; return o; }
            float4 Frag(V v):SV_Target
            {
                float edge = saturate(1-abs(v.uv.y * 2-1));
                float localFlash = 1-exp(-max(0,_TJStormFlash)*5);
                if (_Cloud > .5)
                {
                    float2 p=v.uv*2-1;
                    float mass=saturate(1-dot(p,p));
                    float noise=.5+.24*sin(p.x*5+2.6*sin(p.y*6))+.13*cos(p.y*15+p.x*9);
                    return float4(.64,.79,1.16,v.color.a *mass*mass*noise*localFlash);
                }
                float core = smoothstep(.66,.93,edge);
                float halo=pow(edge,1.7);
                float3 radiance=float3(.58,.88,1.48)*halo+float3(6.4,7.3,8.0)*core;
                return float4(radiance, v.color.a * edge * localFlash);
            }
            ENDHLSL
        }
    }
}
