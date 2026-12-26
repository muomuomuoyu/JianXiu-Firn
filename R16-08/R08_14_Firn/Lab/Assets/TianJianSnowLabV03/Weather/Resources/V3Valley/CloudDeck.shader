Shader "TianJian/SnowLabV3/ValleyCloudDeck"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-35" }
        Pass
        {
            Name "Storm base and buried discharge"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off ZTest LEqual Cull Off
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Weather,_Center;
                float _Trial;
            CBUFFER_END
            struct A { float3 p:POSITION; };
            struct V { float4 pos:SV_POSITION; float3 local:TEXCOORD0; };
            V Vert(A a) { V o; o.local=a.p; o.pos=TransformObjectToHClip(a.p); return o; }
            float hash2(float2 p) { float3 x=frac(p.xyx*float3(.1031,.11369,.13787)); x+=dot(x,x.yzx+19.19); return frac((x.x+x.y)*x.z); }
            float noise2(float2 p) { float2 a=floor(p),f=frac(p); f=f*f*(3-2*f); return lerp(lerp(hash2(a),hash2(a+float2(1,0)),f.x),lerp(hash2(a+float2(0,1)),hash2(a+1),f.x),f.y); }
            float4 Frag(V i):SV_Target
            {
                float3 eye=TransformWorldToObject(GetCameraRelativePositionWS(_WorldSpaceCameraPos));
                float3 dir=normalize(i.local-eye);
                float2 p=dir.xz/(.30+.7*max(dir.y,.0))*3.8 - _Weather.y*float2(.0016,.00045);
                p+=float2(noise2(p*.81),noise2(p*.69+7))*.78;
                float n=.49*noise2(p)+.27*noise2(p*2.08+3)+.15*noise2(p*4.21+9)+.09*noise2(p*8.33);
                float horizon=smoothstep(.02,.43,dir.y);
                float3 base=lerp(float3(.23,.29,.34),float3(.43,.51,.56),n);
                base=lerp(float3(.30,.37,.43),base,horizon);
                float2 d=(i.local.xz-_Center.xz)*float2(.069,.051);
                float glow=exp(-dot(d,d)*.78)*(.31+n*1.24)*_Center.w;
                base+=glow*lerp(float3(.56,.82,1.10),float3(.98,.70,1.14),_Trial);
                float opacity=(.32+.54*horizon)*smoothstep(-.04,.65,_Weather.z);
                return float4(base,opacity);
            }
            ENDHLSL
        }
    }
}
