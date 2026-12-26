using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using JianXiu.Snow;
using JianXiu.R16;
using System.IO;
using System;
using System.Collections;

[InitializeOnLoad]
public static class ContinuityReview {
    const string Key="Snow08.Continuity";
    static ContinuityReview(){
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
        Time.captureDeltaTime=.1f;
        yield return null;
        var g=air.gallery;
        var r=g.region;
        var cam=g.source.eye;
        var argv=Environment.GetCommandLineArgs();
        int a=Array.IndexOf(argv,"-caseId");
        var key=a>=0?argv[a+1]:"default";
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,"^[a-zA-Z0-9_-]+$"))throw new ArgumentException();
        var dir=Path.GetFullPath("../"+key);
        Directory.CreateDirectory(dir);
        bool iso=Array.IndexOf(argv,"-layers")>=0;
        var rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();cam.targetTexture=rt;cam.aspect=2560f/1105f;cam.allowDynamicResolution=false;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false,false);
        void Shot(string label){
            var prev=RenderTexture.active;RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
            var bytes=tex.EncodeToPNG();
            if(bytes.Length<30000)throw new Exception("Invalid image "+label);
            File.WriteAllBytes(Path.Combine(dir,label+".png"),bytes);
            Debug.Log(FormattableString.Invariant($"QA_FRAME {label} {r.Domain.IncidentDepth*1000:F5} {g.SnowDetail}"));
        }
        air.enhanced=false;
        r.EnableMassAudit(true);
        g.ShowStormDetail();g.StormInput(0,true);
        g.StormBookmark(25);
        var ps=g.GetComponentInChildren<ParticleSystem>();
        ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.useAutoRandomSeed=false;ps.randomSeed=108;
        var render=ps.GetComponent<ParticleSystemRenderer>();render.enabled=false;
        void Grove(){air.inspectForest=true;g.StormCamera(air.TreeTarget,74,5,11.3f);}
        void Sample(string label)=>air.AuditForest(Path.Combine(dir,"canopy.csv"),label);
        r.paused=true;Grove();
        for(int i=0;i<12;i++)yield return null;
        Sample("dry");Shot("grove-dry");
        air.inspectForest=false;g.StormBookmark(25);
        r.paused=false;
        for(int i=0;i<190;i++){
            if(i==15||i==78||i==108||i==163)Grove();
            if(i==92)g.StormInput(1,true);
            if(i==121)g.StormInput(2,true);
            if(i==160)g.StormInput(3,true);
            yield return null;
            if(i==24||i==89||i==119||i==180){
                Sample("step-"+i);Shot("grove-"+i);
                if(i==119){
                    r.paused=true;air.FlightCheck(true);
                    for(int t=0;t<6;t++)yield return null;
                    Shot("grove-no-flight");air.FlightCheck(false);
                    r.paused=false;
                }
                air.inspectForest=false;g.StormBookmark(25);
            }
            if(i==11||i==70||i==157)Shot("roof-"+i);
        }
        r.paused=true;Time.captureDeltaTime=1f/30;
        Sample("held");
        r.AuditMesh(Path.Combine(dir,"bed"));
        r.WriteFormedPrisms(Path.Combine(dir,"prisms.bin"),new Bounds(new Vector3(-4.85f,14.83f,-3.62f),new Vector3(3,3,3)));
        foreach(string view in new[]{"roof","raised","eave","pillar","neck","back","wide","lion","drift","bank","rim","corner"}){
            if(view=="roof")g.StormBookmark(25);
            if(view=="raised")g.StormCamera(new Vector3(-4.85f,14.83f,-3.62f),11,51,1.58f);
            if(view=="eave")g.StormCamera(new Vector3(-3.7f,15.23f,-2.61f),-32,28,7.3f);
            if(view=="pillar")g.StormBookmark(3);
            if(view=="neck")g.StormCamera(new Vector3(-5.67f,1.38f,-4.50f),-15,14,1.50f);
            if(view=="back")g.StormCamera(new Vector3(-5.67f,1.38f,-4.50f),39,23,1.80f);
            if(view=="wide")g.StormBookmark(1);
            if(view=="lion")g.StormBookmark(20);
            if(view=="drift")g.StormCamera(new Vector3(8.76f,1.68f,1.295f),-101,20,3.8f);
            if(view=="bank")g.StormCamera(new Vector3(7.84f,8.51f,-3.04f),-78,20,3.7f);
            if(view=="rim")g.StormCamera(new Vector3(-4.67f,14.73f,-3.85f),4,42,1.06f);
            if(view=="corner")g.StormCamera(new Vector3(6.7f,15.1f,4.0f),-143,36,3.5f);
            r.ReviewLayers(15);
            for(int j=0;j<10;j++)yield return null;
            Shot(view);
            if(view=="wide")r.AuditMesh(Path.Combine(dir,"far"));
            if(view=="raised"||view=="rim"||view=="corner"){
                g.ToggleSnowDetail();
                for(int j=0;j<8;j++)yield return null;
                Shot(view+"-standard");
                g.ToggleSnowDetail();
            }
            if(iso&&(view=="roof"||view=="rim"||view=="raised")){
                foreach(int m in new[]{1,4,5,11,31,47,63,79}){
                    r.ReviewLayers(m);for(int j=0;j<4;j++)yield return null;
                    Shot(view+"-only-"+m);
                }
            }
        }
        r.ReviewLayers(15);
        Sample("hidden");
        air.inspectForest=true;air.FlightCheck(true);
        g.StormCamera(new Vector3(23.65f,.96f,-6.34f),86,18,4.2f);
        for(int j=0;j<12;j++)yield return null;
        Shot("floor-loaded");air.GroundCheck(true);
        for(int j=0;j<12;j++)yield return null;
        Shot("floor-bare");Sample("without-fall");air.GroundCheck(false);
        for(int j=0;j<12;j++)yield return null;
        Shot("floor-restored");Sample("restored");air.FlightCheck(false);
        air.inspectForest=false;
        if(Array.IndexOf(argv,"-quickReview")>=0){
            Debug.Log("CONTINUITY_DONE");cam.targetTexture=null;rt.Release();EditorApplication.Exit(0);yield break;
        }
        r.VerifyPresentationSync();
        r.Domain.Reset();r.Sync();r.paused=true;
        Sample("reset");
        r.AuditMesh(Path.Combine(dir,"empty"));
        g.StormInput(0,false);
        r.paused=false;
        Time.captureDeltaTime=.1f;
        for(int i=0;i<60;i++)yield return null;
        r.paused=true;
        if(Math.Abs(r.Domain.IncidentDepth-.00005)>.000001)throw new Exception("Real-rate test failed");
        r.AuditMesh(Path.Combine(dir,"natural"));
        Sample("natural");
        Debug.Log(FormattableString.Invariant($"QA_NATURAL {r.Domain.IncidentDepth*1000:F6} mm"));
        Debug.Log("CONTINUITY_DONE");
        cam.targetTexture=null;rt.Release();Time.captureDeltaTime=0;
        EditorApplication.Exit(0);
    }
}
