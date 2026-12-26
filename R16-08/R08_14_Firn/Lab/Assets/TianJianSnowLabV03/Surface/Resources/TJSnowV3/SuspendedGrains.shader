Shader "TianJian/SnowLabV3/SuspendedGrains"
{
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="HDRenderPipeline" }
  Pass
  {
   Tags { "LightMode"="ForwardOnly" }
   Blend SrcAlpha OneMinusSrcAlpha, Zero One
   Cull Off ZWrite Off ZTest LEqual
   HLSLPROGRAM
   #pragma target 4.5
   #pragma vertex Vert
   #pragma fragment Frag
   #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
   #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
   struct A{float3 p:POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
   struct V{float4 p:SV_POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
   V Vert(A i){V o;o.p=TransformWorldToHClip(TransformObjectToWorld(i.p));o.color=i.color;o.uv=i.uv;return o;}
   float4 Frag(V i):SV_Target
   {
    float2 s=i.uv*2-1;
    float radial=saturate(1-dot(s,s));
    float lobe=.6+.4*sin(11*s.x+5*s.y)*sin(9*s.y-3*s.x);
    return float4(i.color.rgb,i.color.a*radial*radial*lobe);
   }
   ENDHLSL
  }
 }
}
