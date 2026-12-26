Shader "JianXiu/R16/Blowing snow" {
 SubShader {
  Tags {"RenderPipeline"="HDRenderPipeline" "RenderType"="Transparent" "Queue"="Transparent+10"}
  Pass {
   Tags {"LightMode"="ForwardOnly"}
   Cull Off ZWrite Off ZTest LEqual
   Blend SrcAlpha OneMinusSrcAlpha, Zero One
   HLSLPROGRAM
   #pragma target 4.5
   #pragma vertex Vert
   #pragma fragment Frag
   #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
   #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
   struct Input { float3 pos:POSITION; float4 tint:COLOR; float2 uv:TEXCOORD0; };
   struct Interp { float4 clip:SV_POSITION; float4 tint:COLOR; float2 uv:TEXCOORD0; float depth:TEXCOORD1; };
   Interp Vert(Input v){
       Interp o;
       float3 p=TransformObjectToWorld(v.pos);
       o.clip=TransformWorldToHClip(p);
       o.depth=-TransformWorldToView(p).z;
       o.uv=v.uv*2.-1.;
       o.tint=v.tint;
       return o;
   }
   float4 Frag(Interp i):SV_Target {
       float2 p=i.uv;
       float scene=LinearEyeDepth(LoadCameraDepth(uint2(i.clip.xy)),_ZBufferParams);
       float soft=saturate((scene-i.depth)/.045)*smoothstep(.18,.95,i.depth);
       float footprint=max(length(ddx(p)),length(ddy(p)));
       float detail=1.-smoothstep(.085,.62,footprint);
       float nearLens=1.-smoothstep(.54,2.7,i.depth);
       float twist=frac(i.tint.r*83.37+i.tint.g*71.91)*6.283185;
       float2 a=float2(cos(twist),sin(twist));
       float2 q=float2(dot(a,p),dot(float2(-a.y,a.x),p));
       // Several partially fused crystals in the velocity-aligned footprint.
       float core=dot(q*float2(1.19,1.61),q*float2(1.19,1.61));
       float2 b=q-float2(.225,.30),c=q+float2(.26,.17);
       float joins=min(core,min(dot(b,b)*7.2,dot(c,c)*5.6));
       float coverage=1.-smoothstep(.04,1.,lerp(dot(p,p),joins,detail*(1.-nearLens)));
       // Integrate a tapered streak across the shutter, softening large
       // defocused crystals without enlarging distant flakes.
       float streakAlpha=exp2(-5.3*p.x*p.x-2.7*p.y*p.y);
       coverage=lerp(coverage,streakAlpha,.36+.22*(1.-detail));
       float fade=exp2(-.032*max(0.,i.depth-4.));
       coverage=lerp(coverage,exp2(-3.9*dot(p,p)),nearLens);
       float alpha=soft*coverage*i.tint.a*fade*lerp(1.,.19,nearLens);
       return float4(i.tint.rgb*lerp(.76,1.03,coverage),alpha);
   }
   ENDHLSL
  }
 }
}
