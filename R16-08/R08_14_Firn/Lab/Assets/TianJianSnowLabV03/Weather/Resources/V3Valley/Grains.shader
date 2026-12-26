Shader "TianJian/SnowLabV3/ValleyGrains"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "Airborne and saltating grain"
            Tags { "LightMode"="ForwardOnly" }
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Weather, _Arc, _Lee, _Pavilion, _PavilionHalf;
            CBUFFER_END
            #include "PavilionExposure.hlsl"
            struct A { float3 seed:POSITION; float2 corner:TEXCOORD0; float2 style:TEXCOORD1; };
            struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float4 tone:TEXCOORD1; };
            V Vert(A a)
            {
                V o;
                float t=_Weather.x,travel=_Weather.y,force=_Weather.z,r=a.style.x;
                float layer=a.style.y;
                float3 size=layer<.5 ? float3(24,5.3,18) : layer<1.5 ? float3(37,13,31) : float3(67,20,45);
                float3 start=layer<.5 ? float3(-12,-.20,-10) : layer<1.5 ? float3(-18.5,-.35,-4) : float3(-33.5,-.5,11);
                float fall=(.56+r*.85)*t;
                float3 q=start+size*frac(a.seed+float3(travel/size.x*(.72+.29*r),-fall/size.y,travel*.13/size.z));
                q.x+=.51*sin(q.z*.31+t*1.22+r*14);
                q.z+=.40*sin(q.x*.62+q.z*.19+t*1.07);
                float swirl=sin(q.x*.57+q.z*.39-t*1.19+r*5);
                q.y+=.21*swirl + .15*cos(t*1.8+r*16);
                float radius=lerp(.009,.032,r*r)*lerp(1,1.74,saturate(layer*.65));
                float alpha=lerp(.54,.91,r);
                if (layer>2.5)
                {
                    // Wind picks grains up, carries them around shallow coherent rotors and returns them to the surface.
                    q.x=-18 + 36*frac(a.seed.x+travel*(.030+.011*r));
                    q.z=-6.8+22*frac(a.seed.z+travel*.006) + .43*sin(q.x*.82+q.z*.26-t);
                    float filaments=sin(q.x*.25-q.z*.8-.14*travel+1.5*sin(q.z*.84))*.5+.5;
                    float hop=frac(a.seed.y*4.2 + t*(.9+.49*r)+.11*sin(q.z*.67+t));
                    q.y=.035+(4*hop*(1-hop))*(.08+filaments*filaments*(.66+.20*_Weather.w));
                    radius=lerp(.008,.024,r);
                    alpha*=.36+.64*filaments;
                }
                q=PavilionGrainPath(q,_Pavilion.xyz,_PavilionHalf.xyz);
                float3 lee=q-_Lee.xyz;
                float shelter=smoothstep(-1.5,.9,lee.x)*(1-smoothstep(2,8,lee.x))
                    *(1-smoothstep(.7,2.45,abs(lee.z-.13*lee.x)))*(1-smoothstep(.85,2.7,lee.y));
                float3 w=TransformObjectToWorld(q);
                float3 v=TransformWorldToView(w);
                float depth=-v.z;
                float angle=t*(1.2+r)+a.seed.z*31;
                float sn,cs; sincos(angle,sn,cs);
                float2 corner=mul(float2x2(cs,-sn,sn,cs), a.corner*float2(1,.79+.21*a.seed.x));
                v.xy+=corner*radius;
                o.pos=mul(UNITY_MATRIX_P,float4(v,1));
                o.uv=a.corner;
                float vis=smoothstep(.62,1.5,depth)*exp(-max(depth,0)*_Arc.z*.38);
                float building=PavilionExposure(q,_Pavilion.xyz,_PavilionHalf.xyz);
                o.tone=float4(r,alpha*vis*(1-.88*shelter)*building*saturate((force+.085-r*.42)*3),r*37,depth);
                return o;
            }
            float4 Frag(V i):SV_Target
            {
                float r=length(i.uv);
                float edge=.91 + .045*sin(3*atan2(i.uv.y,i.uv.x)+i.tone.z);
                float feather=.24+fwidth(r)*.65;
                float alpha=saturate((edge-r)/max(.02,feather))*i.tone.y;
                clip(alpha-.009);
                float3 snow=lerp(float3(.45,.55,.65),float3(.88,.93,.97),i.tone.x);
                snow+=_Arc.x*lerp(float3(.44,.67,1),float3(.89,.71,.99),_Arc.y);
                return float4(snow,alpha);
            }
            ENDHLSL
        }
    }
}
