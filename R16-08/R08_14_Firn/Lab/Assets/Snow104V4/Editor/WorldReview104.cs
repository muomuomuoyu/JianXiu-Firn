using UnityEngine;
using System.IO;
using System.Collections;
namespace JianXiu.Snow104.Editor{
    internal static class WorldReview104{
        public static IEnumerator Run(Dynamic104 d,Inspection104 v,string dir,string prefix){
            var rt=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            rt.Create();var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            var old=v.eye.targetTexture;v.eye.targetTexture=rt;
            try{
                foreach(string t in new[]{"75.4","387.4","435.6","450"}){
                    string file=Path.Combine(dir,"live-"+t+".bin");
                    if(!File.Exists(file))continue;
                    d.Replay(file);v.Visibility(true,false);
                    string stem=Path.Combine(dir,prefix+"-"+t);
                    d.Dump(stem+".depth");
                    foreach(int preset in t=="75.4"?new[]{12,13,10}:t=="450"?new[]{0,12,10}:new[]{9,10,12,13,15,16,17}){
                        v.Select(preset);
                        bool compare=t=="450"||t=="75.4"&&preset==13;
                        if(compare){
                            d.AllowReuse(false);
                            for(int j=0;j<5;j++)yield return null;
                            var previous=RenderTexture.active;RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply(false);RenderTexture.active=previous;
                            File.WriteAllBytes(stem+"-"+preset+"-direct.png",tex.EncodeToPNG());
                            d.AllowReuse(true);
                        }
                        for(int j=0;j<6;j++)yield return null;
                        if(compare)Debug.Log("104 cached "+d.Reusing+" preset "+preset);
                        var prev=RenderTexture.active;RenderTexture.active=rt;
                        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply(false);RenderTexture.active=prev;
                        File.WriteAllBytes(stem+"-"+preset+".png",tex.EncodeToPNG());
                    }
                    Debug.Log("104 world replay "+t);
                }
            }finally{
                v.eye.targetTexture=old;rt.Release();Object.Destroy(rt);Object.Destroy(tex);
                v.Select(0);v.Visibility(true,true);d.freeze=false;d.Weather(false);
            }
        }
    }
}