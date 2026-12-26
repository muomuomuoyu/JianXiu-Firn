using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using System.Collections;
using UnityEngine.SceneManagement;

namespace JianXiu.Snow104.Editor
{
    sealed class Map104 : AssetPostprocessor
    {
        void OnPreprocessTexture(){
            if(!assetPath.StartsWith("Assets/Snow104V4/ABB104/",StringComparison.OrdinalIgnoreCase))return;
            var tex=(TextureImporter)assetImporter;
            bool normal=assetPath.EndsWith("-normal.png"),mask=assetPath.EndsWith("-mask.png");
            tex.sRGBTexture=!normal&&!mask;tex.npotScale=TextureImporterNPOTScale.None;
            tex.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            tex.maxTextureSize=4096;tex.mipmapEnabled=true;tex.anisoLevel=4;
            tex.textureCompression=TextureImporterCompression.Compressed;
        }
    }
    [InitializeOnLoad]
    public static class Latest104
    {
        const string Root="Assets/Snow104V4/", Folder=Root+"Abb104/", Scene=Root+"104 藏经阁风雪 · 最新整栋.unity";
        const string Ticket="JianXiu.Latest104";
        static string lab;
        static Latest104(){
            EditorApplication.playModeStateChanged+=state=>{
                if(state!=PlayModeStateChange.EnteredPlayMode)return;
                var dir=SessionState.GetString(Ticket,"");if(dir.Length==0)return;
                SessionState.EraseString(Ticket);
                EditorApplication.delayCall+=()=>{
                    var v=UnityEngine.Object.FindFirstObjectByType<Inspection104>();
                    if(!v||!v.abbGeometry||v.productionObjects!=11680){Debug.LogError("ABB104 not ready");return;}
                    v.StartCoroutine(Preview(v,dir));
                };
            };
        }
        static IEnumerator Preview(Inspection104 v,string dir){
            Application.targetFrameRate=30;
            var window=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
            window.Focus();
            GC.Collect();
            yield return v.StartCoroutine(Acceptance104.Capture(v,dir));
            v.Select(0);v.Visibility(true,true);
            yield return null;yield return null;
            EditorApplication.ExecuteMenuItem("Window/General/Game");
            var game=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();game.maximized=true;game.Repaint();
            File.WriteAllText(Path.Combine(dir,"showing.txt"),DateTime.Now.ToString("O")+" "+Application.dataPath+" "+SceneManager.GetActiveScene().path+" "+v.productionObjects+" "+v.productionBounds.min.ToString("F6")+" "+v.productionBounds.max.ToString("F6"));
            Debug.Log("ABB104 LIVE | 120s | 1x | Play Mode");
        }
        public static void Show(){
            var args=Environment.GetCommandLineArgs();
            string dir=args[Array.IndexOf(args,"-snowOutput")+1];
            lab=args[Array.IndexOf(args,"-abbLab")+1];
            if(!Directory.Exists(lab)||!File.Exists(Path.Combine(dir,"XY.tsv")))throw new IOException("Supply -abbLab and -snowOutput");
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().isDirty)throw new InvalidOperationException("Save current work first");
            Inspection104.SkipPreview=true;
            try{
                if(!File.Exists(Scene)){
                    if(!AssetDatabase.IsValidFolder(Root+"Abb104"))AssetDatabase.CreateFolder(Root.TrimEnd('/'),"Abb104");
                    var mats=new Material[5];
                    for(int k=0;k<mats.Length;k++){
                        string path=Folder+"ABB-"+k+".mat";
                        mats[k]=AssetDatabase.LoadAssetAtPath<Material>(path);
                        if(mats[k])continue;
                        var m=Surface(k);
                        Store(m,k,"_BaseColorMap","color");Store(m,k,"_NormalMap","normal");Store(m,k,"_MaskMap","mask");
                        HDMaterial.ValidateMaterial(m);m.enableInstancing=true;
                        AssetDatabase.CreateAsset(m,path);mats[k]=m;
                        Debug.Log("104 finish saved "+k);
                    }
                    AssetDatabase.SaveAssets();
                    var scene=EditorSceneManager.OpenScene(Root+"104 藏经阁风雪验收.unity");
                    var v=UnityEngine.Object.FindFirstObjectByType<Inspection104>();
                    v.abbGeometry=AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"Abb104.bytes");
                    if(!v.abbGeometry)throw new IOException("No approved 104 mesh");
                    v.finishes=mats;v.name="104 · 迎泽式藏经阁 · 生产副本  /  B 雪  P 雪团  1–6 镜头";
                    v.Select(0);
                    if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
                }else EditorSceneManager.OpenScene(Scene);
                for(int k=0;k<5;k++)foreach(string suffix in new[]{"-color.png","-mask.png","-normal.png"}){
                    var tex=(TextureImporter)AssetImporter.GetAtPath(Folder+k+suffix);
                    if(tex==null||tex.sRGBTexture!=(suffix=="-color.png")||
                        (tex.textureType==TextureImporterType.NormalMap)!=(suffix=="-normal.png"))
                        throw new InvalidDataException("Check ABB map "+k+suffix);
                }
                Debug.Log("ABB104 verified 15 texture imports");
                SessionState.SetString(Ticket,dir);EditorApplication.EnterPlaymode();
            }finally{Inspection104.SkipPreview=false;}
        }
        static void Store(Material m,int k,string prop,string label){
            var t=(Texture2D)m.GetTexture(prop);string path=Folder+k+"-"+label+".png";
            File.WriteAllBytes(path,t.EncodeToPNG());
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var source=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!source)throw new IOException(path);m.SetTexture(prop,source);
            UnityEngine.Object.DestroyImmediate(t);
        }
        // Texture packing and physical map scales follow the team's TJ104Probe.
            static Texture2D Load(string f,bool linear=true){
        var t=new Texture2D(2,2,TextureFormat.RGBA32,true,linear);
        if(!t.LoadImage(File.ReadAllBytes(Path.Combine(lab,f))))throw new IOException(f);
        t.name=f;t.wrapMode=TextureWrapMode.Repeat;t.filterMode=FilterMode.Trilinear;t.anisoLevel=4;
        return t;
    }
    static Material Surface(int k){
        var sh=Shader.Find("HDRP/Lit");
        if(!sh || !sh.isSupported)throw new Exception("HDRP/Lit unavailable");
        var m=new Material(sh);m.name=new[]{"朱髹 A","素榉 B 顺材","素榉 B 木口","粉青 B","素榉 B 宽幅木口"}[k];
        string wood="木作/B/"+(k==1?"顺材":"木口");
        var d=Load(k==4?"../../材质生产/基准/宽幅/Roughness.png":k==0?"漆作/数据/A_涂饰.png":k==3?"瓦作/B_Glaze.png":wood+"_Roughness.png");
        var rgb=d.GetPixels32(); int w=d.width,h=d.height;
        var mask=new Texture2D(w,h,TextureFormat.RGBA32,true,true);
        Color32[] pigment=k==0?new Color32[rgb.Length]:null;
        // The author supplied linear reflectance. Encode sRGB once and let the
        // texture sampler decode it, avoiding Editor colour property conversions.
        Color32[] lacquer=new Color32[256];
        if(k==0)for(int q=0;q<256;q++){
            float lift=.8f+.4f*q/255;
            lacquer[q]=new Color(.185f*lift,.038f*lift,.023f*lift,1).gamma;
        }
        for(int i=0;i<rgb.Length;++i){
            var c=rgb[i]; int rough=k==1||k==2||k==4?c.r:c.g;
            if(k==0)pigment[i]=lacquer[c.r];
            rgb[i]=new Color32(0,255,255,(byte)(255-rough));
        }
        mask.SetPixels32(rgb);mask.Apply(true,false);UnityEngine.Object.DestroyImmediate(d);
        Texture2D color;
        if(k==0){color=new Texture2D(w,h,TextureFormat.RGBA32,true,false);color.SetPixels32(pigment);color.Apply(true,false);}
        else color=Load(k==4?"../../材质生产/基准/宽幅/BaseColor.png":k==3?"瓦作/B_BaseColor.png":wood+"_BaseColor.jpg",false);
        m.SetColor("_BaseColor",Color.white);
        m.SetTexture("_BaseColorMap",color);
        m.SetTexture("_MaskMap",mask);m.EnableKeyword("_MASKMAP");
        m.SetFloat("_SmoothnessRemapMin",0);m.SetFloat("_SmoothnessRemapMax",1);
        m.SetFloat("_Metallic",0);m.SetFloat("_MetallicRemapMax",0);
        Texture2D normals;
        if(k==3){
            var hm=Load("瓦作/B_Height.png");int nx=hm.width,ny=hm.height;
            var a=hm.GetPixels32();var b=new Color32[a.Length];
            float slope=.0008f*nx/(.5625f*510);
            for(int y=0;y<ny;y++)for(int x=0;x<nx;x++){
                float dx=(a[y*nx+(x+1)%nx].r-a[y*nx+(x+nx-1)%nx].r)*slope;
                float dy=(a[(y+1)%ny*nx+x].r-a[(y+ny-1)%ny*nx+x].r)*slope;
                var v=new Vector3(-dx,-dy,1).normalized;
                b[y*nx+x]=new Color(v.x*.5f+.5f,v.y*.5f+.5f,v.z*.5f+.5f,1);
            }
            normals=new Texture2D(nx,ny,TextureFormat.RGBA32,true,true);
            normals.SetPixels32(b);normals.Apply(true,false);UnityEngine.Object.DestroyImmediate(hm);
        }else normals=Load(k==4?"../../材质生产/基准/宽幅/NormalGL.png":k==0?"漆作/数据/A_膜面.png":wood+"_NormalGL.png");
        m.SetTexture("_NormalMap",normals);m.SetFloat("_NormalScale",1);
        m.EnableKeyword("_NORMALMAP");m.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
        if(!m.HasProperty("_MaskMap")||!m.GetTexture("_NormalMap"))throw new Exception(m.name);
        return m;
    }

    }
}