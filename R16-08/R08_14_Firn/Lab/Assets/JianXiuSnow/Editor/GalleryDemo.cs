using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using JianXiu.Snow104;
using System;
using System.IO;
using System.Linq;

namespace JianXiu.Snow.Editor
{
    [InitializeOnLoad]
    public static class GalleryDemo
    {
        const string Scene="Assets/JianXiuSnow/104 藏经阁 · 通用积雪实测.unity",Ticket="JianXiu.GalleryDemo";
        static GalleryDemo(){
            EditorApplication.playModeStateChanged+=state=>{
                if(state!=PlayModeStateChange.EnteredPlayMode)return;
                var dir=SessionState.GetString(Ticket,"");if(dir.Length==0)return;
                SessionState.EraseString(Ticket);
                double deadline=EditorApplication.timeSinceStartup+120;
                void WhenReady(){
                    if(!EditorApplication.isPlaying){EditorApplication.update-=WhenReady;return;}
                    var go=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>();
                    if(!go||!go.Ready){
                        if(EditorApplication.timeSinceStartup<deadline)return;
                        EditorApplication.update-=WhenReady;
                        Debug.LogError("Gallery review did not start: the gallery was not ready within 120 s.");
                        return;
                    }
                    EditorApplication.update-=WhenReady;
                    var game=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
                    game.Focus();game.maximized=true;game.Repaint();
                    if(dir=="volume-snapshot")go.ShowVolumeSnapshot();
                    else if(dir=="palace-weather")go.ShowPalaceDetail();
                    else if(dir=="photo-weather")go.ShowPhotoDetail();
                    else if(dir=="storm-weather")go.ShowStormDetail();
                    else if(Directory.Exists(dir)){
                        if(File.Exists(Path.Combine(dir,"volume-snapshot.flag")))go.StartCoroutine(go.CheckVolumeViews(dir));
                        else go.StartCoroutine(go.Review(dir));
                    }
                }
                EditorApplication.update+=WhenReady;
            };
        }
        [MenuItem("JianXiu/Snow/实景风向演示")]
        public static void Show(){
            var args=Environment.GetCommandLineArgs();int j=Array.IndexOf(args,"-galleryOutput");
            Open(j>=0&&j+1<args.Length?args[j+1]:"-");
        }
        [MenuItem("JianXiu/Snow/体积雪近景校样")]
        public static void ShowVolumeSnapshot(){Open("volume-snapshot");}
        [MenuItem("JianXiu/Snow/实拍微风对照")]
        public static void ShowPhotoDetail(){Open("photo-weather");}
        [MenuItem("JianXiu/Snow/暴雪阵风与停雪")]
        public static void ShowStorm(){Open("storm-weather");}
        [MenuItem("JianXiu/Snow/故宫红墙与屋面")]
        public static void ShowPalace(){Open("palace-weather");}
        [MenuItem("JianXiu/Snow/导出体积雪实机对照")]
        public static void CheckVolumeViews()=>ExportWeather("Volume","volume-snapshot.flag");
        [MenuItem("JianXiu/Snow/导出实拍微风机位")]
        public static void ExportPhotoViews()=>ExportWeather("Photo","photo-weather.flag");
        [MenuItem("JianXiu/Snow/导出故宫对照机位")]
        public static void ExportPalaceViews()=>ExportWeather("Palace","palace-weather.flag");
        static void ExportWeather(string prefix,string flag){
            GalleryWeather active=null;
            if(EditorApplication.isPlaying){
                if(flag!="volume-snapshot.flag")return;
                active=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>();
                if(!active||!active.Ready){Debug.LogWarning("请先打开藏经阁校样场景。");return;}
            }
            string folder=Path.GetFullPath(Path.Combine("SnowReview",prefix+"-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,flag),"");
            Debug.Log("Snow review output: "+folder);
            if(active)active.StartCoroutine(active.CheckVolumeViews(folder));
            else Open(folder);
        }
        [MenuItem("JianXiu/Snow/导出积雪修复对照")]
        public static void ReviewSnow(){
            if(EditorApplication.isPlaying)return;
            string folder=Path.GetFullPath(Path.Combine("SnowReview",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"deep.flag"),"");
            File.WriteAllText(Path.Combine(folder,"mass.flag"),"");
            Debug.Log("Snow comparison output: "+folder);
            Open(folder);
        }
        static void Open(string output){
            if(EditorApplication.isPlaying){
                var active=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>();
                if(!active||!active.Ready)throw new InvalidOperationException("请先停止当前场景，再打开藏经阁校样。");
                if(output=="volume-snapshot")active.ShowVolumeSnapshot();
                else if(output=="photo-weather")active.ShowPhotoDetail();
                else if(output=="storm-weather")active.ShowStormDetail();
                else if(output=="palace-weather")active.ShowPalaceDetail();
                else throw new InvalidOperationException("请先停止演示，再打开新的采集任务。");
                return;
            }
            if(Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty))
                throw new InvalidOperationException("Save open work before preview");
            Inspection104.SkipPreview=true;
            try{
                if(!File.Exists(Scene)){
                    var scene=EditorSceneManager.OpenScene("Assets/Snow104V4/104 藏经阁风雪 · 最新整栋.unity");
                    var original=UnityEngine.Object.FindFirstObjectByType<Inspection104>();
                    original.enabled=false;
                    var show=new GameObject("建筑积雪观察").AddComponent<GalleryWeather>();
                    show.source=original;
                    show.region=new GameObject("多层承托面").AddComponent<SnowRegion>();
                    show.region.receiverFile="SnowLayers/Gallery.bin";show.region.stockSpacing=.035f;
                    show.region.meshSpacing=.009f;show.region.metresPerSecond=.0075f;
                    if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
                }else EditorSceneManager.OpenScene(Scene);
            }finally{Inspection104.SkipPreview=false;}
            SessionState.SetString(Ticket,output);
            EditorApplication.isPlaying=true;
        }
    }
}
