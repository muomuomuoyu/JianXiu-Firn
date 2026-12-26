using UnityEngine;
using UnityEditor;
using UnityEngine.Profiling;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
using System.Collections;

[InitializeOnLoad]
public static class RoofSweep {
    const string Key="Snow08.Sweep";
    static RoofSweep(){
        EditorApplication.playModeStateChanged+=s=>{
            if(s!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Key,false))return;
            SessionState.EraseBool(Key);
            var controller=UnityEngine.Object.FindFirstObjectByType<StormAir>();
            controller.StartCoroutine(Safe(controller));
        };
    }
    public static void Start(){
        EditorSceneManager.OpenScene("Assets/R16/藏经阁暴雪实测.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.isPlaying=true;
    }
    static IEnumerator Safe(StormAir air){
        var it=Run(air);
        while(true){
            try{if(!it.MoveNext())break;}
            catch(Exception e){Debug.LogException(e);EditorApplication.Exit(9);yield break;}
            yield return it.Current;
        }
    }
    static void Shot(GalleryWeather g,StormAir air,int i){
        float Ease(int f,int n)=>Mathf.SmoothStep(0,1,(i-f)/(float)(n-1));
        if(i<87){
            float t=Ease(0,87);
            g.StormCamera(new Vector3(0,8.35f,0),-20+12*t,6-6*t,39-5*t);
        }else if(i<174){
            float t=Ease(87,87);
            g.StormCamera(air.TreeTarget+new Vector3(0,.65f-t*1.65f,.4f),69+7*t,5+2*t,10.8f-2.6f*t);
        }else if(i<243){
            float t=Ease(174,69);
            g.StormCamera(new Vector3(-5.67f,1.40f,-4.50f),-23+43*t,16+6*t,2.38f-.44f*t);
        }else if(i<309){
            float t=Ease(243,66);
            g.StormCamera(new Vector3(8.76f,1.68f,1.295f),-118+20*t,20+6*t,4.6f-.95f*t);
        }else if(i<384){
            float t=Ease(309,75);
            g.StormCamera(new Vector3(7.84f,8.51f,-3.04f),-68-15*t,16+5*t,4.65f-1.45f*t);
        }else if(i<462){
            float t=Ease(384,78);
            g.StormCamera(new Vector3(-4.85f+.39f*t,14.78f,-3.75f),11-15*t,50-10*t,1.78f-.69f*t);
        }else if(i<516){
            float t=Ease(462,54);
            g.StormCamera(new Vector3(23.65f,.98f,-6.34f),90+14*t,13+2*t,3.8f+1.3f*t);
        }else{
            float t=Ease(516,84);
            g.StormCamera(new Vector3(0,8.3f,.6f),16+10*t,10+6*t,33.5f+6*t);
        }
    }
    static IEnumerator Run(StormAir air){
        ShaderUtil.allowAsyncCompilation=false;
        Time.captureFramerate=30;
        yield return null;
        var g=air.gallery;
        var cam=g.source.eye;
        var argv=Environment.GetCommandLineArgs();
        string key=argv[Array.IndexOf(argv,"-caseId")+1];
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,"^[a-zA-Z0-9_-]+$"))throw new ArgumentException();
        var outDir=Path.GetFullPath("../"+key);
        var r=g.region;
        Directory.CreateDirectory(outDir);
        const int W=1920,H=1080;
        var rt=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();cam.targetTexture=rt;cam.aspect=W/(float)H;
        var tex=new Texture2D(W,H,TextureFormat.RGB24,false,false);
        g.ShowStormDetail();g.StormInput(0,true);
        var ps=g.GetComponentInChildren<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.useAutoRandomSeed=false;ps.randomSeed=806;
        Shot(g,air,0);
        for(int i=0;i<60;i++)yield return null;
        void Save(string name){
            var prev=RenderTexture.active;RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,W,H),0,0,false);
            RenderTexture.active=prev;
            File.WriteAllBytes(Path.Combine(outDir,name+".png"),tex.EncodeToPNG());
            Debug.Log(FormattableString.Invariant($"SWEEP {name} {r.Domain.IncidentDepth*1000:F3}"));
        }
        for(int i=0;i<600;i++){
            if(i==108)g.StormInput(1,true);
            if(i==198)g.StormInput(2,true);
            if(i==348)g.StormInput(3,true);
            Shot(g,air,i);yield return null;
            if(i==360 && Array.IndexOf(argv,"-isolate")>=0){
                Save("reference");
                r.paused=true;
                var m=cam.projectionMatrix*cam.worldToCameraMatrix;
                using(var fp=new StreamWriter(Path.Combine(outDir,"bank-view.txt"))){
                    for(int row=0;row<4;row++)fp.WriteLine(FormattableString.Invariant($"{m[row,0]:R} {m[row,1]:R} {m[row,2]:R} {m[row,3]:R}"));
                    fp.WriteLine(FormattableString.Invariant($"{cam.transform.position.x:R} {cam.transform.position.y:R} {cam.transform.position.z:R}"));
                }
                r.SampleStock(Path.Combine(outDir,"bank.bin"));
                foreach(int mask in new[]{15,11,441,953,527,4,8}){
                    r.ReviewLayers(mask);
                    for(int j=0;j<7;j++)yield return null;
                    Save("bank-"+mask);
                }
                r.ReviewLayers(441);
                g.source.house.gameObject.SetActive(false);
                for(int j=0;j<7;j++)yield return null;
                Save("sheet");
                g.source.house.gameObject.SetActive(true);
                r.ReviewLayers(15);r.paused=false;
            }
            if(i==30||i==150||i==210||i==270||i==315||i==345||i==360||i==375||i==420||i==480||i>=520&&i%10==0)Save("film-"+i);
        }
        r.paused=true;
        var light=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
        Light sun=Array.Find(light,l=>l.type==LightType.Directional&&l.enabled);
        var shadows=sun.shadows;
        foreach(int id in new[]{570,515,1,2,6,7,3,14}){
            if(id==570||id==515)Shot(g,air,id==570?570:540);
            else g.StormBookmark(id);
            for(int j=0;j<15;j++)yield return null;
            Save("pose-"+id);
            if(id==570){
                using var cameraLog=new StreamWriter(Path.Combine(outDir,"view.txt"));
                var m=cam.projectionMatrix*cam.worldToCameraMatrix;
                for(int row=0;row<4;row++)cameraLog.WriteLine(FormattableString.Invariant($"{m[row,0]:R} {m[row,1]:R} {m[row,2]:R} {m[row,3]:R}"));
                if(Array.IndexOf(argv,"-stock")>=0)r.SampleStock(Path.Combine(outDir,"snapshot.bin"));
            }
            if(id!=570&&id!=2)continue;
            if(Array.IndexOf(argv,"-layers")<0)continue;
            foreach(int mask in new[]{15,13,47,79,8,265}){
                r.ReviewLayers(mask);
                for(int j=0;j<6;j++)yield return null;
                Save($"layer-{id}-{mask}");
            }
            r.ReviewLayers(15);
            sun.shadows=LightShadows.None;
            for(int j=0;j<8;j++)yield return null;
            Save("nosun-"+id);
            g.source.house.gameObject.SetActive(false);
            for(int j=0;j<8;j++)yield return null;
            Save("nohouse-"+id);
            g.source.house.gameObject.SetActive(true);sun.shadows=shadows;
        }
        Time.captureFramerate=0;
        if(Array.IndexOf(argv,"-cuts")>=0){
            cam.targetTexture=null;rt.Release();
            rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            rt.Create();cam.targetTexture=rt;cam.aspect=2560f/1105;cam.allowDynamicResolution=false;
            using var log=new StreamWriter(Path.Combine(outDir,"cuts.csv"));
            log.WriteLine("view,frame,ms,step,wind,form,driver_mb,managed_mb,gc,incident_mm,solve_ms,tracers_ms,main_ms,tree_ms,skin_ms");
            var trails=g.GetComponentInChildren<SnowTracers>();
            g.StormInput(0,false);r.paused=false;
            foreach(int view in new[]{1,25,1,3,1,25,1,3,1}){
                double last=Time.realtimeSinceStartupAsDouble;
                for(int i=0;i<130;i++){
                    if(i==0)g.StormBookmark(view);
                    if(view!=25)g.StormOrbit(i<65?.13f:-.13f);
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    log.WriteLine(FormattableString.Invariant($"{view},{i},{(now-last)*1000:F5},{r.CpuStep:F3},{r.CpuWind:F3},{r.CpuForm:F3},{Profiler.GetAllocatedMemoryForGraphicsDriver()>>20},{Profiler.GetMonoUsedSizeLong()>>20},{GC.CollectionCount(0)},{r.Domain.IncidentDepth*1000:F7},{r.SolveCost:F4},{trails.Cost:F4},{r.MainMs:F3},{r.TreeMs:F3},{r.SkinMs:F3}"));
                    last=now;
                }
                log.Flush();
            }
        }
        if(Array.IndexOf(argv,"-profileSweep")>=0){
            cam.targetTexture=null;rt.Release();
            rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            rt.Create();cam.targetTexture=rt;cam.aspect=2560f/1105;cam.allowDynamicResolution=false;
            using var log=new StreamWriter(Path.Combine(outDir,"probe.csv"));
            log.WriteLine("view,mode,frame,ms");
            g.StormInput(0,false);
            foreach(int view in new[]{1,3}){
                foreach(string mode in new[]{"full","hold","noSun","house","noHouse","noBed","back"}){
                    r.paused=mode!="full"&&mode!="back";
                    r.ReviewLayers(mode=="noBed"||mode=="house"?8:15);
                    sun.shadows=mode=="noSun"?LightShadows.None:shadows;
                    g.source.house.gameObject.SetActive(mode!="noHouse"&&mode!="noBed");
                    g.StormBookmark(view);
                    for(int i=0;i<16;i++)yield return null;
                    double start=Time.realtimeSinceStartupAsDouble,last=start;
                    for(int i=0;i<64;i++){
                        g.StormOrbit(i<32?.22f:-.22f);yield return null;
                        double now=Time.realtimeSinceStartupAsDouble;
                        log.WriteLine(FormattableString.Invariant($"{view},{mode},{i},{(now-last)*1000:F5}"));
                        last=now;
                    }
                    log.Flush();
                    Debug.Log($"SWEEP_MS {view} {mode} {(last-start)*1000/64:F2}");
                }
            }
        }
        cam.targetTexture=null;rt.Release();
        Debug.Log("SWEEP_DONE");EditorApplication.Exit(0);
    }
}
