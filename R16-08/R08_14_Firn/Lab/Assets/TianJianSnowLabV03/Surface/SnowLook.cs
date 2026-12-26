using System;
using System.Collections.Generic;
using UnityEngine;

namespace TianJian.SnowLabV3
{
    public static class SnowLook
    {
        static readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        static Texture2D grains;
        public static Material Material(string state)
        {
            string key=(state??"loose").ToLowerInvariant();
            if(materials.TryGetValue(key,out var current) && current) return current;
            var shader=Resources.Load<Shader>("TJSnowV3/GrainHDRP");
            if(!shader)throw new InvalidOperationException("V0.3 snow HDRP shader is missing");
            var material=new Material(shader){name="Snow · "+key,enableInstancing=true};
            if(!grains)
            {
                var bytes=Resources.Load<TextAsset>("TJSnowV3/sintered-grains");
                if(!bytes)throw new InvalidOperationException("Sintered ice microstructure is missing");
                grains=new Texture2D(512,512,TextureFormat.RGBA32,true,true){name="Ice grain microgeometry",anisoLevel=6,filterMode=FilterMode.Trilinear};
                grains.SetPixelData(bytes.bytes,0);
                grains.Apply(true,true);
            }
            material.SetTexture("_Grains",grains);
            material.SetFloat("_Packed",key=="packed"?.86f:key=="ice"?.80f:key=="clump"?.31f:0);
            material.SetFloat("_Crust",key=="wind"?.88f:key=="edge"?.48f:key=="clump"?.44f:.09f);
            material.SetFloat("_Ice",key=="ice"?.92f:0);
            material.SetFloat("_UseState",key=="patch"?1:0);
            materials[key]=material;
            return material;
        }
    }
}
