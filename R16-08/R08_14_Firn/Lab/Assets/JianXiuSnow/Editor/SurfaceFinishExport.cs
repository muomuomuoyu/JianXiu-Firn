using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace JianXiu.Snow.Editor
{
    // Export only a physical material input. The renderer's albedo never enters this map.
    sealed class SurfaceFinishExport
    {
        readonly List<Texture2D> textures = new List<Texture2D>();
        readonly Dictionary<Texture2D,int> ids = new Dictionary<Texture2D,int>();

        internal static Texture2D Mask(Material m)
        {
            if (!m || !m.shader || !m.HasProperty("_MaskMap")) return null;
            if (m.shader.name != "HDRP/Lit" && m.shader.name != "HDRP/LitTessellation") return null;
            if (m.HasProperty("_UVBase") && Mathf.Abs(m.GetFloat("_UVBase")) > .001f) return null;
            return m.GetTexture("_MaskMap") as Texture2D;
        }

        static string F(float v) => v.ToString("R",CultureInfo.InvariantCulture);

        internal void WriteFinish(StreamWriter w, Material m)
        {
            var mask=Mask(m);
            if (!mask) return;
            if (!ids.TryGetValue(mask,out int id))
            {
                id=textures.Count;
                textures.Add(mask);
                ids.Add(mask,id);
            }
            var tile=m.GetTextureScale("_BaseColorMap");
            var off=m.GetTextureOffset("_BaseColorMap");
            float lo=m.HasProperty("_SmoothnessRemapMin") ? m.GetFloat("_SmoothnessRemapMin") : 0f;
            float hi=m.HasProperty("_SmoothnessRemapMax") ? m.GetFloat("_SmoothnessRemapMax") : 1f;
            w.Write("\"finish\":{\"map\":"+id+",\"scaleOffset\":["+F(tile.x)+","+F(tile.y)+","+F(off.x)+","+F(off.y)+
                "],\"smoothnessRange\":["+F(Mathf.Clamp01(lo))+","+F(Mathf.Clamp01(hi))+"]},");
        }

        static string Wrap(TextureWrapMode mode)
        {
            switch (mode)
            {
                case TextureWrapMode.Mirror: return "mirror";
                case TextureWrapMode.MirrorOnce: return "mirrorOnce";
                case TextureWrapMode.Clamp: return "clamp";
                default: return "repeat";
            }
        }

        internal void WriteMaps(StreamWriter w)
        {
            w.Write(",\"surfaceMaps\":[");
            for (int i=0;i<textures.Count;i++)
            {
                if(i!=0) w.Write(',');
                var texture=textures[i];
                float scale=Mathf.Min(1f,256f / Mathf.Max(texture.width,texture.height));
                int width=Mathf.Max(1,Mathf.RoundToInt(texture.width*scale));
                int height=Mathf.Max(1,Mathf.RoundToInt(texture.height*scale));
                var previous=RenderTexture.active;
                var target=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
                Texture2D pixels=null;
                try
                {
                    Graphics.Blit(texture,target);
                    RenderTexture.active=target;
                    pixels=new Texture2D(width,height,TextureFormat.RGBA32,false,true);
                    pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    var rgba=pixels.GetRawTextureData<Color32>();
                    var alpha=new byte[width*height];
                    for(int k=0;k<alpha.Length;k++) alpha[k]=rgba[k].a;
                    w.Write("{\"width\":"+width+",\"height\":"+height+",\"wrapU\":\""+Wrap(texture.wrapModeU)+
                        "\",\"wrapV\":\""+Wrap(texture.wrapModeV)+"\",\"alpha8\":\""+Convert.ToBase64String(alpha)+"\"}");
                }
                finally
                {
                    RenderTexture.active=previous;
                    if (pixels) UnityEngine.Object.DestroyImmediate(pixels);
                    RenderTexture.ReleaseTemporary(target);
                }
            }
            w.Write(']');
        }
    }
}
