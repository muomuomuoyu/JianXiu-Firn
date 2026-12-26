Shader "TianJian/Blizzard/AirborneSnow"
{
    Properties { _Mist ("Powder and mist", Range(0,1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="HDRenderPipeline" }
        Pass
        {
            Name "AirborneSnow"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            Cull Off ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Mist;
            CBUFFER_END
            float _TJStormFlash;
            float4 _TJWeatherFocus;
            float4x4 _TJShelterMatrices[12];
            float4 _TJShelterBounds[12];
            int _TJShelterCount;
            struct Attributes { float3 pos:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Varyings { float4 position:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 phase:TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 rel = TransformObjectToWorld(v.pos);
                float3 world = GetAbsolutePositionWS(rel);
                o.position = TransformWorldToHClip(rel);
                o.uv = v.uv;
                o.phase = world.xz * .19;
                o.color = v.color;
                float d = length(world - _TJWeatherFocus.xyz);
                o.color.a *= 1 - smoothstep(_TJWeatherFocus.w * .8, _TJWeatherFocus.w, d);
                [loop] for (int i=0; i<_TJShelterCount; i++)
                {
                    float3 local = mul(_TJShelterMatrices[i], float4(world,1)).xyz;
                    float3 edge = _TJShelterBounds[i].xyz - abs(local);
                    o.color.a *= lerp(1, _TJShelterBounds[i].w, saturate(min(min(edge.x,edge.z)*5,edge.y*30)));
                }
                return o;
            }
            float4 Frag(Varyings i):SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float shape = saturate(1 - dot(p,p));
                float grain = .63 + .20*sin(5*p.x+i.phase.x+2*sin(4*p.y)) + .15*cos(9*p.y+i.phase.y);
                float alpha = lerp(smoothstep(.04,.77,shape), shape*shape*grain, _Mist) * i.color.a;
                clip(alpha - .003);
                return float4(i.color.rgb * (.62 + _TJStormFlash * 1.65), alpha);
            }
            ENDHLSL
        }
    }
}
