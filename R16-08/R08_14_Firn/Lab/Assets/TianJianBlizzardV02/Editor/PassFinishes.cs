using System;
using UnityEditor;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02.Editor
{
    // Touch only the mountain pass set's own PBR materials and sky profile.
    internal static class PassFinishes
    {
        const string Folder=BlizzardLabAssets.Root+"/Lab/Finishes/";
        struct Maps
        {
            public Texture2D color,normal,mask;
            public Maps(string stone)
            {
                color=Load(stone+" Color",TextureImporterType.Default,true);
                normal=Load(stone+" Normal",TextureImporterType.NormalMap,false);
                mask=Load(stone+" Mask",TextureImporterType.Default,false);
            }
        }

        static Texture2D Load(string name,TextureImporterType type,bool srgb)
        {
            string path=Folder+name+".png";
            var settings=AssetImporter.GetAtPath(path) as TextureImporter;
            if(!settings)
                throw new InvalidOperationException("Missing mountain pass finish: "+path);
            bool mask= name.EndsWith(" Mask",StringComparison.Ordinal);
            // HDRP smoothness is the mask texture's alpha. Preserve it as linear data.
            if(settings.textureType!=type || settings.sRGBTexture!=srgb || !settings.mipmapEnabled ||
               settings.wrapMode!=TextureWrapMode.Repeat || settings.anisoLevel!=6 ||
               (mask && settings.alphaSource!=TextureImporterAlphaSource.FromInput))
            {
                settings.textureType=type;
                settings.sRGBTexture=srgb;
                settings.mipmapEnabled=true;
                settings.wrapMode=TextureWrapMode.Repeat;
                settings.anisoLevel=6;
                settings.alphaSource=TextureImporterAlphaSource.FromInput;
                settings.alphaIsTransparency=false;
                settings.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static void SetFinish(string name,Maps maps,Color tint,float normalAmount,float tiling,bool worldProjected)
        {
            string path=BlizzardLabAssets.Data+"/"+name+".mat";
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!material || material.shader.name!="HDRP/Lit")
                throw new InvalidOperationException("Expected HDRP/Lit material at "+path);
            material.SetTexture("_BaseColorMap",maps.color);
            material.SetTexture("_NormalMap",maps.normal);
            material.SetTexture("_MaskMap",maps.mask);
            material.SetColor("_BaseColor",tint);
            material.SetFloat("_NormalMapSpace",0);
            material.SetFloat("_NormalScale",normalAmount);
            material.SetFloat("_Metallic",0);
            material.SetFloat("_MetallicRemapMin",0);
            material.SetFloat("_MetallicRemapMax",0);
            material.SetFloat("_SmoothnessRemapMin",0);
            material.SetFloat("_SmoothnessRemapMax",1);
            material.SetFloat("_UVBase",worldProjected?5:0); // HDRP UVBaseMapping.Triplanar / UV0
            material.SetFloat("_TexWorldScale",tiling);
            material.SetTextureScale("_BaseColorMap",Vector2.one);
            HDShaderUtils.ResetMaterialKeywords(material);
            EditorUtility.SetDirty(material);
        }

        public static void Apply()
        {
            if(Application.isPlaying || SceneManager.GetActiveScene().path!=BlizzardLabAssets.ScenePath) return;
            var cedar=new Maps("Cedar");
            var granite=new Maps("Granite");
            var kiln=new Maps("Kiln glaze");
            SetFinish("Weathered cedar",cedar,Color.white,.58f,1f,false);
            SetFinish("Carved granite",granite,Color.white,.73f,1.3f,true);
            SetFinish("Mountain shale",granite,new Color(.62f,.70f,.76f),.86f,.76f,true);
            SetFinish("Glazed roof tile",kiln,Color.white,.71f,1.6f,true);
            var profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(BlizzardLabAssets.Data+"/PassSky.asset");
            if(!profile) throw new InvalidOperationException("Missing mountain pass sky profile.");
            if(!profile.TryGet<ColorAdjustments>(out var grade))
            {
                grade=profile.Add<ColorAdjustments>(false);
                grade.name="Pass exposure and contrast";
                AssetDatabase.AddObjectToAsset(grade,profile);
            }
            grade.postExposure.Override(-.17f);
            grade.contrast.Override(6f);
            grade.saturation.Override(-4f);
            EditorUtility.SetDirty(grade);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }
    }
}
