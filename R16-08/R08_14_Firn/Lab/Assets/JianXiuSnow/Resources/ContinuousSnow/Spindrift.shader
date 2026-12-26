Shader "JianXiu/R16/Shed snow" {
 SubShader {
  Tags {"RenderPipeline"="HDRenderPipeline" "RenderType"="Transparent" "Queue"="Transparent+12"}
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
   #include "GroveMotion14.hlsl"
   uint _PerCohort,_CohortSlot;
   float _GroveStep;
   float4 _GroveWind[32];
   struct GrovePoint14 {float4 x,v;uint4 a,b,c;};
   StructuredBuffer<float4> _PacketPositions;
   StructuredBuffer<GrovePoint14> _GrovePoints;
   uint _PacketCount;
   float _Extrapolate;
   StructuredBuffer<uint> _SnowPackets;
   struct V {float4 p:SV_POSITION;float2 uv:TEXCOORD0;float3 fade:TEXCOORD1;};
   V Vert(uint id:SV_VertexID){
       V o;
       uint key=_SnowPackets[id/3];
       float4 p;float3 motion;
       if(key<_PacketCount){
           p=_PacketPositions[key];
           uint slot=key/_PerCohort;
           float age=((_CohortSlot+32u-slot)%32u+.5)*_GroveStep;
           motion=groveVelocity14(key,age,_GroveWind[slot].xy);
       }else{
           GrovePoint14 piece=_GrovePoints[key-_PacketCount];
           p=piece.x;p.w*=.0004;motion=piece.v.xyz;
       }
       float4 flight=float4(motion,grovePhase14(key));
       p.xyz-=flight.xyz*_Extrapolate;
       float2 corner=id%3==0?float2(-1,-1):id%3==1?float2(-1,3):float2(3,-1);
       float3 v=TransformWorldToView(GetCameraRelativePositionWS(p.xyz));
       float2 velocity=mul((float3x3)UNITY_MATRIX_V,flight.xyz).xy;
       float speed=length(velocity);
       float2 along=speed>.001?velocity/speed:float2(0,-1);
       float2 side=float2(-along.y,along.x);
       float radius=clamp(pow(p.w,.33333)*.72,.005,.058);
       v.xy+=side*corner.x*radius+along*corner.y*(radius+.0045*speed);
       o.p=mul(UNITY_MATRIX_P,float4(v,1));o.uv=corner;
       o.fade=float3(-v.z,saturate(p.w*41000)*.54,flight.w);
       return o;
   }
   float4 Frag(V i):SV_Target {
       float z=LinearEyeDepth(LoadCameraDepth(uint2(i.p.xy)),_ZBufferParams);
       float a=saturate((z-i.fade.x)*10)*i.fade.y*(1-smoothstep(18,36,i.fade.x));
       // Fragments separate as the parcel falls. Their orientation and
       // random split persist for the lifetime of the physical packet.
       float t=i.fade.z*6.283185;
       float2 q=i.uv;
       float f=max(length(ddx(q)),length(ddy(q)));
       float aa=min(.33,.04+f*.42);
       float2 centre=float2(.11*cos(t),.27+.11*sin(2*t));
       float2 delta=(q-centre)*float2(1.27,1.);
       float radius=.28+.093*cos(4.7*t);
       float main=1.-smoothstep(max(0.,radius-aa),radius+aa,length(delta));
       float dust=0;
       [unroll]for(int j=0;j<5;j++){
           float u=j*.23;
           float2 pos=float2(sin(t*3.1+j*9.3)*(.32+.33*u),.17-.93*u+.07*cos(t+j));
           float r=(.17-.085*u)*(.9+.25*cos(t*4.9+j));
           float2 p=(q-pos)*float2(1.37,1.);
           dust+=1.-smoothstep(max(0.,r-aa),r+aa,length(p));
       }
       // The single triangle covers [-1,1]^2. Roll feathering to zero
       // before the UV diagonal, including when projected to subpixel size.
       float edge=1.-smoothstep(.76,.998,max(abs(q.x),abs(q.y)));
       float shape=edge*saturate(.74*main+.51*dust+.17*exp2(-4*dot(q,q)));
       a*=smoothstep(.38,1.65,i.fade.x);
       return float4(float3(.79,.86,.95)*(.78+.18*shape),shape*a);
   }
   ENDHLSL
  }
 }
}
