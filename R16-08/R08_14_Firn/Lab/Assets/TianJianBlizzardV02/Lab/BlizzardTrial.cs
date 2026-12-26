#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.BlizzardV02
{
    // Instantiated only by the explicit batch acceptance entry point.
    public sealed class BlizzardTrial : MonoBehaviour
    {
        string output;
        Action<int> finish;
        WeatherManager weather;
        SnowSurfaceSystem surface;
        StormLightning storm;
        BlizzardTestWalker walker;
        Camera view;
        RenderTexture target;
        CustomSampler cameraSampler;
        Recorder cameraRecorder;
        void CameraBegin(ScriptableRenderContext context, Camera camera)
        {
            if (camera != view) return;
            var cmd = CommandBufferPool.Get();
            cmd.BeginSample(cameraSampler); context.ExecuteCommandBuffer(cmd); CommandBufferPool.Release(cmd);
        }
        void CameraEnd(ScriptableRenderContext context, Camera camera)
        {
            if (camera != view) return;
            var cmd = CommandBufferPool.Get();
            cmd.EndSample(cameraSampler); context.ExecuteCommandBuffer(cmd); CommandBufferPool.Release(cmd);
        }
        readonly List<string> errors = new List<string>();
        readonly StringBuilder measurements = new StringBuilder();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public void Begin(string directory, Action<int> done)
        {
            output = directory; finish = done;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Guard(Run()));
        }
        public void BeginSupplement(string directory, Action<int> done, Func<Action<string,object>,IEnumerator> measure)
        {
            output = directory;
            finish = done;
            Application.logMessageReceived += OnLog;
            StartCoroutine(Guard(Supplement(measure)));
        }
        IEnumerator Supplement(Func<Action<string,object>,IEnumerator> measure)
        {
            Result("utc", DateTime.UtcNow.ToString("O", Inv));
            Result("engine", Application.unityVersion);
            Result("play_mode", Application.isPlaying);
            Result("device", SystemInfo.graphicsDeviceType);
            Result("gpu", SystemInfo.graphicsDeviceName);
            Result("scene", UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            yield return new WaitForSecondsRealtime(1.5f);
            yield return measure(Result);
            Application.logMessageReceived -= OnLog;
            Result("observed_errors", errors.Count);
            File.WriteAllLines(Path.Combine(output,"playmode-errors.txt"), errors);
            finish(errors.Count == 0 ? 0 : 2);
        }
        IEnumerator Guard(IEnumerator run)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(run);
            while (stack.Count > 0)
            {
                object next;
                try
                {
                    var current=stack.Peek();
                    if (!current.MoveNext()) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                    next=current.Current;
                    if (next is IEnumerator inner) { stack.Push(inner); continue; }
                }
                catch(Exception e)
                {
                    File.WriteAllText(Path.Combine(output,"trial-exception.txt"),e.ToString());
                    finish(4); yield break;
                }
                yield return next;
            }
        }
        void OnLog(string message,string trace,LogType kind)
        {
            if ((kind == LogType.Error || kind == LogType.Exception || kind == LogType.Assert) && errors.Count < 60)
                errors.Add(message + "\n" + trace);
        }
        void Result(string key, object value)
        {
            var text = value is IFormattable f ? f.ToString(null,Inv) : value.ToString();
            measurements.AppendLine(key + "\t" + text);
            File.WriteAllText(Path.Combine(output,"observations.tsv"),measurements.ToString());
        }
        static IEnumerator Seconds(float duration)
        {
            var until=Time.time+duration;
            while(Time.time<until) yield return null;
        }
        void Shot(string file, Vector3 pos, Vector3 aim, float fov)
        {
            view.transform.position=pos; view.transform.LookAt(aim); view.fieldOfView=fov;
            view.Render();
            var old=RenderTexture.active; RenderTexture.active=target;
            var cpu=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            cpu.ReadPixels(new Rect(0,0,target.width,target.height),0,0); cpu.Apply();
            File.WriteAllBytes(Path.Combine(output,file+".png"),cpu.EncodeToPNG());
            Destroy(cpu); RenderTexture.active=old;
        }
        void StateTest()
        {
            var open=GameObject.Find("Open snowfield").GetComponent<SnowReceiver>();
            var bridge=GameObject.Find("High bridge test").GetComponent<SnowReceiver>();
            var tread=GameObject.Find("Granite tread 4").GetComponent<SnowReceiver>();
            var terrain=GameObject.Find("Terrain arrival bank").GetComponent<SnowReceiver>();
            Vector3 outdoor=new Vector3(2,0,-1), indoor=new Vector3(6,0,3.7f);
            open.TryDepth(outdoor, Vector3.up,out var exposed);
            open.TryDepth(indoor, Vector3.up,out var sheltered);
            Result("depth_open_m",exposed); Result("depth_sheltered_m",sheltered);
            Result("exposure_open",weather.ExposureAt(outdoor)); Result("exposure_sheltered",weather.ExposureAt(indoor+Vector3.up*.35f));
            var top=new Vector3(-7,1.745f,-.5f);
            Result("bridge_stamp",surface.Stamp(bridge,top,Vector3.up,Vector3.forward,new Vector2(.5f,.7f),1,SnowStampShape.Foot));
            Result("bridge_upper_state",surface.SampleState(bridge,top));
            Result("under_bridge_state",surface.SampleState(open,new Vector3(top.x,0,top.z)));
            Vector3 step=new Vector3(0,.64f,7.89f);
            Result("step_stamp",surface.Stamp(tread,step,Vector3.up,Vector3.forward,new Vector2(.18f,.3f),1,SnowStampShape.Foot));
            Result("step_state",surface.SampleState(tread,step));
            var terrainObj=terrain.GetComponent<Terrain>(); var p=terrain.transform.position+new Vector3(4,0,4);
            p.y=terrainObj.SampleHeight(p)+terrain.transform.position.y;
            Result("terrain_depth_query",terrain.TryDepth(p,Vector3.up,out var td)); Result("terrain_depth_m",td);
        }
        IEnumerator Run()
        {
            yield return null;
            weather=WeatherManager.Active; surface=weather.GetComponent<SnowSurfaceSystem>();
            weather.quality=2;
            storm=weather.GetComponent<StormLightning>();
            walker=FindFirstObjectByType<BlizzardTestWalker>();
            view=Camera.main; var orbit=view.GetComponent<BlizzardOrbitCamera>(); orbit.enabled=false;
            view.GetComponent<HDAdditionalCameraData>().antialiasing=HDAdditionalCameraData.AntialiasingMode.None;
            target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            target.Create(); view.targetTexture=target;
            view.transform.position=new Vector3(-2.2f,2.1f,-8.6f); view.transform.LookAt(new Vector3(1,2.1f,4.4f));
            walker.ExternalControl=true;
            Result("utc",DateTime.UtcNow.ToString("O")); Result("engine",Application.unityVersion);
            Result("play_mode",Application.isPlaying); Result("project_assets",Application.dataPath);
            Result("device",SystemInfo.graphicsDeviceType); Result("gpu",SystemInfo.graphicsDeviceName);
            Result("driver",SystemInfo.graphicsDeviceVersion); Result("cpu",SystemInfo.processorType);
            Result("target_pixels",target.width+"x"+target.height);
            Result("frame_timing_api",FrameTimingManager.IsFeatureEnabled());
            Result("render_pipeline",GraphicsSettings.currentRenderPipeline.name);
            var preset=weather.preset;
            var profile=weather.Profile; profile.lightningInterval=0;
            yield return Seconds(1.7f);
            StateTest();
            var w=profile.windYaw;
            profile.windYaw=-80; yield return Seconds(.6f); Result("wind_yaw_minus80",weather.WindAt(view.transform.position));
            profile.windYaw=75; yield return Seconds(.6f); Result("wind_yaw_plus75",weather.WindAt(view.transform.position));
            profile.windYaw=w;
            var rain=weather.GetComponent<BlizzardAtmosphere>();
            foreach (var cloud in rain.GetComponentsInChildren<ParticleSystem>())
                Result("layer_"+cloud.name,cloud.particleCount);
            Result("emitted_ground_batches",rain.GroundEmissions); Result("storm_mean_free_path_m",rain.FogDistance);
            float oldSnow=profile.snowfall;
            profile.snowfall=.08f; yield return Seconds(.45f);
            Result("light_snow_mean_free_path_m",rain.FogDistance); profile.snowfall=oldSnow;
            Result("air_probe_rejected",!SnowContacts.Probe(new Vector3(2,1,-1),null,~0,.025f,out _));
            float oldThickness=profile.thickness; profile.thickness=0;
            Result("bare_probe_rejected",!SnowContacts.Probe(new Vector3(2,0,-1),null,~0,.025f,out _));
            profile.thickness=oldThickness;
            walker.Drive(new Vector2(0,1)); yield return Seconds(1.5f);
            walker.Drive(new Vector2(0,1),true); yield return Seconds(.68f);
            walker.Drive(Vector2.zero);
            foreach (var action in new[]{BlizzardAction.Brake,BlizzardAction.Slide,BlizzardAction.Jump,
                BlizzardAction.Kneel,BlizzardAction.Brace,BlizzardAction.Roll,BlizzardAction.Fall,BlizzardAction.Strike,BlizzardAction.Drop})
            {
                walker.Act(action);
                yield return Seconds(.56f);
                if (action==BlizzardAction.Brace)
                {
                    var actor=walker.transform.position;
                    Shot("05-hand-contact",actor+new Vector3(1.65f,.92f,-1.55f),actor+Vector3.up*.39f,48);
                }
                yield return Seconds(.99f);
            }
            Result("left_foot",walker.LeftCount); Result("right_foot",walker.RightCount);
            Result("landing",walker.LandingCount); Result("slide",walker.SlideCount);
            foreach(SnowStampShape shape in Enum.GetValues(typeof(SnowStampShape))) Result("contact_"+shape,walker.Count(shape));
            var drop=FindFirstObjectByType<SnowImpactBody>();
            if (drop) Result("drop_contacts",drop.Accepted);
            walker.Act(BlizzardAction.Pulse); walker.Act(BlizzardAction.Slash); walker.Act(BlizzardAction.Melt);
            Result("spell_heat",walker.Count(SnowStampShape.Heat));
            Result("spell_blade_total",walker.Count(SnowStampShape.Blade));
            Shot("01-mountain-pass",new Vector3(-3.6f,2.05f,-9.6f),new Vector3(1,2.7f,6),54);
            Shot("02-approach-tracks",new Vector3(-.50f,.86f,-4.65f),new Vector3(.01f,.04f,-3.56f),45);
            Shot("06-eaves",new Vector3(2.5f,1.3f,-.5f),new Vector3(6,.9f,4.2f),62);
            var widePosition=new Vector3(-3.6f,2.05f,-9.6f);
            var wideAim=new Vector3(1,2.7f,6);
            view.transform.position=widePosition; view.transform.LookAt(wideAim);
            int events=0;
            Vector3 strike=Vector3.zero;
            storm.Struck += (pos,distance) => { events++; strike=pos; };
            // Samples are spaced in simulation time so writing a PNG cannot skip the light pulse.
            float oldScale=Time.timeScale;
            Time.timeScale=.20f;
            storm.Trigger(StormKind.CloudToCloud);
            float maxFlash=0;
            float startTime=Time.time;
            while (Time.time-startTime < .85f)
            {
                if(storm.Flash01>maxFlash)
                {
                    maxFlash=storm.Flash01;
                    if(maxFlash>.18f)
                    {
                        var aim=storm.ChannelCenter;
                        Shot("03-lightning",widePosition,aim,63);
                        Shot("04-pass-flash",widePosition,wideAim,54);
                    }
                }
                yield return null;
            }
            Time.timeScale=oldScale;
            Result("lightning_peak",maxFlash); Result("strikes",events); Result("strike_position",strike);
            Result("lightning_range_m",storm.LastDistance);
            Result("first_lightning_branches",storm.BranchCount);
            var thunder=weather.GetComponent<ThunderAudioSystem>();
            Result("scheduled_thunder",thunder.ScheduledEvents); Result("thunder_delay_s",thunder.LastDelay);
            Result("max_environment_lux",maxFlash*storm.peakLux);
            var open=GameObject.Find("Open snowfield").GetComponent<SnowReceiver>();
            var boundary=new Vector3(0,0,-2);
            surface.ClearState();
            Result("boundary_stamp",surface.Stamp(open,boundary,Vector3.up,Vector3.forward,new Vector2(.48f,.65f),1,SnowStampShape.Foot));
            Result("seam_left",surface.SampleState(open,boundary-Vector3.right*.025f));
            Result("seam_right",surface.SampleState(open,boundary+Vector3.right*.025f));
            var originalFocus=weather.focus; var far=new GameObject("Range probe");
            far.transform.position=new Vector3(200,2,200); weather.focus=far.transform;
            yield return Seconds(.55f); weather.focus=originalFocus; Destroy(far);
            yield return Seconds(.6f); Result("state_on_return",surface.SampleState(open,boundary));
            profile.recoverySeconds=3; surface.pauseRecovery=true;
            Result("before_recovery",surface.SampleState(open,boundary)); yield return Seconds(1);
            Result("while_paused",surface.SampleState(open,boundary)); surface.pauseRecovery=false;
            yield return Seconds(.8f); Result("recover_08s",surface.SampleState(open,boundary));
            yield return Seconds(1.5f); Result("recover_23s",surface.SampleState(open,boundary));
            yield return Seconds(1.6f); storm.Trigger(StormKind.Mountain); yield return null;
            Result("second_lightning_branches",storm.BranchCount); Result("second_strike_position",strike);
            Result("total_manual_events",events);
            var thunderVoices=thunder.GetComponentsInChildren<AudioSource>();
            int audioFrames=0;
            float audioPeak=0;
            var buffer=new float[256];
            for(float until=Time.realtimeSinceStartup+2.6f;Time.realtimeSinceStartup<until;)
            {
                foreach(var voice in thunderVoices)
                {
                    if(!voice.clip || !voice.name.StartsWith("Thunder voice",StringComparison.Ordinal) || voice.timeSamples==0) continue;
                    audioFrames=Mathf.Max(audioFrames,voice.timeSamples); voice.GetOutputData(buffer,0);
                    foreach(var sample in buffer) audioPeak=Mathf.Max(audioPeak,Mathf.Abs(sample));
                }
                yield return null;
            }
            Result("thunder_source_sample_cursor",audioFrames); Result("thunder_source_peak",audioPeak);
            var model=GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.name="Runtime replacement receiver"; model.transform.position=new Vector3(3,.19f,-4);
            var added=model.AddComponent<SnowReceiver>(); Physics.SyncTransforms();
            yield return Seconds(.65f); var modelTop=model.transform.position+Vector3.up*.5f;
            Result("replacement_lookup",SnowReceiver.For(model.GetComponent<Collider>())==added);
            Result("replacement_stamp",surface.Stamp(added,modelTop,Vector3.up,Vector3.forward,new Vector2(.24f,.4f),1,SnowStampShape.Foot));
            Destroy(model); weather.ApplyPreset(preset);
            view.transform.position=new Vector3(-3.6f,2.05f,-9.6f); view.transform.LookAt(new Vector3(1,2.7f,6)); view.fieldOfView=54;
            cameraSampler=CustomSampler.Create("TianJian.BlizzardV02.1080p",true);
            cameraRecorder=cameraSampler.GetRecorder();
            Profiler.enabled=true;
#if UNITY_EDITOR
            UnityEditorInternal.ProfilerDriver.SetAreaEnabled(ProfilerArea.GPU,true);
#endif
            cameraRecorder.enabled=true;
            RenderPipelineManager.beginCameraRendering+=CameraBegin;
            RenderPipelineManager.endCameraRendering+=CameraEnd;
            for(int q=0;q<3;q++)
            {
                weather.quality=q; yield return Seconds(1.5f);
                yield return Measure(q);
                Result("overdraw_tier_"+q,BlizzardOverdraw.Estimate(view,rain));
            }
            var raw=Path.Combine(output,"high-profile.raw");
            Profiler.logFile=raw;
            Profiler.enableBinaryLog=true; Profiler.enabled=true;
            for(int i=0;i<8;i++) { view.Render(); yield return null; }
            Profiler.enabled=false; Profiler.enableBinaryLog=false; Profiler.logFile="";
            RenderPipelineManager.beginCameraRendering-=CameraBegin;
            RenderPipelineManager.endCameraRendering-=CameraEnd;
            cameraRecorder.enabled=false;
            view.targetTexture=null; target.Release(); Destroy(target);
            // A second pass uses the production scheduler with a shortened interval.
            profile=weather.Profile; profile.comfortMode=false; profile.lightningInterval=4.8f;
            var times=new List<float>(); float origin=Time.time;
            storm.Struck+=(pos,distance)=>times.Add(Time.time-origin);
            Time.timeScale=2f;
            while(times.Count<4 && Time.time-origin<45) yield return null;
            Time.timeScale=1f;
            Result("scheduled_strike_times_s",string.Join(", ",times.ConvertAll(t=>t.ToString("F2",Inv))));
            DontDestroyOnLoad(gameObject);
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("OutdoorsScene");
            for(int i=0;i<5;i++) yield return null;
            var baseline=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Result("baseline_scene_loaded",baseline.path);
            Result("baseline_root_objects",baseline.rootCount);
            Result("weather_released_on_scene_exit",WeatherManager.Active==null && SnowSurfaceSystem.Active==null);
            Result("observed_errors",errors.Count);
            File.WriteAllLines(Path.Combine(output,"playmode-errors.txt"),errors);
            Application.logMessageReceived-=OnLog;
            finish(errors.Count>0?2:0);
        }
        struct Frame
        {
            public float elapsed;
            public long main,draws,tris,memory,passes;
            public double gpu,activeCpu,cameraGpu;
            public ulong timingId;
        }
        IEnumerator Measure(int q)
        {
            const int count=150;
            var frames=new Frame[count];
            var gpuTimes=new FrameTiming[1];
            using var main=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
            using var draw=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var tris=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            using var sets=ProfilerRecorder.StartNew(ProfilerCategory.Render,"SetPass Calls Count");
            // Render exactly one 1080p game-camera view per measured update.
            bool wasEnabled=view.enabled;
            view.enabled=false;
            for(int warm=0;warm<20;warm++) { view.Render(); yield return null; }
            for(int i=0;i<count;i++)
            {
                view.Render();
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                bool timing=FrameTimingManager.GetLatestTimings(1,gpuTimes)>0;
                frames[i]=new Frame { elapsed=Time.unscaledDeltaTime*1000f,
                    main=main.Valid?main.LastValue:0, draws=draw.Valid?draw.LastValue:0, tris=tris.Valid?tris.LastValue:0,
                    passes=sets.Valid?sets.LastValue:0, memory=Profiler.GetTotalAllocatedMemoryLong(),
                    activeCpu=timing?gpuTimes[0].cpuMainThreadFrameTime:0,
                    gpu=timing ? gpuTimes[0].gpuFrameTime : 0, timingId=timing?gpuTimes[0].frameStartTimestamp:0,
                    cameraGpu=cameraRecorder.isValid ? cameraRecorder.gpuElapsedNanoseconds*1e-6 : 0 };
            }
            view.enabled=wasEnabled;
            var data=new StringBuilder("frame,elapsed_ms,main_ms,active_cpu_ms,gpu_ms,unity_allocated_bytes,draws,setpass,triangles,camera_gpu_ms,frame_start_ticks\n");
            for(int i=0;i<count;i++)
            {
                var f=frames[i]; data.AppendFormat(Inv,"{0},{1:F3},{2:F3},{3:F3},{4:F3},{5},{6},{7},{8},{9:F3},{10}\n",
                    i,f.elapsed,f.main*1e-6,f.activeCpu,f.gpu,f.memory,f.draws,f.passes,f.tris,f.cameraGpu,f.timingId);
            }
            File.WriteAllText(Path.Combine(output,"quality-"+q+".csv"),data.ToString());
        }
    }
}
#endif
