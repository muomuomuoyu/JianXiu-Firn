using System;
using System.IO;
using System.Collections;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Profiling;
using JianXiu.R16;
using JianXiu.Snow;

[InitializeOnLoad]
public static class SnowRoute {
    const string Key="JX08.Route";
    static SnowRoute(){
        EditorApplication.playModeStateChanged+=s=>{
            if(s!=PlayModeStateChange.EnteredPlayMode||!SessionState.GetBool(Key,false))return;
            SessionState.EraseBool(Key);
            var controller=UnityEngine.Object.FindFirstObjectByType<StormAir>();
            if(controller==null){
                Debug.LogError("SNOW_TEST_INCOMPLETE Missing active StormAir");
                if(Application.isBatchMode)EditorApplication.Exit(9);
                return;
            }
            controller.StartCoroutine(Safe(controller));
        };
    }
    // Separate physics process. Keep all eight original weather stages
    // and physics domain clocks. The HDRP worker loads the saved states.
    public static void Solve()=>Start();
    public static void Synchronous()=>Start();
    // -executeMethod can run before SearchInit's delayed first-use index
    // creation. A Play request during that interval skips initialization.
    // Yield an edit-mode update, then open the scene after the delayed
    // callbacks. Unity owns its index and any custom user settings.
    internal static void AfterImport(Action enter){
        if(!Application.isBatchMode){enter();return;}
        void Ready(){
            if(EditorApplication.isCompiling || EditorApplication.isUpdating)return;
            EditorApplication.update-=Ready;
            EditorApplication.delayCall+=()=>{
                try{
                    Debug.Log("CONTOUR_EDIT_READY index="+File.Exists(Path.Combine("UserSettings","Search.index")));
                    enter();
                }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(9);}
            };
        }
        EditorApplication.delayCall+=()=>EditorApplication.update+=Ready;
    }
    public static void Start()=>AfterImport(Enter);
    static void Enter(){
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
    static void View(GalleryWeather g,StormAir air,string k,float t){
        switch(k){
            case "post":g.StormCamera(new Vector3(8.76f,1.68f,1.295f),-118+20*t,20+6*t,4.6f-.95f*t);break;
            case "outer":g.StormCamera(new Vector3(9.78f,1.33f,1.31f),-115,10,2.4f);break;
            case "corner":g.StormCamera(new Vector3(8.76f,1.41f,1.295f),-79,16,2.6f);break;
            case "eave":g.StormCamera(new Vector3(-4.85f+.39f*t,14.78f,-3.75f),11-15*t,50-10*t,1.78f-.69f*t);break;
            case "steps":g.StormCamera(new Vector3(3.65f,.68f,-7.18f),18+14*t,28+8*t,5.25f);break;
            case "oblique":g.StormCamera(new Vector3(5.42f,.77f,-7.12f),-64,21,3.98f);break;
            case "drip":g.StormCamera(new Vector3(7.7f,8.33f,-3.04f),-86,4,1.7f);break;
            case "edge":g.StormCamera(new Vector3(7.7f,8.33f,-3.04f),-81,8,2.4f);break;
            case "needles":g.StormCamera(air.TreeTarget+new Vector3(0,-.24f,.15f),74,11,2.9f);break;
            case "tree":g.StormCamera(air.TreeTarget+new Vector3(0,-.8f,.25f),68+12*t,5,6.65f);break;
            default:g.StormCamera(new Vector3(0,8.3f,.6f),16+10*t,10+6*t,33.5f+6*t);break;
        }
    }
    static void CheckBearing(){
        var shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/MeshClimate"));
        try{
            int test=shader.FindKernel("ProbeAzimuth");
            using var output=new ComputeBuffer(24,8);
            shader.SetBuffer(test,"BearingProbe",output);
            shader.Dispatch(test,1,1,1);
            var results=new Vector2[24];output.GetData(results);
            for(int i=0;i<24;i++)if(!(Mathf.Abs(results[i].x-.4f)<1e-5f&&Mathf.Abs(results[i].y)<1e-5f))
                throw new InvalidDataException($"Bearing mismatch at {i}: {results[i]}");
            Debug.Log("SNOW_BEARINGS 24 forward and reverse pairs passed");
        }finally{UnityEngine.Object.Destroy(shader);}
    }
    static IEnumerator Run(StormAir air){
        ShaderUtil.allowAsyncCompilation=false;
        CheckBearing();
        // Advection of a coherent gust must be invariant to dt partition
        // and retrace its path after a complete wind reversal.
        var wind=new Vector2(6.5f,-3.3f);
        var once=SnowTracers.AdvancePhase(Vector3.zero,wind,1f);
        Vector3 steps=Vector3.zero;
        for(int i=0;i<120;i++)steps=SnowTracers.AdvancePhase(steps,wind,1f/120f);
        for(int j=0;j<3;j++)
            if(Mathf.Abs(Mathf.Sin(steps[j])-Mathf.Sin(once[j]))>.00003f)
                throw new InvalidDataException("Gust transport depends on frame rate");
        var origin=SnowTracers.AdvancePhase(once,-wind,1f);
        if(origin.sqrMagnitude>1e-8f||once.sqrMagnitude<.01f)throw new InvalidDataException("Gust reversal");
        Debug.Log("SNOW_GUST partition and reverse passed");
        yield return null;
        var args=Environment.GetCommandLineArgs();
        var key=args[Array.IndexOf(args,"-caseId")+1];
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,"^[a-zA-Z0-9_-]+$"))throw new ArgumentException();
        var folder=Path.GetFullPath("../"+key);Directory.CreateDirectory(folder);
        var g=air.gallery;var r=g.region;var cam=g.source.eye;
        if(!g.Ready||QualitySettings.names[QualitySettings.GetQualityLevel()]!="High Fidelity")throw new InvalidOperationException();
        bool solve=Array.IndexOf(args,"SnowRoute.Solve")>=0;
        bool live=Array.IndexOf(args,"SnowRoute.Synchronous")>=0;
        if(live&&(Array.IndexOf(args,"-syncHall14")<0||g.source.productionObjects!=11680||r.Triangles<11504961||!cam.enabled))
            throw new InvalidDataException("Synchronous hall validation failed");
        var rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        if(!solve){rt.Create();cam.targetTexture=rt;}cam.aspect=2560f/1105;cam.allowDynamicResolution=false;
        Debug.Log($"SNOW_ROUTE {QualitySettings.names[QualitySettings.GetQualityLevel()]} {SystemInfo.graphicsDeviceName} {rt.width}x{rt.height}");
        g.ShowStormDetail();g.StormInput(0,true);
        bool budget14=Array.IndexOf(args,"-budget14")>=0;
        bool serial14=Array.IndexOf(args,"-serial14")>=0;
        r.SerialDiagnostic14=serial14;
        if(serial14)File.WriteAllText(Path.Combine(folder,"camera.csv"),"weather,pre,post\n");
        if(budget14){r.EnableMassAudit(true);File.WriteAllText(Path.Combine(folder,"camera.csv"),"weather,pre,post\n");}
        if(Array.IndexOf(args,"-weatherMatrix")>=0){
            Time.captureDeltaTime=1f/30;
            var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false,false);
            bool lite=Array.IndexOf(args,"-lite")>=0;
            var rng=new System.Random(816);
            var ps=g.GetComponentInChildren<JianXiu.Snow.SnowTracers>().GetComponent<ParticleSystem>();
            if(solve||live){var module=ps.main;module.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;}
            ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);ps.useAutoRandomSeed=false;ps.randomSeed=806;
            using(var rows=new StreamWriter(Path.Combine(folder,"weather.csv"))){
                rows.WriteLine("phase,view,mm,particles,wind");
                int stage=0;
                bool buildingOnly=Array.IndexOf(args,"-buildingOnly14")>=0;
                bool extended=Array.IndexOf(args,"-burial14")>=0;
                var phases=extended?new[]{"dry","first","steady","squall","easing","deep","continued","settled"}:new[]{"dry","first","steady","squall","easing","deep"};
                foreach(string phase in phases){
                    r.paused=false;
                    g.StormInput(new[]{3,0,0,1,3,3,0,3}[stage],true);
                    for(int i=0;i<new[]{16,29,116,230,9,180,520,180}[stage];i++)yield return null;
                    if(phase=="deep"||phase=="settled"){
                        for(int i=0;i<650&&ps.particleCount>0;i++)yield return null;
                        if(ps.particleCount!=0)throw new InvalidOperationException("Air did not drain");
                    }
                    r.paused=true;
                    bool audit=budget14||serial14;
                    string target=audit&&(solve||live)?FieldRecord14.Folder(folder,phase):null;
                    string before=audit?FieldRecord14.StockHash(r,target):null;
                    if(solve||live)FieldRecord14.Climate(air,r,folder,phase,ps,target!=null);
                    if(live)FieldRecord14.LiveSample(g,r,phase,ps);
                if(FieldRecord14.Recording)FieldRecord14.Record(air,r,folder,phase,ps);
                    foreach(string v in extended?new[]{"wide","steps","post","eave",buildingOnly?"outer":"tree",live?"corner":"random",buildingOnly?"corner":"needles","edge","oblique","drip"}:new[]{"wide","steps","post","eave","tree","random","needles","edge"}){
                        if(v=="random")g.StormCamera(new Vector3(-3.2f,.81f,-7.42f),-60+50*(float)rng.NextDouble(),8+24*(float)rng.NextDouble(),5.8f);
                        else View(g,air,v,.5f);
                        if(solve)continue;
                        for(int j=0;j<7;j++)yield return null;
                        if(FieldRecord14.Recording&&(v=="wide"||v=="edge"||v=="post"||v=="steps"||v=="needles"))FieldRecord14.Slice(air,r,cam,folder,phase,v);
                        if(serial14)continue;
                        if(lite&&!budget14&&((v!="edge"&&v!="steps"&&v!="post"&&v!="needles"&&v!="wide")||phase=="squall"||phase=="easing"))continue;
                        var prev=RenderTexture.active;RenderTexture.active=rt;
                        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                        FieldRecord14.WriteNativePng(Path.Combine(folder,phase+"-"+v+".png"),tex);
                        rows.WriteLine(FormattableString.Invariant($"{phase},{v},{r.Domain.IncidentDepth*1000:F5},{ps.particleCount},{r.drift.magnitude*r.ReferenceSettlingSpeed:F2}"));
                    }
                    if(live && Array.IndexOf(args,"-bridgeViews14")>=0 && (phase=="squall"||phase=="settled")){
                        var dir=Path.Combine(folder,"bridge");Directory.CreateDirectory(dir);
                        foreach(var cameraId in new[]{"side","whorl"}){
                            if(cameraId=="side")g.StormCamera(new Vector3(10.43f,6.21f,3.04f),-34,16,6.2f);
                            else g.StormCamera(air.TreeTarget+new Vector3(.54f,-.35f,.48f),69,19,1.34f);
                            for(int j=0;j<7;j++)yield return null;
                            var prev=RenderTexture.active;RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                            FieldRecord14.WriteNativePng(Path.Combine(dir,phase+"-"+cameraId+".png"),tex);
                        }
                        View(g,air,"drip",.5f);
                        for(int j=0;j<7;j++)yield return null;
                    }
                    bool jointScan=Array.IndexOf(args,"-jointProbe14")>=0;
                    var scans=new System.Collections.Generic.List<string>();
                    if(phase=="first"&&Array.IndexOf(args,"-drumScan")>=0)scans.Add("corner");
                    if((jointScan||Array.IndexOf(args,"-jointSuite14")>=0)&&(phase=="first"||phase=="steady"))
                        scans.Add(phase=="first"?"edge":"post");
                    foreach(string region in scans){
                        View(g,air,region,.5f);
                        string dir=Path.Combine(folder,region=="corner"?"drum":region);Directory.CreateDirectory(dir);
                        if(region=="post"&&!jointScan)r.AuditMesh(Path.Combine(dir,"catchment14"));
                        foreach(int mask in new[]{7,1825,4096|7,71,39,8192|7,0,7}){
                            r.ReviewLayers(mask);
                            for(int j=0;j<10;j++)yield return null;
                            var prev=RenderTexture.active;RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                            FieldRecord14.WriteNativePng(Path.Combine(dir,mask+".png"),tex);
                        }
                        var vp=cam.nonJitteredProjectionMatrix*cam.worldToCameraMatrix;
                        using(var fp=new StreamWriter(Path.Combine(dir,"vp.txt")))
                            for(int k=0;k<4;k++)fp.WriteLine(FormattableString.Invariant($"{vp[k,0]:R} {vp[k,1]:R} {vp[k,2]:R} {vp[k,3]:R}"));
                    }
                    if(extended&&phase=="settled"&&Array.IndexOf(args,"-layerSweep14")>=0){
                        var folderAB=Path.Combine(folder,"layers");
                        Directory.CreateDirectory(folderAB);
                        int test=Array.IndexOf(args,"-filmSweep14")>=0?64:2048;
                        foreach(int mask in new[]{7,7|1024,7|test,7|256,7|512,1|1024|256|512}){
                            r.ReviewLayers(mask);
                            for(int j=0;j<9;j++)yield return null;
                            var prev=RenderTexture.active;RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                            FieldRecord14.WriteNativePng(Path.Combine(folderAB,mask+".png"),tex);
                        }
                        r.ReviewLayers(7);
                    }
                    if(Array.IndexOf(args,"-sectionStudy")>=0 && (phase=="first"||phase=="deep")){
                        bool thin=phase=="first";
                        if(!thin)View(g,air,"steps",.5f);
                        for(int j=0;j<7;j++)yield return null;
                        var vp=cam.nonJitteredProjectionMatrix*cam.worldToCameraMatrix;
                        using(var fp=new StreamWriter(Path.Combine(folder,phase+"-view.txt")))
                            for(int k=0;k<4;k++)fp.WriteLine(FormattableString.Invariant($"{vp[k,0]:R} {vp[k,1]:R} {vp[k,2]:R} {vp[k,3]:R}"));
                        r.SampleStock(Path.Combine(folder,phase+"-stock.bin"));
                        r.InspectProfile(Path.Combine(folder,phase+"-surface.bin"));
                        if(thin)r.InspectReturns(folder);
                        foreach(int mask in thin?new[]{135,519,23,7}:new[]{519,7}){
                            r.ReviewLayers(mask);
                            for(int j=0;j<7;j++)yield return null;
                            var prev=RenderTexture.active;RenderTexture.active=rt;
                            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                            FieldRecord14.WriteNativePng(Path.Combine(folder,phase+"-layer-"+mask+".png"),tex);
                        }
                    }
                    if(!solve&&!live&&!lite&&phase=="deep"){
                        var sun=Array.Find(UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None),
                            l=>l.type==LightType.Directional&&l.enabled);
                        var original=sun?sun.shadows:LightShadows.None;
                        foreach(var mode in new[]{"clay","unshadowed"}){
                            Shader.SetGlobalFloat("_JXInspectSurface",mode=="clay"?1:0);
                            if(sun&&mode=="unshadowed")sun.shadows=LightShadows.None;
                            foreach(var v in new[]{"steps","post","edge","eave"}){
                                View(g,air,v,.5f);
                                for(int j=0;j<9;j++)yield return null;
                                var prev=RenderTexture.active;RenderTexture.active=rt;
                                tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
                                FieldRecord14.WriteNativePng(Path.Combine(folder,mode+"-"+v+".png"),tex);
                            }
                        }
                        if(sun)sun.shadows=original;
                        Shader.SetGlobalFloat("_JXInspectSurface",0);
                    }
                    if(budget14||serial14){
                        string after=FieldRecord14.StockHash(r);
                        File.AppendAllText(Path.Combine(folder,"camera.csv"),phase+","+before+","+after+"\n");
                    }
                    stage++;
                    if(phase=="deep"&&Array.IndexOf(args,"-stopDeep14")>=0)break;
                    if(phase=="deep"&&Array.IndexOf(args,"-saveDeep14")>=0){
                        var deepDir=Directory.CreateDirectory(Path.Combine(folder,"deep")).FullName;
                        r.AuditMesh(Path.Combine(deepDir,"catchment14"));
                    }
                    if(phase=="steady"&&jointScan)break;
                    if(phase=="first"&&Array.IndexOf(args,"-columnProbe14")>=0)break;
                }
            }
        }else{
            // The input history is identical for each build. Real time resumes before timing.
            Time.captureDeltaTime=.1f;View(g,air,"wide",0);
            for(int i=0;i<92;i++)yield return null;
            g.StormInput(0,false);Time.captureDeltaTime=0;
            for(int i=0;i<32;i++)yield return null;
            var rows=new System.Collections.Generic.List<string>(1600);
            rows.Add("round,view,frame,ms,allocated_mb,driver_mb,staggered_frames,incident_mm");
            int initialStagger=r.StaggeredSnowFrames;
            string[] route={"wide","post","eave","return","steps","tree","back"};
            double last=Time.realtimeSinceStartupAsDouble;
            for(int run=1;run<=3;run++){
                foreach(string view in route){
                    for(int j=0;j<60;j++){
                        View(g,air,view,j/59f);yield return null;
                        double now=Time.realtimeSinceStartupAsDouble;
                        rows.Add(FormattableString.Invariant($"{run},{view},{j},{1000*(now-last):F6},{Profiler.GetTotalAllocatedMemoryLong()/1048576},{Profiler.GetAllocatedMemoryForGraphicsDriver()/1048576},{r.StaggeredSnowFrames-initialStagger},{r.Domain.IncidentDepth*1000:F7}"));
                        last=now;
                    }
                }
                Debug.Log($"SNOW_ROUND {run}");
            }
            Debug.Log($"SNOW_STAGGER {r.StaggeredSnowFrames-initialStagger}");
            File.WriteAllLines(Path.Combine(folder,"timing.csv"),rows);
        }
        if(budget14)r.AuditMesh(Path.Combine(folder,"catchment14"));
        Debug.Log("SNOW_ROUTE_DONE");cam.targetTexture=null;rt?.Release();EditorApplication.Exit(0);
    }
}