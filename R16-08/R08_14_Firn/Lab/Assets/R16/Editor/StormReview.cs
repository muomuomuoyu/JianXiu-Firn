using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
using System.Collections;
using System.Globalization;
using UnityEngine.Profiling;

[InitializeOnLoad]
public static class StormReview {
    const string Scene="Assets/R16/藏经阁暴雪实测.unity";
    const string Ticket="R16.Storm.Test";
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void SelectQuality(){
        if(!Application.isBatchMode||!SessionState.GetBool(Ticket,false))return;
        var argv=Environment.GetCommandLineArgs();
        int arg=Array.IndexOf(argv,"-snowTier");
        if(arg>=0)QualitySettings.SetQualityLevel(int.Parse(argv[arg+1]),true);
    }
    [MenuItem("JianXiu/R16/整栋暴雪与停雪")]
    public static void Open(){
        if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
        EditorSceneManager.OpenScene(Scene);
        EditorApplication.isPlaying=true;
    }
    static StormReview(){
        EditorApplication.playModeStateChanged+=state=>{
            if(state!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Ticket,false))return;
            SessionState.EraseBool(Ticket);
            var controller=UnityEngine.Object.FindFirstObjectByType<StormAir>();
            controller.StartCoroutine(Record(controller));
        };
    }
    public static void Start(){
        var scene=EditorSceneManager.OpenScene(RoofReview.Original);
        var gallery=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>();
        var air=gallery.gameObject.AddComponent<StormAir>();air.gallery=gallery;
        if(!EditorSceneManager.SaveScene(scene,Scene,true))throw new IOException(Scene);
        EditorSceneManager.OpenScene(Scene);
        SessionState.SetBool(Ticket,true);
        EditorApplication.isPlaying=true;
    }
    static IEnumerator Record(StormAir air){
        ShaderUtil.allowAsyncCompilation=false;
        yield return null;
        var g=air.gallery;
        if(!g.Ready||g.region.Domain==null){Debug.LogError("Snow gallery failed to start");EditorApplication.Exit(3);yield break;}
        var cam=g.source.eye;
        string prefix=Array.IndexOf(Environment.GetCommandLineArgs(),"-tuned")>=0?"Tuned":"Tier";
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"-releaseTest")>=0)prefix="Run";
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"-confirm")>=0)prefix="Check";
        string folder=Path.GetFullPath("../"+prefix+QualitySettings.GetQualityLevel());
        Debug.Log($"SNOW_TEST {QualitySettings.names[QualitySettings.GetQualityLevel()]} on {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsMemorySize} MB, {SystemInfo.processorType}");
        Directory.CreateDirectory(folder);
        var target=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        target.Create();cam.targetTexture=target;cam.aspect=2560f/1105;
        var tex=new Texture2D(2560,1105,TextureFormat.RGB24,false,false);
        var ps=g.GetComponentInChildren<ParticleSystem>();
        void Save(string key){
            RenderTexture.active=target;
            tex.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
            tex.Apply(false);RenderTexture.active=null;
            var bytes=tex.EncodeToPNG();
            if(bytes.Length<40000){Debug.LogError("Empty frame "+key);EditorApplication.Exit(6);return;}
            File.WriteAllBytes(Path.Combine(folder,key+".png"),bytes);
            Debug.Log($"SNOW_CAPTURE {key} {ps.particleCount} particles {g.region.Domain.IncidentDepth*1000} mm");
        }
        g.StormInput(0,true);
        g.StormBookmark(1);
        for(int i=0;i<60||g.region.Domain.IncidentDepth<.018;i++)yield return null;
        Save("01-storm");
        using(var log=new StreamWriter(Path.Combine(folder,"timing.csv")){AutoFlush=true}){
            log.WriteLine("view,frame,ms,incident_mm,particles,unity_allocated_mb,graphics_driver_mb");
            foreach(int view in new[]{1,3,8}){
                g.StormBookmark(view);
                for(int j=0;j<20;j++)yield return null;
                double last=Time.realtimeSinceStartupAsDouble;
                for(int j=0;j<120;j++){
                    g.StormOrbit(j<60?.20f:-.20f);
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    log.WriteLine(FormattableString.Invariant($"{view},{j},{1000*(now-last):F6},{g.region.Domain.IncidentDepth*1000:F5},{ps.particleCount},{Profiler.GetTotalAllocatedMemoryLong()/1048576},{Profiler.GetAllocatedMemoryForGraphicsDriver()/1048576}"));
                    last=now;
                }
                Save("moving-"+view);
            }
        }
        foreach(int view in new[]{1,25,14,20,26,27,5}){
            g.StormBookmark(view);
            for(int j=0;j<12;j++)yield return null;
            Save("view-"+view);
        }
        g.StormBookmark(2);
        foreach(int stage in new[]{1,2,3}){
            g.StormInput(stage,true);
            for(int i=0;i<36;i++)yield return null;
            Save("stage-"+stage);
        }
        double frozen=g.region.Domain.IncidentDepth;
        for(int i=0;i<80||ps.particleCount>0&&i<900;i++)yield return null;
        Save("settled");
        if(ps.particleCount>0){Debug.LogError("Flight did not drain");EditorApplication.Exit(9);yield break;}
        var probe=Path.Combine(folder,"Probe");
        Directory.CreateDirectory(probe);
        g.StormBookmark(25);
        for(int i=0;i<18;i++)yield return null;
        g.region.paused=true;
        Debug.Log("SNOW_COMPARE "+g.SnowDetail);
        Save("Probe/close");
        g.ToggleSnowDetail();
        for(int i=0;i<18;i++)yield return null;
        Debug.Log("SNOW_COMPARE "+g.SnowDetail);
        Save("Probe/base");
        if(Math.Abs(g.region.Domain.IncidentDepth-frozen)>1e-8){Debug.LogError("Precipitation continued after stop");EditorApplication.Exit(7);yield break;}
        cam.targetTexture=null;target.Release();
        Debug.Log("SNOW_STORM_DONE");
        EditorApplication.Exit(0);
    }
}
