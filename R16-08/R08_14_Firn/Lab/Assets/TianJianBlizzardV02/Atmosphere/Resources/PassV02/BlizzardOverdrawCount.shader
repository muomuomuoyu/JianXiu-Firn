Shader "Hidden/TianJian/BlizzardV02/Geometry Count"
{
    SubShader
    {
        Pass
        {
            Blend One One
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            float4x4 _ProbeVP;
            float4 Vert(float3 world : POSITION) : SV_POSITION { return mul(_ProbeVP,float4(world,1)); }
            float Frag() : SV_Target { return 1.0; }
            ENDHLSL
        }
    }
}
