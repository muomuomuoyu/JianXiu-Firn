using UnityEngine;
using UnityEditor;
using UnityEngine.Profiling;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
using System.Collections;

#if UNITY_EDITOR_WIN
// DX11 can fail texture creation before the driver allocation counter
// changes. Check Windows commit headroom in our isolated batch tests only.
[InitializeOnLoad]
internal static class SnowTestMemory {
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Status {
        internal uint length,load;
        internal ulong physical,freePhysical,commit,freeCommit,space,freeSpace,reserved;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref Status status);
    static double next;
    static ulong minimum=ulong.MaxValue;
    static SnowTestMemory(){
        if(!Application.isBatchMode)return;
        var argv=Environment.GetCommandLineArgs();
        int i=Array.IndexOf(argv,"-executeMethod");
        if(i<0||i+1>=argv.Length)return;
        bool compute=argv[i+1]=="SnowRoute.Solve";
        bool unified=argv[i+1]=="SnowRoute.Synchronous" && Array.IndexOf(argv,"-syncHall14")>=0;
        // Three-view A/B measured 1209 MiB lower peak private commit.
        // Only the shared-timber configuration has the smaller pending
        // allocation. All per-stage and the 2048 MiB live guard stay on.
        bool sharedTimber=unified && Array.IndexOf(argv,"-sharedTimber14")>=0;
        switch(argv[i+1]){
            case "CoreServer14.Start":
                if(Array.IndexOf(argv,"-jxGuard14")<0)return;
                StormAir.BeforeStormAllocation=reserve=>Check(reserve,false);
                EditorApplication.update+=Poll;
                return;
            case "SnowRoute.Solve":case "SnowRoute.Synchronous":break;
            case "StormSoak.Start":case "StormReview.Start":case "StormFilm.Start":case "SnowRoute.Start":
            case "ContinuityReview.Start":case "RoofSweep.Start":break;
            default:return;
        }
        StormAir.BeforeStormAllocation=reserve=>{
            // Release temporary survey arrays after the architecture is
            // uploaded, before allocating the valley. Batch load only.
            if(reserve==4096){
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            Check(reserve,false);
        };
        EditorApplication.playModeStateChanged+=s=>{
            if(s==PlayModeStateChange.ExitingEditMode)Check(compute?6656ul:sharedTimber?8576ul:unified?9472ul:11264ul,true);
        };
        EditorApplication.update+=Poll;
    }
    static void Poll(){
        double now=EditorApplication.timeSinceStartup;
        if(now<next)return;
        next=now+1;
        if(EditorApplication.isPlaying)Check(2048,false);
    }
    static void Check(ulong reserve,bool start){
        Status info=default;
        info.length=(uint)System.Runtime.InteropServices.Marshal.SizeOf<Status>();
        if(!GlobalMemoryStatusEx(ref info))return;
        ulong free=info.freeCommit>>20;
        if(start || free<minimum && (minimum==ulong.MaxValue || minimum-free>=1024)){
            Debug.Log($"SNOW_COMMIT {free} MiB available, reserve {reserve} MiB, mono {GC.GetTotalMemory(false)>>20}, driver {UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver()>>20}, managed heap {UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong()>>20}");
            minimum=free;
        }
        if(free>=reserve)return;
        EditorApplication.update-=Poll;
        Debug.LogError($"SNOW_TEST_INCOMPLETE Low Windows commit headroom ({free} MiB). Retry after other jobs finish.");
        EditorApplication.Exit(12);
        if(reserve==2304)throw new OperationCanceledException("Insufficient commit during gallery import");
    }
}
#endif

[InitializeOnLoad]
public static class StormSoak {
    const string Key="Snow08.Soak";
    static StormSoak(){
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
    static IEnumerator Run(StormAir air){
        ShaderUtil.allowAsyncCompilation=false;
        yield return null;
        var g=air.gallery;
        var r=g.region;
        var cam=g.source.eye;
        bool repeat=Array.IndexOf(Environment.GetCommandLineArgs(),"-repeat")>=0;
        var argv=Environment.GetCommandLineArgs();
        int option=Array.IndexOf(argv,"-cycles");
        int cycles=option>=0?int.Parse(argv[option+1]):1;
        if(cycles<1||cycles>360)throw new ArgumentOutOfRangeException(nameof(cycles));
        int name=Array.IndexOf(argv,"-soakFolder");
        string folder=name>=0?argv[name+1]:repeat?"endurance":"soak";
        if(!System.Text.RegularExpressions.Regex.IsMatch(folder,"^[a-zA-Z0-9_-]+$"))throw new ArgumentException();
        var dir=Path.GetFullPath("../"+folder);
        if(File.Exists(Path.Combine(dir,"frames.csv")))throw new IOException("Choose a fresh soak folder");
        Directory.CreateDirectory(dir);
        var rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();cam.targetTexture=rt;cam.aspect=2560f/1105f;cam.allowDynamicResolution=false;
        var ps=g.GetComponentInChildren<ParticleSystem>();
        g.ShowStormDetail();g.StormInput(0,true);g.StormBookmark(1);
        while(r.Domain.IncidentDepth<.095)yield return null;
        g.StormInput(0,false);
        for(int i=0;i<80;i++)yield return null;
        double duration=240.0*cycles;
        Debug.Log($"SNOW_SOAK_BEGIN {SystemInfo.graphicsDeviceName} {QualitySettings.names[QualitySettings.GetQualityLevel()]}");
        using(var proc=System.Diagnostics.Process.GetCurrentProcess())
        using(var log=new StreamWriter(Path.Combine(dir,"frames.csv"))){
            log.WriteLine("frame,t,ms,stage,view,incident_mm,particles,unity_mb,driver_mb,managed_mb,resident_mb,gc");
            double start=Time.realtimeSinceStartupAsDouble,last=start,mark=0;
            long allocated=0,driver=0,managed=0,resident=0;
            int stage=0,view=1,frames=0;
            var text=new char[256];
            while(last-start<duration){
                double t=(last-start)%240.0;
                int next=t<60?0:t<120?1:t<200?2:3;
                int shot=t>=103&&t<111?25:t>=150&&t<159?3:1;
                if(stage!=next){stage=next;g.StormInput(stage,false);}
                if(shot!=view){view=shot;g.StormBookmark(view);}
                if(view==1)g.StormOrbit((float)(.13*Math.Cos(t*.42)));
                yield return null;
                double now=Time.realtimeSinceStartupAsDouble;
                if(now-start>=mark){
                    proc.Refresh();resident=proc.WorkingSet64;
                    if(resident==0)resident=-1048576; // unavailable under some Editor/Mono versions
                    allocated=Profiler.GetTotalAllocatedMemoryLong();
                    driver=Profiler.GetAllocatedMemoryForGraphicsDriver();
                    managed=Profiler.GetMonoUsedSizeLong();
                    if((int)mark%30==0)Debug.Log($"SNOW_SOAK {mark}s {frames} frames {driver>>20} MB");
                    log.Flush();mark=Math.Floor(now-start)+1;
                }
                // Record every frame. Avoid building 350,000 boxed argument
                // arrays and intermediate strings in a two-hour trace.
                int head=0;
                void Comma(){text[head++]=',';}
                void Integer(long x){
                    if(!x.TryFormat(text.AsSpan(head),out int n,default,System.Globalization.CultureInfo.InvariantCulture))throw new IOException();
                    head+=n;
                }
                void Decimal(double x,string format){
                    if(!x.TryFormat(text.AsSpan(head),out int n,format.AsSpan(),System.Globalization.CultureInfo.InvariantCulture))throw new IOException();
                    head+=n;
                }
                Integer(frames++);Comma();Decimal(now-start,"F6");Comma();Decimal(1000*(now-last),"F6");Comma();
                Integer(stage);Comma();Integer(view);Comma();Decimal(r.Domain.IncidentDepth*1000,"F7");Comma();
                Integer(ps.particleCount);Comma();Integer(allocated>>20);Comma();Integer(driver>>20);Comma();
                Integer(managed>>20);Comma();Integer(resident>>20);Comma();Integer(GC.CollectionCount(0));
                log.WriteLine(text,0,head);
                last=now;
            }
        }
        r.paused=true;
        var path=Path.Combine(dir,"canopy.csv");
        air.AuditForest(path,"settled");
        if(ps.particleCount!=0)throw new Exception("Stop did not drain precipitation");
        r.Domain.Reset();r.Sync();air.AuditForest(path,"reset");
        cam.targetTexture=null;rt.Release();
        Debug.Log("SNOW_SOAK_DONE");
        EditorApplication.Exit(0);
    }
}