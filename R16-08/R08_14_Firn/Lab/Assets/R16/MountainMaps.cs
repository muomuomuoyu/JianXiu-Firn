using UnityEngine;
namespace JianXiu.R16 {
    // Bake world-continuous strata at a higher density than the geometry.
    internal static class MountainMaps {
        public static RenderTexture Bake(Texture2D shade,Vector3[] points,Vector3[] normals,int side){
            var target=new RenderTexture(side*4,side*4,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name="林线 · 山体与风蚀岩层",enableRandomWrite=true,useMipMap=true,autoGenerateMips=false,
                anisoLevel=4,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp};
            target.Create();
            var bake=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/Mountain"));
            using var p=new ComputeBuffer(points.Length,12);
            using var n=new ComputeBuffer(normals.Length,12);
            p.SetData(points);n.SetData(normals);
            int k=bake.FindKernel("Bake");
            bake.SetInt("N",side);
            bake.SetBuffer(k,"Points",p);bake.SetBuffer(k,"Normals",n);
            bake.SetTexture(k,"Shade",shade);bake.SetTexture(k,"Tint",target);
            bake.Dispatch(k,(side*4+7)/8,(side*4+7)/8,1);
            target.GenerateMips();Object.Destroy(bake);
            return target;
        }
    }
}
