using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
using System.Collections;

[InitializeOnLoad]
public static class StormFilm {
    const string Ticket="JX08.CaptureFilm";
    static StormFilm(){
        EditorApplication.playModeStateChanged+=s=>{
            if(s!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Ticket,false))return;
            SessionState.EraseBool(Ticket);
            var controller=UnityEngine.Object.FindFirstObjectByType<StormAir>();
            if(controller==null){
                Debug.LogError("SNOW_TEST_INCOMPLETE Missing active StormAir in "+UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
                if(Application.isBatchMode)EditorApplication.Exit(9);
                return;
            }
            controller.StartCoroutine(Render(controller));
        };
    }
    public static void Start(){
        EditorSceneManager.OpenScene("Assets/R16/藏经阁暴雪实测.unity");
        SessionState.SetBool(Ticket,true);
        EditorApplication.isPlaying=true;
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
    static IEnumerator Render(StormAir air){
        ShaderUtil.allowAsyncCompilation=false;
        Time.captureFramerate=30;
        yield return null;
        var g=air.gallery;
        var cam=g.source.eye;
        var argv=Environment.GetCommandLineArgs();
        int arg=Array.IndexOf(argv,"-caseId");
        string folder=arg<0?"Footage":argv[arg+1];
        if(!System.Text.RegularExpressions.Regex.IsMatch(folder,"^[a-zA-Z0-9_-]+$"))throw new ArgumentException("Capture folder");
        var outDir=Path.GetFullPath("../"+folder);
        bool lite=Array.IndexOf(argv,"-lite")>=0;
        bool dissect=Array.IndexOf(argv,"-dissect")>=0;
        bool original=Array.IndexOf(argv,"-baseViews")>=0;
        bool stills=original||Array.IndexOf(argv,"-reviewOnly")>=0;
        Directory.CreateDirectory(outDir);
        const int W=1920,H=1080;
        var rt=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();cam.targetTexture=rt;cam.aspect=W/(float)H;cam.allowDynamicResolution=false;
        if(QualitySettings.names[QualitySettings.GetQualityLevel()]!="High Fidelity")
            throw new InvalidOperationException("Capture requires High Fidelity");
        Debug.Log($"SNOW_FILM High Fidelity {SystemInfo.graphicsDeviceName} {W}x{H} dynamic={cam.allowDynamicResolution}");
        var tex=new Texture2D(W,H,TextureFormat.RGB24,false,false);
        g.ShowStormDetail();g.StormInput(0,true);
        var ps=g.GetComponentInChildren<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.useAutoRandomSeed=false;ps.randomSeed=806;
        Shot(g,air,0);
        for(int i=0;i<60;i++)yield return null;
        var clip=air.WindSound.clip;
        if(!clip||clip.frequency!=24000||clip.channels!=1){EditorApplication.Exit(9);yield break;}
        var samples=new float[clip.samples];
        if(!clip.GetData(samples,0)){EditorApplication.Exit(10);yield break;}
        float prior=0;
        using(var audio=new BinaryWriter(File.Create(Path.Combine(outDir,"wind.s16"))))
        using(var log=new StreamWriter(Path.Combine(outDir,"readback.csv")){AutoFlush=true}){
            log.WriteLine("frame,incident_mm,particles,wind_mps,supply_mm_s,sound_gain");
            for(int i=0;i<600;i++){
                if(i==108)g.StormInput(1,true);
                if(i==198)g.StormInput(2,true);
                if(i==348)g.StormInput(3,true);
                Shot(g,air,i);
                yield return null;
                if(stills && i!=30&&i!=150&&i!=210&&i!=270&&i!=345&&i!=360&&i!=375&&i!=420&&i!=480&&i!=570&&i!=590)continue;
                var prev=RenderTexture.active;
                RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,W,H),0,0,false);
                RenderTexture.active=prev;
                float gain=air.WindSound.volume;
                for(int s=0;s<800;s++){
                    int k=800*i+s;
                    float ramp=Mathf.Min(1,Mathf.Min(k,600*800-1-k)/9500f);
                    audio.Write((short)(32760*samples[(k+48000)%samples.Length]*Mathf.Lerp(prior,gain,s/800f)*ramp));
                }
                prior=gain;
                var r=g.region;
                log.WriteLine(FormattableString.Invariant($"{i},{r.Domain.IncidentDepth*1000:F5},{ps.particleCount},{r.drift.magnitude*r.ReferenceSettlingSpeed:F2},{r.metresPerSecond*1000:F4},{gain:F4}"));
                if(!stills)File.WriteAllBytes(Path.Combine(outDir,$"{i:D4}.jpg"),tex.EncodeToJPG(96));
                if(!lite&&(i==360||i==590))r.SampleStock(Path.Combine(outDir,$"stock-{i}.bin"));
                if(lite&&i!=210&&i!=360&&i!=590)continue;
                if(i%30==0||i==590||i==345||i==375){
                    Debug.Log($"SNOW_FILM_FRAME {i} {ps.particleCount}");
                    File.WriteAllBytes(Path.Combine(outDir,$"still-{i:D3}.png"),tex.EncodeToPNG());
                }
            }
        }
        var region=g.region;
        region.paused=true;Time.captureFramerate=30;
        void Frame(string name){
            var prev=RenderTexture.active;RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,W,H),0,0,false);RenderTexture.active=prev;
            File.WriteAllBytes(Path.Combine(outDir,name+".png"),tex.EncodeToPNG());
            Debug.Log("INSPECT "+name);
        }
        foreach(string name in new[]{"foot","step","rake","level","angle","walk","entry","far","roof","bark","yard","beam","center","oblique","spruce","spruceSide","drip","collar"}){
            switch(name){
                case "center":g.StormCamera(new Vector3(-.90f,.157f,-8.55f),1,12,2.32f);break;
                case "oblique":g.StormCamera(new Vector3(-.90f,.19f,-8.55f),-51,18,2.65f);break;
                case "spruce":g.StormCamera(air.TreeTarget+new Vector3(0,-.24f,.15f),74,11,2.9f);break;
                case "spruceSide":g.StormCamera(air.TreeTarget+new Vector3(.26f,-.42f,-.12f),47,4,3.5f);break;
                case "drip":g.StormCamera(new Vector3(7.7f,8.33f,-3.04f),-86,4,1.72f);break;
                case "collar":g.StormCamera(new Vector3(8.76f,1.55f,1.295f),-107,24,2.65f);break;
                case "foot":g.StormCamera(new Vector3(3.90f,.27f,-8.19f),12,19,3.55f);break;
                case "step":g.StormCamera(new Vector3(3.65f,.68f,-7.18f),25,32,5.25f);break;
                case "rake":g.StormCamera(new Vector3(2.84f,.71f,-7.3f),65,14,4.7f);break;
                case "level":g.StormCamera(new Vector3(0,.68f,-7.39f),0,16,13.8f);break;
                case "angle":g.StormCamera(new Vector3(3.75f,.63f,-7.29f),26,14,8.4f);break;
                case "walk":g.StormCamera(new Vector3(-3.2f,.81f,-7.42f),-32,21,5.8f);break;
                case "entry":g.StormCamera(new Vector3(-5.64f,1.56f,-4.40f),-31,23,3.37f);break;
                case "far":Shot(g,air,590);break;
                case "roof":Shot(g,air,360);break;
                case "bark":g.StormCamera(air.TreeTarget+new Vector3(0,-.8f,.25f),74,5,6.65f);break;
                case "yard":g.StormCamera(new Vector3(5.2f,1.95f,-6.8f),-66,8,11.3f);break;
                case "beam":g.StormCamera(new Vector3(7.7f,8.33f,-3.04f),-81,8,2.4f);break;
            }
            region.ReviewLayers(15);
            for(int j=0;j<10;j++)yield return null;
            if(!lite||name=="level"||name=="rake"||name=="entry"||name=="drip"||name=="beam"||
                name=="spruce"||name=="spruceSide"||name=="oblique"||name=="center"||name=="angle"||name=="roof") Frame(name);
            if(name=="drip" && Array.IndexOf(argv,"-roofStudy")>=0){
                region.SampleStock(Path.Combine(outDir,"stock.bin"));
                region.InspectProfile(Path.Combine(outDir,"surface.bin"));
                region.InspectReturns(outDir);
                var vp=cam.nonJitteredProjectionMatrix*cam.worldToCameraMatrix;
                using(var fp=new StreamWriter(Path.Combine(outDir,"view.txt")))
                    for(int k=0;k<4;k++)fp.WriteLine(FormattableString.Invariant($"{vp[k,0]:R} {vp[k,1]:R} {vp[k,2]:R} {vp[k,3]:R}"));
                var sun=Array.Find(UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None),
                    l=>l.type==LightType.Directional&&l.enabled);
                if(sun){
                    var originalShadows=sun.shadows;
                    sun.shadows=LightShadows.None;
                    for(int j=0;j<10;j++)yield return null;
                    Frame("direct");
                    sun.shadows=originalShadows;
                    for(int j=0;j<10;j++)yield return null;
                }
                foreach(int m in new[]{527,271,31,11,0}){
                    region.ReviewLayers(m);
                    for(int j=0;j<7;j++)yield return null;
                    Frame("test-"+m);
                }
                region.ReviewLayers(15);
            }
            if(dissect && name=="bark"){
                air.TwigCheck(true);
                for(int j=0;j<7;j++)yield return null;
                Frame("bark-plain");air.TwigCheck(false);
            }
            if(dissect && (name=="drip"||name=="collar")){
                foreach(int m in new[]{15,527,783,271,31,143,47,11,5,4,2,0}){
                    region.ReviewLayers(m);
                    for(int j=0;j<6;j++)yield return null;
                    Frame(name+"-check-"+m);
                }
                region.ReviewLayers(15);
            }
            if(dissect && (name=="beam"||name=="entry")){
                if(name=="beam")Shot(g,air,420);
                else Shot(g,air,270);
                foreach(int m in new[]{15,441,527,783,2,4,0}){
                    region.ReviewLayers(m);
                    for(int j=0;j<5;j++)yield return null;
                    Frame(name+"-check-"+m);
                }
                region.ReviewLayers(15);
            }
            if(name=="far"||name=="foot"||name=="angle"||name=="step"){
                var vp=cam.projectionMatrix*cam.worldToCameraMatrix;
                using(var fp=new StreamWriter(Path.Combine(outDir,name+"-view.txt")))
                    for(int t=0;t<4;t++)fp.WriteLine(FormattableString.Invariant($"{vp[t,0]:R} {vp[t,1]:R} {vp[t,2]:R} {vp[t,3]:R}"));
                if(original){
                    foreach(int mode in new[]{441,527,0}){
                        region.ReviewLayers(mode);
                        for(int j=0;j<6;j++)yield return null;
                        Frame(name+"-"+mode);
                    }
                }
            }
        }
        region.ReviewLayers(15);
        // A separate inspection shot moves the camera only. The weather
        // and snow ledger remain paused at the exact same published state.
        if(!stills && Array.IndexOf(argv,"-cutSteps")>=0){
            string steps=Path.Combine(outDir,"walkthrough");
            Directory.CreateDirectory(steps);
            for(int j=-10;j<180;j++){
                float t=Mathf.SmoothStep(0,1,Mathf.Max(0,j)/179f);
                g.StormCamera(Vector3.Lerp(new Vector3(3.75f,.63f,-7.29f),new Vector3(2.84f,.71f,-7.3f),t),
                    Mathf.Lerp(26,65,t),14+Mathf.Sin(t*Mathf.PI)*12,Mathf.Lerp(8.4f,4.7f,t));
                yield return null;
                if(j<0)continue;
                var prev=RenderTexture.active;RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,W,H),0,0,false);RenderTexture.active=prev;
                File.WriteAllBytes(Path.Combine(steps,$"{j:D4}.jpg"),tex.EncodeToJPG(97));
            }
        }
        Debug.Log("SNOW_FILM_DONE");
        Time.captureFramerate=0;
        cam.targetTexture=null;rt.Release();
        EditorApplication.Exit(0);
    }
}
