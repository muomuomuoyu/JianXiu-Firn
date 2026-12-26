using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.SnowLabV3
{
    public sealed class PerformanceRoute : MonoBehaviour
    {
        #if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long ticks);
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long hz);
        #endif
        static long HostTicks(){
            #if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if(QueryPerformanceCounter(out long ticks))return ticks;
            #endif
            return System.Diagnostics.Stopwatch.GetTimestamp();
        }
        public static string Arg(string key){
            var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,key);
            return i<0||i+1>=args.Length?null:args[i+1];
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void PlayerEntry(){
            if(Application.isEditor||Arg("-snowBench")==null)return;
            var room=FindFirstObjectByType<SpecimenRoom>();
            if(!room){Application.Quit(5);return;}room.Automated=true;
            var runner=room.gameObject.AddComponent<PerformanceRoute>();
            runner.Begin(room,Arg("-snowBench"),Application.Quit);
        }
        CustomSampler gpu;
        Camera cameraView;
        void Marker(ScriptableRenderContext ctx,Camera view,bool begin){
            if(view!=cameraView)return;
            var cmd=CommandBufferPool.Get();if(begin)cmd.BeginSample(gpu);else cmd.EndSample(gpu);
            ctx.ExecuteCommandBuffer(cmd);CommandBufferPool.Release(cmd);
        }
        void StartCam(ScriptableRenderContext c,Camera v)=>Marker(c,v,true);
        void EndCam(ScriptableRenderContext c,Camera v)=>Marker(c,v,false);
        public void Begin(SpecimenRoom room,string folder,Action<int> quit){StartCoroutine(Run(room,folder,quit));}
        IEnumerator Run(SpecimenRoom room,string folder,Action<int> quit){
            Directory.CreateDirectory(folder);room.Automated=true;
            var errors=new List<string>();
            Application.LogCallback onLog=(m,s,t)=>{if(t==LogType.Exception||t==LogType.Error||t==LogType.Assert)errors.Add(m);};
            Application.logMessageReceived+=onLog;
            File.WriteAllText(Path.Combine(folder,"environment.txt"),Application.unityVersion+"\n"+SystemInfo.graphicsDeviceType+"\n"+
                SystemInfo.graphicsDeviceName+"\n"+SystemInfo.processorType+"\nDedicated adapter capacity (MiB): "+SystemInfo.graphicsMemorySize+
                "\nEditor: "+Application.isEditor+"\nDevelopment: "+Debug.isDebugBuild+"\nTarget: 1920x1080\n");
            cameraView=room.view;cameraView.enabled=false;
            var rt=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);rt.Create();cameraView.targetTexture=rt;
            File.AppendAllText(Path.Combine(folder,"environment.txt"),"Explicit capture color+D24 target bytes: "+Profiler.GetRuntimeMemorySizeLong(rt)+"\nPipeline: "+GraphicsSettings.currentRenderPipeline.name+"\n");
            #if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            QueryPerformanceFrequency(out long clockHz);File.AppendAllText(Path.Combine(folder,"environment.txt"),"Host QPC frequency: "+clockHz+"\n");
            #endif
            QualitySettings.vSyncCount=0;Time.captureDeltaTime=1f/60;Application.targetFrameRate=-1;
            yield return null;
            Profiler.enabled=true;
            #if UNITY_EDITOR
            UnityEditorInternal.ProfilerDriver.SetAreaEnabled(ProfilerArea.GPU,true);
            #endif
            gpu=CustomSampler.Create("SnowLabV03.1080p",true);var gr=gpu.GetRecorder();gr.enabled=true;
            RenderPipelineManager.beginCameraRendering+=StartCam;RenderPipelineManager.endCameraRendering+=EndCam;
            var timing=new FrameTiming[1];
            using(var main=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread"))
            using(var draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count"))
            using(var tris=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count"))
            using(var sets=ProfilerRecorder.StartNew(ProfilerCategory.Render,"SetPass Calls Count"))
            using(var gfx=ProfilerRecorder.StartNew(ProfilerCategory.Memory,"Gfx Used Memory"))
            using(var tex=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Render Textures Bytes"))
            using(var passes=new StreamWriter(Path.Combine(folder,"passes.csv")))
            using(var data=new StreamWriter(Path.Combine(folder,"route.csv"))){
                passes.WriteLine("run,batched,sample,marker,positive_cpu_samples,mean_cpu_ms,positive_gpu_samples,mean_gpu_ms");
                data.WriteLine("run,batched,sample,frame,frame_ms,main_ms,camera_gpu_ms,gpu_frame_ms,gfx_bytes,rt_bytes,draws,triangles,setpass,elapsed_ticks");
                for(int pair=0;pair<3;pair++)for(int variant=0;variant<2;variant++){
                    bool batched=((pair+variant)%2)==1;
                    foreach(Sample s in Enum.GetValues(typeof(Sample))){
                        UnityEngine.Random.InitState(1000+(int)s);room.ResetSample(s,batched);yield return null;
                        if(room.Weather)room.Weather.AutomaticLightning=false;
                        if(pair==0&&batched){
                            room.Frame(1,0);cameraView.Render();var old=RenderTexture.active;RenderTexture.active=rt;
                            var still=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                            still.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);File.WriteAllBytes(Path.Combine(folder,s+".png"),still.EncodeToPNG());
                            Destroy(still);RenderTexture.active=old;
                        }
                        for(int warm=0;warm<25;warm++){room.Frame(1,0);cameraView.Render();yield return null;}
                        var names=new List<string>();Sampler.GetNames(names);
                        var chosen=names.Where(n=>n.StartsWith("SnowLab.",StringComparison.Ordinal)||n.IndexOf("Volumetric",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("Shadow Maps",StringComparison.OrdinalIgnoreCase)>=0||
                            n.IndexOf("TransparentForward",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("Render Transparent",StringComparison.OrdinalIgnoreCase)>=0||
                            n.IndexOf("Depth Prepass",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("Forward Opaque",StringComparison.OrdinalIgnoreCase)>=0).Distinct().OrderByDescending(n=>n.StartsWith("SnowLab.",StringComparison.Ordinal)).Take(48).ToArray();
                        var markers=chosen.Select(n=>Sampler.Get(n).GetRecorder()).ToArray();foreach(var m in markers)m.enabled=true;
                        var totals=new double[markers.Length,4];
                        double then=Time.realtimeSinceStartupAsDouble;
                        int routeFrames=Mathf.RoundToInt(SpecimenRoom.Duration(s,2)*60f);
                        for(int f=0;f<routeFrames;f++){
                            // Identical pose, event schedule and 1080p transform for both render paths.
                            float t=f/60f;room.Frame(2,t);
                            FrameTimingManager.CaptureFrameTimings();room.PrepareRender();cameraView.Render();yield return null;
                            double now=Time.realtimeSinceStartupAsDouble, ms=1000*(now-then);then=now;
                            bool got=FrameTimingManager.GetLatestTimings(1,timing)>0;
                            for(int mi=0;mi<markers.Length;mi++){
                                var marker=markers[mi];long cpu=marker.elapsedNanoseconds,gm=marker.gpuElapsedNanoseconds;
                                if(cpu>0){totals[mi,0]++;totals[mi,1]+=cpu*1e-6;}if(gm>0){totals[mi,2]++;totals[mi,3]+=gm*1e-6;}
                            }
                            data.WriteLine(FormattableString.Invariant($"{pair+1},{(batched?1:0)},{s},{f},{ms:F4},{main.LastValue*1e-6:F4},{gr.gpuElapsedNanoseconds*1e-6:F4},{(got?timing[0].gpuFrameTime:0):F4},{gfx.LastValue},{tex.LastValue},{draws.LastValue},{tris.LastValue},{sets.LastValue},{HostTicks()}"));
                        }
                        for(int mi=0;mi<markers.Length;mi++){
                            passes.WriteLine(FormattableString.Invariant($"{pair+1},{(batched?1:0)},{s},{chosen[mi].Replace(',',' ')},{totals[mi,0]},{totals[mi,1]/Math.Max(1,totals[mi,0]):F5},{totals[mi,2]},{totals[mi,3]/Math.Max(1,totals[mi,2]):F5}"));
                            markers[mi].enabled=false;
                        }
                        passes.Flush();
                        data.Flush();
                    }
                }
            }
            using(var cost=new StreamWriter(Path.Combine(folder,"weather-cost.csv"))){
                cost.WriteLine("repeat,variant,frame,frame_ms,camera_gpu_ms,gpu_frame_ms");
                var sequence=new[]{"full","no-grains","no-drift","no-volumetrics","full"};
                for(int repeat=0;repeat<2;repeat++)for(int k=0;k<sequence.Length;k++){
                    string variant=sequence[repeat==0?k:sequence.Length-1-k];
                    room.ResetSample(Sample.Storm,true);yield return null;room.Weather.AutomaticLightning=false;
                    foreach(var mr in room.Weather.GetComponentsInChildren<MeshRenderer>()){
                        string shaderName=mr.sharedMaterial?mr.sharedMaterial.shader.name:"";
                        if(variant=="no-grains"&&shaderName.EndsWith("Grains",StringComparison.Ordinal)||
                            variant=="no-drift"&&shaderName.EndsWith("GroundDrift",StringComparison.Ordinal))mr.enabled=false;
                    }
                    if(variant=="no-volumetrics"){
                        foreach(var vol in room.Weather.GetComponentsInChildren<Volume>())
                            if(vol.sharedProfile&&vol.sharedProfile.TryGet<Fog>(out var fog))fog.enableVolumetricFog.Override(false);
                        foreach(var bank in room.Weather.GetComponentsInChildren<LocalVolumetricFog>())bank.enabled=false;
                    }
                    for(int i=0;i<30;i++){room.Frame(1,0);cameraView.Render();yield return null;}
                    double previous=Time.realtimeSinceStartupAsDouble;
                    for(int i=0;i<120;i++){
                        room.Frame(1,0);FrameTimingManager.CaptureFrameTimings();cameraView.Render();yield return null;
                        double now=Time.realtimeSinceStartupAsDouble;
                        bool valid=FrameTimingManager.GetLatestTimings(1,timing)>0;
                        cost.WriteLine(FormattableString.Invariant($"{repeat+1},{variant},{i},{(now-previous)*1000:F5},{gr.gpuElapsedNanoseconds*1e-6:F5},{(valid?timing[0].gpuFrameTime:0):F5}"));
                        previous=now;
                    }
                }
            }
            Profiler.logFile=Path.Combine(folder,"high-route.raw");Profiler.enableBinaryLog=true;Profiler.enabled=true;
            for(int i=0;i<16;i++){cameraView.Render();yield return null;}
            Profiler.enabled=false;Profiler.enableBinaryLog=false;Profiler.logFile="";
            RenderPipelineManager.beginCameraRendering-=StartCam;RenderPipelineManager.endCameraRendering-=EndCam;
            Application.logMessageReceived-=onLog;File.WriteAllLines(Path.Combine(folder,"errors.txt"),errors);
            cameraView.targetTexture=null;rt.Release();Destroy(rt);File.WriteAllText(Path.Combine(folder,"done.txt"),"finished");
            quit(errors.Count==0?0:3);
        }
    }
}
