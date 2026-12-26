Shader "TianJian/SnowLabV3/GroundDrift"
{
    Properties { _DensityTex ("Saltation eddies", 3D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "RenderType"="Transparent" "Queue"="Transparent-5" }
        Pass
        {
            Name "Depth-limited ground snow transport"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            Cull Front ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Weather,_Arc,_Lee,_Pavilion,_PavilionHalf;
            CBUFFER_END
            #include "PavilionExposure.hlsl"
            TEXTURE3D(_DensityTex);
            SAMPLER(sampler_DensityTex);
            struct A { float3 p:POSITION; };
            struct V { float4 pos:SV_POSITION;float3 local:TEXCOORD0; };
            V Vert(A a) { V o;o.pos=TransformObjectToHClip(a.p);o.local=a.p;return o; }
            float4 Frag(V i):SV_Target
            {
                float3 eye=TransformWorldToObject(GetCameraRelativePositionWS(_WorldSpaceCameraPos));
                float3 ray=normalize(i.local-eye);
                float3 inv=rcp(ray+1.0e-6);
                float3 a=(float3(-20,-.5,-13)-eye)*inv,b=(float3(20,2.5,25)-eye)*inv;
                float3 mi=min(a,b),ma=max(a,b);
                float start=max(0,max(max(mi.x,mi.y),mi.z)),end=min(min(ma.x,ma.y),ma.z);
                float3 rel=TransformObjectToWorld(i.local);
                float rayZ=-TransformWorldToView(rel).z/max(length(i.local-eye),.01);
                float opaqueDepth=LinearEyeDepth(LoadCameraDepth(uint2(i.pos.xy)),_ZBufferParams);
                end=min(end,opaqueDepth/max(.025,rayZ));
                if(end<=start || _Weather.z<.03) discard;
                float stepSize=min(end-start,31)/7;
                float sampleOffset=frac(dot(floor(i.pos.xy),float2(.7548777,.5698403)));
                float integral=0;
                [unroll] for(int j=0;j<7;j++)
                {
                    float3 p=eye+ray*(start+(j+.18+.60*sampleOffset)*stepSize);
                    float3 adv=p-float3(_Weather.y*.59,0,_Weather.y*.089);
                    float roll=sin(adv.x*.55+adv.z*.52+_Weather.x*.31);
                    float3 uv=float3(adv.x*.073,p.y*.46+.10*roll,adv.z*.155+.057*sin(adv.x*.46));
                    float mass=SAMPLE_TEXTURE3D_LOD(_DensityTex,sampler_DensityTex,uv,0).r;
                    float pavilion=PavilionExposure(p,_Pavilion.xyz,_PavilionHalf.xyz);
                    if(pavilion<.99)
                    {
                        float2 sheltered=p.xz-float2(_Weather.y*.15,_Weather.y*.024);
                        float slowMass=SAMPLE_TEXTURE3D_LOD(_DensityTex,sampler_DensityTex,float3(sheltered.x*.073,p.y*.46+.04*roll,sheltered.y*.155),0).r;
                        mass=lerp(slowMass,mass,pavilion);
                    }
                    float billow=.13+.87*mass*mass;
                    float height=p.y-.045-.055*sin(p.x*.31-p.z*2.35);
                    float profile=exp(-max(0,height)*(.9+2.6*(1-mass)))*smoothstep(-.19,.023,height);
                    profile*=1-smoothstep(.35+billow,.60+billow+.27*_Weather.w,height);
                    float3 lee=p-_Lee.xyz;
                    float quiet=smoothstep(-1.5,.9,lee.x)*(1-smoothstep(2,8,lee.x))*(1-smoothstep(.7,2.45,abs(lee.z-.13*lee.x)));
                    float boundsFade=(1-smoothstep(16,20,abs(p.x)))*smoothstep(-13,-9,p.z)*(1-smoothstep(18,25,p.z));
                    integral+=profile*billow*boundsFade*(1-.83*quiet)*pavilion;
                }
                float alpha=(1-exp(-integral*stepSize*(.105+.074*_Weather.w)*_Weather.z*_Weather.z))*.70;
                clip(alpha-.003);
                float3 color=lerp(float3(.51,.61,.70),float3(.75,.82,.87),saturate(integral*.27));
                return float4(color+_Arc.x*float3(.38,.47,.66),alpha);
            }
            ENDHLSL
        }
    }
}
