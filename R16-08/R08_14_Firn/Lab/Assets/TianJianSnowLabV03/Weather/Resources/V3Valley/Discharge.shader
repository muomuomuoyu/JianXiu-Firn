Shader "TianJian/SnowLabV3/ValleyDischarge"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+12" }
        Pass
        {
            Name "Atmospheric discharge core and halo"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha One, Zero One
            ZWrite Off ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Pulse;
            CBUFFER_END
            struct A { float3 p:POSITION; float2 uv:TEXCOORD0; float4 c:COLOR; };
            struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float alpha:TEXCOORD1; };
            V Vert(A a) { V o; o.pos=TransformObjectToHClip(a.p); o.uv=a.uv; o.alpha=a.c.a; return o; }
            float4 Frag(V i):SV_Target
            {
                float x=abs(2*i.uv.y-1);
                float core=exp(-x*x*142), halo=exp(-x*x*4.9);
                float density=.73+.13*sin(i.uv.x*11+_Pulse.z)+.1*sin(i.uv.x*29);
                float3 color=lerp(float3(.45,.71,1),float3(.84,.59,1.08),_Pulse.y)*halo*.38+float3(2.4,2.60,2.85)*core;
                return float4(color,_Pulse.x*density*i.alpha*(1-smoothstep(.70,1.0,x)));
            }
            ENDHLSL
        }
    }
}
