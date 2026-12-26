Shader "Hidden/JianXiu/OpaqueMaterialRestore"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry-10" "RenderType"="HDLitShader" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        Texture2D<float> _EyeZ;
        Texture2D<float4> _Surface0,_Surface1,_Surface2,_Surface3,_Surface4;
        float4 Vert(uint i:SV_VertexID):SV_POSITION{return GetFullScreenTriangleVertexPosition(i);}
        float Depth(int2 p){float d=_EyeZ.Load(int3(p,0));clip(d-1e-9);return d;}
        ENDHLSL
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            Cull Off ZWrite On ZTest LEqual
            Stencil { WriteMask 8 Ref 8 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CopyDepth
            void CopyDepth(float4 p:SV_POSITION,out float d:SV_Depth,out float4 n:SV_Target0){
                d=Depth(p.xy);n=_Surface1.Load(int3(p.xy,0));
            }
            ENDHLSL
        }
        Pass
        {
            Name "GBuffer"
            Tags { "LightMode"="GBuffer" }
            Cull Off ZWrite On ZTest LEqual
            Stencil { WriteMask 11 Ref 10 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Restore
            void Restore(float4 p:SV_POSITION,out float d:SV_Depth,out float4 a:SV_Target0,
                out float4 b:SV_Target1,out float4 c:SV_Target2,out float4 e:SV_Target3,out float4 layers:SV_Target4){
                int3 k=int3(p.xy,0);d=Depth(k.xy);
                a=_Surface0.Load(k);b=_Surface1.Load(k);c=_Surface2.Load(k);e=_Surface3.Load(k);layers=_Surface4.Load(k);
            }
            ENDHLSL
        }
    }
}
