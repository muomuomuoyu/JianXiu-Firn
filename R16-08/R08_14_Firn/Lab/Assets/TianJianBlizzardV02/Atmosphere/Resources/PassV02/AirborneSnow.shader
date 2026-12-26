Shader "TianJian/BlizzardV02/AirborneSnow"
{
    Properties
    {
        _Mist ("Powder and mist", Range(0,1)) = 0
        [HideInInspector] _LayerKind ("Particle family", Float) = 0
    }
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
                float _Mist, _LayerKind;
            CBUFFER_END
            float _TJStormFlash;
            float4 _TJBlizzardAir;
            float4 _TJWeatherFocus;
            float4x4 _TJShelterMatrices[12];
            float4 _TJShelterBounds[12];
            int _TJShelterCount;
            struct Attributes { float3 pos:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Varyings { float4 position:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float2 phase:TEXCOORD1; float depth:TEXCOORD2; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 rel = TransformObjectToWorld(v.pos);
                float3 world = GetAbsolutePositionWS(rel);
                o.position = TransformWorldToHClip(rel);
                o.uv = v.uv;
                o.phase = world.xz*.066+world.y*.081;
                o.depth = -TransformWorldToView(rel).z;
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
            float hash21(float2 p)
            {
                float3 q=frac(p.xyx*float3(.1031,.1030,.0973));
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z);
            }
            float noise2(float2 p)
            {
                float2 cell=floor(p),f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash21(cell),hash21(cell+float2(1,0)),f.x),
                            lerp(hash21(cell+float2(0,1)),hash21(cell+1),f.x),f.y);
            }
            float4 Frag(Varyings i):SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float form=_LayerKind;
                float profile=0;
                float tone=1;
                if (_Mist<.5 && form<.5)
                {
                    // Irregular core, feathered leading edge and a faint tail along the stretched quad.
                    float seed=i.color.r*29;
                    if(form<-.5)
                    {
                        // Keep the fine, numerous particles in the near field. A smaller
                        // minority have enough screen area to read as defocused large flakes.
                        float cohort=frac(i.color.r*73.183+i.color.b*35.717);
                        float size=lerp(.60,1.0,cohort*cohort);
                        p/=size;
                    }
                    p.x+=.10*sin(p.y*6+seed)*(1-p.y*p.y);
                    float r=dot(p,p);
                    profile=saturate(1-r)*lerp(.72,1.0,cos(p.y*3+seed)*.5+.5);
                    profile=profile*(.64+.65*profile);
                    tone=1.19;
                }
                else
                {
                    // An advected density field breaks a sheet into overlapping eddies and fingers.
                    float2 uv=i.uv;
                    float time=_Time.y;
                    float strata=form>2.5 && form<3.5 ? 2.8 : 1.1;
                    float2 domain=uv*float2(4.0,3.8*strata)+i.phase;
                    domain+=float2(-time*.22,time*.06);
                    float distortion=noise2(domain*.62+17.1);
                    float baseDensity=noise2(domain+float2(.7,1.4)*distortion);
                    float detail=noise2(domain*2.35+baseDensity*1.6);
                    float fringe=noise2(domain*5.7+float2(time*.23,detail));
                    float mass=baseDensity*.55+detail*.32+fringe*.13;
                    float radial=saturate(1-dot(p,p));
                    float billow=smoothstep(.19,.68,radial+(mass-.5)*.49);
                    if(form>0.5 && form<1.5)
                    {
                        // Thin, broken wisps skim the surface; their long axis follows particle velocity.
                        profile=billow*smoothstep(.31,.67,mass)*(.55+.55*fringe);
                    }
                    else
                    {
                        profile=billow*smoothstep(.29,.77,mass);
                    }
                    tone=lerp(.65,1.18,mass);
                    float sceneDepth=LinearEyeDepth(LoadCameraDepth(uint2(i.position.xy)),_ZBufferParams);
                    profile*=unity_OrthoParams.w>.5 ? 1 : saturate((sceneDepth-i.depth)/(form>2.5 && form<3.5 ? 1.8 : .24));
                }
                float air=exp(-max(i.depth,0)*_TJBlizzardAir.x*.46);
                float nearFade=form<-.5 ? smoothstep(.60,2.1,i.depth) : smoothstep(.15,.83,i.depth);
                float alpha=profile*i.color.a*nearFade*lerp(.46,1,air);
                clip(alpha-.003);
                float3 color=lerp(float3(.55,.65,.76),i.color.rgb,air)*tone;
                return float4(color*(1.12+_TJStormFlash*2.45),alpha);
            }
            ENDHLSL
        }
    }
}
