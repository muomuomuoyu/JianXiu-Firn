using UnityEngine;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
namespace JianXiu.Snow104.Editor{
    internal static class Profile104{
        public static IEnumerator Measure(Dynamic104 d,Inspection104 v,string path,bool diagnostic){
            int sync=QualitySettings.vSyncCount,rate=Application.targetFrameRate;
            Debug.Log($"104 Perf {Screen.width}x{Screen.height} vsync {sync} target {rate} {SystemInfo.graphicsDeviceName}");
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            using var main=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread",1);
            using var render=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Render Thread",1);
            using var tri=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count",1);
            using var batches=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count",1);
            var timings=new FrameTiming[1];
            var list=new List<string>(3000){"state,ms,cpuMs,renderMs,gpuMs,tris,draws,packet"};
            var modes=diagnostic?new[]{"live","held","building","snow","empty","live2"}:new[]{"live","live2","orbit","post","stairs","roof","moveStairs","moveTiles","movePost","orbit2"};
            try{
                foreach(string mode in modes){
                    bool isolate=mode=="building"||mode=="empty"||mode=="snow"||mode=="held";
                    d.Pause(isolate);
                    v.Select(mode=="post"?6:mode=="stairs"||mode=="moveStairs"?10:mode=="roof"||mode=="moveTiles"?12:mode=="movePost"?16:0);
                    v.house.gameObject.SetActive(mode!="snow"&&mode!="empty");
                    v.snow.gameObject.SetActive(mode!="building"&&mode!="empty");
                    for(int j=0;j<17;j++)yield return null;
                    double start=Time.realtimeSinceStartupAsDouble,last=start;
                    int frames=0;
                    while(last-start<(diagnostic?2.6:5)){
                        if(mode.StartsWith("move"))v.eye.transform.RotateAround(v.OrbitFocus,Vector3.up,Time.unscaledDeltaTime*6);
                        if(mode=="orbit"||mode=="orbit2")v.eye.transform.RotateAround(new Vector3(0,7.55f,0),Vector3.up,Time.unscaledDeltaTime*12);
                        FrameTimingManager.CaptureFrameTimings();
                        yield return null;
                        double now=Time.realtimeSinceStartupAsDouble;
                        var gpu=FrameTimingManager.GetLatestTimings(1,timings)>0?timings[0].gpuFrameTime:0;
                        list.Add(System.FormattableString.Invariant($"{mode},{1000*(now-last):F4},{main.LastValue*1e-6:F4},{render.LastValue*1e-6:F4},{gpu:F4},{tri.LastValue},{batches.LastValue},{d.packet}"));
                        last=now;frames++;
                    }
                    Debug.Log($"104 perf {mode} {frames/(last-start):F2} FPS");
                    File.WriteAllLines(Path.Combine(path,diagnostic?"before.csv":"after.csv"),list);
                }
            }finally{
                v.Select(0);v.Visibility(true,true);d.Pause(false);
                QualitySettings.vSyncCount=sync;Application.targetFrameRate=rate;
            }
            Debug.Log("104 profile complete");
        }
    }
}