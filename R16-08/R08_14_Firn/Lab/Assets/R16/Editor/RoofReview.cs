using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
[InitializeOnLoad]
public static class RoofReview {
    public const string Original="Assets/JianXiuSnow/104 藏经阁 · 通用积雪实测.unity";
    const string Scene="Assets/R16/原瓦与薄雪对照.unity";
    [MenuItem("JianXiu/R16/原瓦与薄雪对照")]
    public static void Open(){
        if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(Scene);
        EditorApplication.isPlaying=true;
    }
    static RoofLab Prepare(){
        var scene=EditorSceneManager.OpenScene(Original);
        var gallery=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>();
        var lab=new GameObject("第四重檐 · 积雪光学实验").AddComponent<RoofLab>();
        lab.source=gallery.source;
        lab.sun=UnityEngine.Object.FindFirstObjectByType<Light>();
        UnityEngine.Object.DestroyImmediate(gallery.region.gameObject);
        UnityEngine.Object.DestroyImmediate(gallery.gameObject);
        if(!EditorSceneManager.SaveScene(scene,Scene,true))throw new IOException(Scene);
        return lab;
    }
    static RoofReview(){
        EditorApplication.playModeStateChanged+=s=>{
            if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool("Snow08.Roof",false)){
                SessionState.EraseBool("Snow08.Roof");
                var lab=UnityEngine.Object.FindFirstObjectByType<RoofLab>();
                lab.StartCoroutine(RenderShots(lab));
            }
        };
    }
    public static void Render(){
        Prepare();
        EditorSceneManager.OpenScene(Scene);
        SessionState.SetBool("Snow08.Roof",true);
        EditorApplication.isPlaying=true;
    }
    static System.Collections.IEnumerator RenderShots(RoofLab lab){
        ShaderUtil.allowAsyncCompilation=false;
        yield return null;
        var camera=lab.Eye;
        var dir=Path.GetFullPath("../HDRP");
        Directory.CreateDirectory(dir);
        var rt=new RenderTexture(2048,1276,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();camera.targetTexture=rt;camera.aspect=1024f/638;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false,false);
        System.Collections.IEnumerator Shot(string name,int mode,int state,bool guide,bool bare,bool second=false,bool rot=false){
            lab.SetView(mode,state,guide,bare,second,rot);
            for(int j=0;j<(name=="bare"?15:4);j++)yield return null;
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
            tex.Apply(false);
            RenderTexture.active=null;
            // XPM uses right = up x eyeOffset. Unity views have the opposite horizontal axis.
            // Export XPM pixel coordinates for the original signed scan lines.
            var raw=tex.GetPixelData<byte>(0);
            for(int y=0;y<rt.height;y++)for(int x=0;x<rt.width/2;x++){
                int a=(y*rt.width+x)*3,b=(y*rt.width+rt.width-1-x)*3;
                for(int c=0;c<3;c++){var v=raw[a+c];raw[a+c]=raw[b+c];raw[b+c]=v;}
            }
            tex.Apply(false);
            var png=tex.EncodeToPNG();
            if(png.Length<40000){
                Debug.LogError("Empty frame "+name+" "+rt.IsCreated()+" camera "+camera.isActiveAndEnabled);
                EditorApplication.Exit(4);
                yield break;
            }
            File.WriteAllBytes(Path.Combine(dir,name+".png"),png);
            Debug.Log("SNOW_FRAME "+name+" "+GraphicsSettings.currentRenderPipeline?.name+" "+tex.GetPixel(1024,638));
        }
        yield return Shot("bare",1,0,false,true);
        yield return Shot("control",1,0,false,false);
        yield return Shot("eave",2,0,false,false);
        yield return Shot("eave-rotated",2,0,false,false,false,true);
        yield return Shot("lion",3,0,false,false);
        yield return Shot("crest",4,0,false,false);
        yield return Shot("patch-bare",0,0,false,true);
        for(int i=0;i<4;i++)foreach(bool guide in new[]{false,true}){
            string key="snow-"+i+(guide?"-08":"-07");
            yield return Shot(key,0,i,guide,false);
            yield return Shot(key+"-sun",0,i,guide,false,true);
        }
        camera.targetTexture=null;rt.Release();
        Debug.Log("SNOW_LAB_DONE");
        EditorApplication.Exit(0);
    }
}
