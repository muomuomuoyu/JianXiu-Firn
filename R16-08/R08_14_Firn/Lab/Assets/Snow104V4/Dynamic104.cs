using System;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using TianJian.Blizzard;
using UnityEngine.Rendering.HighDefinition;

namespace JianXiu.Snow104
{
    [RequireComponent(typeof(Inspection104)),DefaultExecutionOrder(100)]
    public sealed class Dynamic104 : MonoBehaviour
    {
        public ComputeShader displacement;
        public WeatherManager weather;
        public BlizzardAtmosphere atmosphere;
        public bool turnWind=true,stormLoad=true;
        [Range(0,16)] public float waterMmPerHour=8;
        [Range(0,12)] public float inletSpeed=5.4f;
        [Range(-180,180)] public float heading=78;
        public bool paused {get;private set;}
        public double[] data {get;}=new double[21];
        public int packet {get;private set;}
        public int particles {get;private set;}
        public string failure {get;private set;}
        public bool freeze;
        public bool calm {get;private set;}
        public void Weather(bool vertical){
            calm=vertical;turnWind=!calm;heading=calm?0:65;
            Restart();
        }
        Inspection104 v;
        V4Bridge104 worker;
        LiveSurface104 surface;
        ParticleSystem air;
        ParticleSystem[] weatherLayers;
        readonly ParticleSystem.Particle[] flakes=new ParticleSystem.Particle[16000];
        readonly float[] sources=new float[16000*7];
        readonly System.Random rng=new System.Random(104);
        int liveCount;
        float credit;
        Detail104 detail;
        int generation,priorRate,priorSync;
        Opaque104 opaque;
        Light key;
        HDAdditionalLightData sunlight;
        ShadowUpdateMode priorShadow;
        Matrix4x4 previousView,previousProjection;
        Quaternion sunRotation;
        bool lastHouse,wasMoving;
        Vector3 shadowPosition;Quaternion shadowRotation;
        float fpsAt,fps;int frames;
        float last,until,stamp,oldScale;
        bool needsInitial=true,dirtySlice,showHud=true,hadAir,stillAir;
        void Start(){
            v=GetComponent<Inspection104>();v.Load();
            priorRate=Application.targetFrameRate;priorSync=QualitySettings.vSyncCount;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            foreach(var light in FindObjectsByType<Light>(FindObjectsSortMode.None)){
                if(light.type!=LightType.Directional||light.shadows==LightShadows.None)continue;
                sunlight=light.GetComponent<HDAdditionalLightData>();if(!sunlight)continue;
                key=light;opaque=new Opaque104(v.eye);
                priorShadow=sunlight.shadowUpdateMode;sunlight.shadowUpdateMode=ShadowUpdateMode.OnDemand;
                Debug.Log("104 static caster cache "+light.name);break;
            }
            var hd=v.eye.GetComponent<HDAdditionalCameraData>();
            if(hd){
                hd.customRenderingSettings=true;
                hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.MotionBlur]=true;
                hd.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.MotionBlur,false);
                // No DBuffer decals are authored in this inspection scene. In deferred
                // mode writing the exact opaque depth in the G-buffer saves a second
                // complete transform of the ABB. HDRP keeps the alpha-test prepass.
                if(FindObjectsByType<DecalProjector>(FindObjectsSortMode.None).Length==0){
                    foreach(var field in new[]{FrameSettingsField.Decals,FrameSettingsField.DecalLayers,FrameSettingsField.DepthPrepassWithDeferredRendering}){
                        hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field]=true;
                        hd.renderingPathCustomFrameSettings.SetEnabled(field,false);
                    }
                }
            }
            oldScale=Time.timeScale;
            if(!v.eye.GetComponent<AudioListener>())v.eye.gameObject.AddComponent<AudioListener>();
            var p=weather.Profile;p.visibility=215;p.intensity=.98f;p.snowfall=1;
            p.windSpeed=inletSpeed;p.windYaw=heading;
            weatherLayers=atmosphere.GetComponentsInChildren<ParticleSystem>();
            foreach(var layer in weatherLayers){
                var r=layer.GetComponent<ParticleSystemRenderer>();
                if(!r||r.renderMode!=ParticleSystemRenderMode.Stretch)continue;
                r.renderMode=ParticleSystemRenderMode.Billboard;r.maxParticleSize=.009f;
                var sys=layer.main;sys.startSizeMultiplier*=.68f;
            }
            air=v.air.gameObject.AddComponent<ParticleSystem>();
            air.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=air.main;main.playOnAwake=false;main.maxParticles=flakes.Length;
            main.simulationSpace=ParticleSystemSimulationSpace.World;main.startSpeed=0;main.simulationSpeed=0;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
            var emission=air.emission;emission.enabled=false;
            var render=air.GetComponent<ParticleSystemRenderer>();render.sharedMaterial=atmosphere.flakeMaterial;
            render.renderMode=ParticleSystemRenderMode.Billboard;render.maxParticleSize=.006f;
            air.Play();
            string path=Path.GetFullPath(Path.Combine(Application.dataPath,"../Tools/Snow104Unity"));
            try{
                string topology=path;
                #if UNITY_EDITOR
                var args=Environment.GetCommandLineArgs();
                int arg=Array.IndexOf(args,"-snowOutput");
                if(arg>=0&&arg+1<args.Length&&File.Exists(Path.Combine(args[arg+1],"reference-geometry")))
                    topology=Path.Combine(args[arg+1],"before","tools");
                #endif
                surface=new LiveSurface104(v,displacement,Path.Combine(topology,"canopy104.bin"));
                if(surface.donors*12!=v.frame.live.Length)throw new IOException("Support/stock mismatch");
                detail=new Detail104(v,this,surface);GC.Collect();worker=new V4Bridge104(path,surface.donors);
                Restart();
            }catch(Exception ex){failure=ex.ToString();Debug.LogException(ex);}
        }
        public void Restart(){
            detail.ClearReading();liveCount=0;credit=0;generation++;needsInitial=true;dirtySlice=true;packet=0;particles=0;until=0;
            Array.Clear(data,0,data.Length);Array.Clear(v.frame.live,0,v.frame.live.Length);v.frame.time=0;
            surface.Receive(v.frame.live);surface.Draw(1,false);air.Clear();weather.SetAccumulation(0);
            if(turnWind)heading=65;
            weather.Profile.windSpeed=calm?0:inletSpeed;
            weather.Profile.windYaw=heading;
            foreach(var layer in weatherLayers)if(layer)layer.Clear(false);
            SettleAir();
            Pause(false);
        }
        void SettleAir(){
            stillAir=calm;
            foreach(var layer in weatherLayers){
                if(!layer)continue;
                var noise=layer.noise;noise.enabled=!calm;
                if(!calm)continue;
                var velocity=layer.velocityOverLifetime;
                if(!velocity.enabled)continue;
                velocity.x=new ParticleSystem.MinMaxCurve(0,0);velocity.z=new ParticleSystem.MinMaxCurve(0,0);
            }
        }
        public void Pause(bool value){
            paused=value;Time.timeScale=value?0:oldScale;
            if(value&&data[3]>0){surface.Draw(1,true);until=0;}
        }
        #if UNITY_EDITOR
        bool inspecting;
        void InspectReplay(string seconds,int view){
            var dir=Path.GetFullPath(Path.Combine(Application.dataPath,"../Tools/Snow104Unity/Replay104"));
            var file=Path.Combine(dir,"live-"+seconds+".bin");
            if(!File.Exists(file)){Debug.LogWarning("Missing 104 replay: "+file);return;}
            detail.ClearReading();inspecting=true;v.Select(view);v.Visibility(true,false);
            Replay(file);dirtySlice=true;
        }
        #endif
        void Keys(){
            var k=Keyboard.current;if(k==null)return;
            #if UNITY_EDITOR
            if(k.f7Key.wasPressedThisFrame){InspectReplay("75.4",12);return;}
            if(k.f8Key.wasPressedThisFrame){InspectReplay("387.4",17);return;}
            if(k.f9Key.wasPressedThisFrame){InspectReplay("435.6",15);return;}
            if(inspecting){
                if(k.hKey.wasPressedThisFrame)showHud=!showHud;
                if(k.rKey.wasPressedThisFrame||k.spaceKey.wasPressedThisFrame||k.cKey.wasPressedThisFrame){
                    inspecting=false;freeze=false;v.Visibility(true,true);Weather(k.cKey.wasPressedThisFrame);
                }
                return;
            }
            #endif
            if(k.spaceKey.wasPressedThisFrame)Pause(!paused);
            if(k.rKey.wasPressedThisFrame)Restart();
            if(k.cKey.wasPressedThisFrame)Weather(!calm);
            if(k.aKey.wasPressedThisFrame){calm=false;turnWind=!turnWind;}
            if(k.hKey.wasPressedThisFrame)showHud=!showHud;
            if(k.vKey.wasPressedThisFrame){
                surface.exact=!surface.exact;surface.Draw(1,data[3]>0);
            }
            if(k.fKey.wasPressedThisFrame)stormLoad=!stormLoad;
            if(k.leftArrowKey.wasPressedThisFrame||k.rightArrowKey.wasPressedThisFrame){
                calm=false;turnWind=false;heading=Mathf.DeltaAngle(0,heading+(k.leftArrowKey.wasPressedThisFrame?-30:30));
            }
        }
        void Present(){
            Array.Copy(worker.stats,data,data.Length);particles=worker.count;packet++;
            var buf=worker.values;var stock=v.frame.live;
            Array.Copy(buf,stock,stock.Length);v.frame.time=data[0];
            surface.Receive(buf);dirtySlice=true;
            float now=Time.unscaledTime;
            until=Mathf.Clamp(now-last,.085f,.32f);last=now;
            int p=2*stock.Length+V4Bridge104.Extra;
            Array.Copy(buf,p,sources,0,particles*7);
            if(packet%40==1)Debug.Log($"104 live {data[0]:F1}s wind {data[7]:F1}° settled {data[3]:F2} kg Δ {data[5]:G3} kg air {particles}");
        }
        // v4 compacts and merges parcels between packets. Never interpret their
        // array indices as stable particle IDs. Resample continuously at birth,
        // then integrate short independent trajectories at render frequency.
        void Drift(){
            float dt=Mathf.Min(.075f,Time.deltaTime);
            if(dt<=0)return;
            for(int i=liveCount-1;i>=0;i--){
                ref var f=ref flakes[i];
                float life=f.remainingLifetime-dt;
                if(life<=0||f.position.y<0){flakes[i]=flakes[--liveCount];continue;}
                f.remainingLifetime=life;
                f.position+=f.velocity*dt;
                float fade=Mathf.Clamp01(Mathf.Min(life,f.startLifetime-life)*5);
                f.startColor=new Color32(226,237,252,(byte)(202*fade));
            }
            credit+=particles*dt*1.32f;
            int births=Mathf.Min((int)credit,flakes.Length-liveCount);
            credit-=Mathf.Floor(credit);
            for(int i=0;i<births&&particles>0;i++){
                int p=7*rng.Next(particles);
                ref var f=ref flakes[liveCount++];
                f.velocity=new Vector3(sources[p+3],sources[p+4],sources[p+5]);
                f.position=new Vector3(sources[p],sources[p+1],sources[p+2])+f.velocity*((float)rng.NextDouble()*dt);
                f.startLifetime=f.remainingLifetime=.52f+.48f*(float)rng.NextDouble();
                f.startSize=Mathf.Clamp(.077f*Mathf.Pow(sources[p+6],.3333f),.014f,.054f);
                f.startColor=new Color32(226,237,252,0);f.randomSeed=(uint)rng.Next(1,int.MaxValue);
            }
            air.SetParticles(flakes,liveCount);
        }
        void Update(){
            if(failure!=null||worker==null)return;
            if(worker.error!=null){failure=worker.error;Debug.LogError("104 v4: "+failure);return;}
            Keys();detail.Input(showHud);
            bool drawing=v.air.gameObject.activeInHierarchy;
            if(atmosphere.enabled!=drawing)atmosphere.enabled=drawing;
            if(drawing&&!hadAir){air.Play();air.SetParticles(flakes,liveCount);}hadAir=drawing;
            if(!paused&&!freeze){
                if(worker.ready&&!surface.busy){
                    if(worker.generation==generation)Present();
                    worker.ready=false;worker.pending=false;
                }
                var profile=weather.Profile;
                if(turnWind){
                    float t=Mathf.Repeat((float)data[0],56);
                    heading=65-130*Mathf.SmoothStep(0,1,(t-15)/9)+130*Mathf.SmoothStep(0,1,(t-44)/9);
                }
                profile.windYaw=heading;profile.windSpeed=calm?0:inletSpeed;
                if(calm||stillAir!=calm)SettleAir();
                if(!worker.pending&&(needsInitial||Time.unscaledTime>=stamp)){
                    Vector3 flow=calm?Vector3.zero:weather.WindAt(new Vector3(0,14,0));
                    worker.Send(generation,needsInitial?0:2,flow.x,flow.z,waterMmPerHour*profile.snowfall*profile.intensity,stormLoad);
                    needsInitial=false;stamp=Time.unscaledTime+.095f;
                }
            }
            if(drawing&&!paused&&!freeze)Drift();
            if((until>0||surface.busy)&&!paused){
                float w=Mathf.Min(1,Time.unscaledDeltaTime/until);
                surface.Draw(w,data[3]>0,false);if(!surface.busy)until=Mathf.Max(0,until-Time.unscaledDeltaTime);
            }
            if(dirtySlice&&v.mode>=1&&v.mode<=3){v.geometry.RefreshSlice();dirtySlice=false;}
        }
        void LateUpdate(){
            if(!v||v.geometry==null)return;
            var eye=v.eye;
            bool house=v.house.gameObject.activeInHierarchy;
            // HDRP retains each cascade's original world-space projection and
            // compensates for camera-relative translation. Rebuild after a short
            // displacement, a lens change, or immediately when the camera rests.
            bool moved=previousView!=eye.worldToCameraMatrix;
            // With the entire building far inside the same ortho shadow atlas the
            // shadow texels stay world-locked. Use the smaller guard on close-ups.
            float distance=Mathf.Max(0,Vector3.Distance(eye.transform.position,new Vector3(0,9,0))-17);
            float guard=Mathf.Clamp(distance*.17f,.4f,4f);
            float angleGuard=Mathf.Clamp(distance*.2f,1.2f,5f);
            previousView=eye.worldToCameraMatrix;
            if(sunlight && (house!=lastHouse || wasMoving&&!moved ||
                (eye.transform.position-shadowPosition).sqrMagnitude>guard*guard ||
                Quaternion.Angle(eye.transform.rotation,shadowRotation)>angleGuard ||
                previousProjection!=eye.projectionMatrix || sunRotation!=sunlight.transform.rotation)){
                shadowPosition=eye.transform.position;shadowRotation=eye.transform.rotation;previousProjection=eye.projectionMatrix;
                sunRotation=sunlight.transform.rotation;lastHouse=house;
                sunlight.RequestShadowMapRendering();
            }
            wasMoving=moved;
            frames++;float now=Time.realtimeSinceStartup;
            if(now-fpsAt>=1){fps=frames/(now-fpsAt);fpsAt=now;frames=0;}
            opaque?.Update(house,key);
            if(opaque==null||!opaque.reuse)v.geometry.abb?.Submit();
        }
        GUIStyle label;
        void OnGUI(){
            if(!showHud)return;
            detail?.Gui();
            if(Event.current.type!=EventType.Repaint)return;
            if(label==null)label=new GUIStyle(GUI.skin.label){fontSize=15,normal={textColor=Color.white}};
            GUI.Box(new Rect(14,14,Mathf.Min(Screen.width-28,875),104),GUIContent.none);
            GUI.Label(new Rect(27,21,850,24),failure??$"104   /   {(surface!=null&&surface.exact?"NODES":"v4")}   {data[0]:F1} s   |   {(paused?"PAUSED":calm?"CALM":turnWind?"AUTO":"MANUAL")}   {data[6]:F1} m/s    {data[7]:F0}° (+X)   |   {data[3]:F0} kg   |   L {data[9]*1000:F1}    R {data[10]*1000:F1} mm   |   input x{(stormLoad?120:1)}   |   {fps:F1} FPS",label);
            GUI.Label(new Rect(27,44,850,24),"C  calm/storm   R  reset   Space  pause   < >  wind   A  auto   F  flux   B  snow   P  flakes   1-9  view   V  raw   H  HUD",label);
            #if UNITY_EDITOR
            GUI.Label(new Rect(27,89,850,23),inspecting?"REPLAY    recorded v4 stock     R / Space  restart live snowfall":"F7  75.4 s tiles      F8  387.4 s landing      F9  435.6 s side    (v4 replay)",label);
            #endif
            GUI.Label(new Rect(27,67,850,24),"Edges     Z  landing     X  steps     N  column base     L  threshold     J  finial     K  tile ends    U I O  side / post / landing",label);
        }
        #if UNITY_EDITOR
        public bool Reusing=>opaque!=null&&opaque.reuse;
        public void AllowReuse(bool value){if(opaque!=null)opaque.enabled=value;}
        public void Replay(string path){
            freeze=true;Pause(true);
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.ReadUInt32()!=0x41343130)throw new InvalidDataException(path);
            r.ReadInt32();if(r.ReadInt32()!=surface.donors)throw new InvalidDataException("stock");
            particles=r.ReadInt32();
            for(int i=0;i<data.Length;i++)data[i]=r.ReadDouble();
            var buf=new float[surface.donors*24+V4Bridge104.Extra];
            Buffer.BlockCopy(r.ReadBytes(buf.Length*4),0,buf,0,buf.Length*4);
            Array.Copy(buf,v.frame.live,v.frame.live.Length);v.frame.time=data[0];
            surface.Receive(buf);surface.Draw(1,true);until=0;
        }
        public int DisplayCount=>liveCount;
        public bool TestPick(Vector2 pixel)=>detail.Measure(pixel,true);
        public void Dump(string file)=>surface.Dump(file);
#endif
        void OnDisable(){
            opaque?.Dispose();opaque=null;
            if(sunlight)sunlight.shadowUpdateMode=priorShadow;QualitySettings.vSyncCount=priorSync;
            detail?.Dispose();detail=null;Application.targetFrameRate=priorRate;
            if(paused)Time.timeScale=oldScale;
            worker?.Dispose();worker=null;surface?.Dispose();surface=null;
        }
    }
}