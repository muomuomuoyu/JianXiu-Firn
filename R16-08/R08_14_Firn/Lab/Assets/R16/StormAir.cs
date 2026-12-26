using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.InputSystem;
using JianXiu.Snow;

namespace JianXiu.R16 {
    // The full gallery retains one physical precipitation source. Only unresolved
    // airborne extinction and tracer appearance are added by this adapter.
    [DefaultExecutionOrder(100)]
    public sealed class StormAir : MonoBehaviour {
        public GalleryWeather gallery;
        [Min(1)] public float stormFreePath=42f;
        [Range(0,.01f)] public float shutter=.0035f;
        public bool enhanced=true;
        Volume volume;
        VolumeProfile profile;
        Fog fog;
        Exposure exposure;
        ColorAdjustments grade;
        SnowTracers snow;
        ParticleSystemRenderer flakes;
        Material old,air;
        float density;
        bool configured;
        ValleySetting valley;
        SnowRegion weather;
#if UNITY_EDITOR
        public bool inspectForest;
        public void TwigCheck(bool hide){if(hide)valley.Canopy.CheckShoots();CanopySnow.HideShoots=hide;}
        public void FlightCheck(bool hide){ForestFall.SuppressFlight=hide;}
        public Vector3 Landing=>ForestFall.Landing;
        public void GroundCheck(bool hide){ForestFall.SuppressBed=hide;}
        public Vector3 TreeTarget=>valley.Canopy.Target;
        public void AuditForest(string path,string label)=>valley.Canopy.Audit(path,label,weather.Domain.IncidentDepth);
#endif
        Light sun;
        float clearLux;
        int previousQueue;
        bool pacing;
        public AudioSource WindSound {get;private set;}
        public bool fastPreview=true;
#if UNITY_EDITOR_WIN
        // Editor updates are blocked during synchronous gallery creation.
        // Let the batch runner check commit before the next large allocations.
        public static System.Action<ulong> BeforeStormAllocation;
#endif
        internal static void ResolveEdges(Camera cam,bool needles=false){
        var hd=cam.GetComponent<HDAdditionalCameraData>();
        if(hd==null)return;
        // Thin needles commonly project to a fraction of a pixel. Accumulate
        // coverage at native resolution while geometric shoots are in view.
        if(needles){
            hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;
            hd.TAAQuality=HDAdditionalCameraData.TAAQualityLevel.High;
            // Validated against a complete forward and reverse pan at 0.71 px per frame.
            hd.taaBaseBlendFactor=.866f;hd.taaSharpenStrength=.443f;
            hd.taaSharpenMode=HDAdditionalCameraData.TAASharpenMode.PostSharpen;
            hd.taaJitterScale=1f;hd.taaAntiHistoryRinging=false;
            hd.taaRingingReduction=.85f;
            // Sharpen the resolved image once. Feedback sharpening
            // amplifies alternate sub-pixel coverage on the next pan.
            hd.taaHistorySharpening=0f;hd.taaAntiFlicker=.10f;
            hd.taaMotionVectorRejection=0.55f;
            return;
        }
        hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        hd.SMAAQuality=HDAdditionalCameraData.SMAAQualityLevel.High;
        }
        void Start(){
            if(!gallery||!gallery.Ready){enabled=false;return;}
            previousQueue=QualitySettings.maxQueuedFrames;
            QualitySettings.maxQueuedFrames=1;pacing=true;
            snow=gallery.GetComponentInChildren<SnowTracers>();
            weather=gallery.region;
#if UNITY_EDITOR_WIN
            if(Application.isBatchMode && System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-buildingOnly14")>=0){
                System.GC.Collect();System.GC.WaitForPendingFinalizers();System.GC.Collect();
                Debug.Log("SNOW_BUILDING_ONLY 14");
            }else
#endif
            {
#if UNITY_EDITOR_WIN
                BeforeStormAllocation?.Invoke(4096);
#endif
                valley=new ValleySetting(transform,gallery.source.lit,weather);
                weather.WeatherPublished+=valley.Canopy.Advance;
                weather.SnowCleared+=valley.Canopy.Clear;
            }
            foreach(var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if(l.type==LightType.Directional&&l.enabled){sun=l;clearLux=l.intensity;break;}
            ResolveEdges(gallery.source.eye);
            if(!FindFirstObjectByType<AudioListener>())gallery.source.eye.gameObject.AddComponent<AudioListener>();
            WindSound=gameObject.AddComponent<AudioSource>();
            WindSound.volume=0;
            WindSound.loop=true;
            WindSound.clip=TianJian.SnowLabV3.ValleyLightning.MakeWeatherAudio(false);
            WindSound.Play();
            var go=new GameObject("悬浮冰晶 · 消光");
            go.transform.SetParent(transform,false);
            volume=go.AddComponent<Volume>();
            volume.isGlobal=true;volume.priority=90;
            profile=ScriptableObject.CreateInstance<VolumeProfile>();
            volume.sharedProfile=profile;
            fog=profile.Add<Fog>(false);
            exposure=profile.Add<Exposure>(false);
            grade=profile.Add<ColorAdjustments>(false);
            grade.colorFilter.Override(new Color(.966f,.985f,1f));
            grade.contrast.Override(7f);
            grade.saturation.Override(-1f);
            exposure.fixedExposure.Override(11);
            fog.enabled.Override(true);
            // The broad suspended veil has no local fog volumes. Keep full
            // output and high-frequency blowing crystals, sample the veil
            // on the coarser of the HDRP volumetric grids.
            fog.quality.Override(0);
            fog.enableVolumetricFog.Override(true);
            fog.colorMode.Override(FogColorMode.SkyColor);
            fog.tint.Override(new Color(.78f,.87f,.98f));
            fog.albedo.Override(new Color(.89f,.93f,.96f));
            fog.baseHeight.Override(16f);
            fog.maximumHeight.Override(90);
            fog.depthExtent.Override(72);
            fog.anisotropy.Override(.24f);
            fog.meanFreePath.Override(1000);
            volume.weight=0;
            gallery.ShowStormDetail();
            gallery.StormInput(0,fastPreview);
            gallery.StormBookmark(1);
        }
        // With a DX11 offscreen target the driver can queue entire views
        // without ever reaching a Present. Retire a 4-byte marker before
        // starting a third submission. Never pull the weather buffers back.
        // Completion outlives Unity's one-frame readback payload. Never
        // poll a retired request on the second turn of the ring.
        sealed class Marker {
            readonly System.Action<AsyncGPUReadbackRequest> complete;
            AsyncGPUReadbackRequest request;
            bool pending,failed;
            public Marker(){complete=Retire;}
            void Retire(AsyncGPUReadbackRequest r){failed=r.hasError;pending=false;}
            public Marker Issue(ComputeBuffer buffer){
                // If a driver completed before delivering its callback,
                // leave that callback attached to its own retired slot.
                if(pending)return new Marker().Issue(buffer);
                pending=true;
                request=AsyncGPUReadback.Request(buffer,complete);
                return this;
            }
            public bool Drain(ref int waits){
                if(pending){
                    if(!request.done){request.WaitForCompletion();waits++;}
                    if(pending)return request.done && !request.hasError;
                }
                return !failed;
            }
        }
        readonly Marker[] markers={new Marker(),new Marker()};
        ComputeBuffer stamp;
        int filled,head,waits;
        bool skip;
        readonly bool synchronous=System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-syncHall14")>=0;
        void Update(){
            if(skip || !weather || (Time.captureDeltaTime!=0 && !synchronous) || !SystemInfo.supportsAsyncGPUReadback ||
                SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)return;
            if(stamp==null){
                stamp=new ComputeBuffer(1,4);
                stamp.SetData(new uint[1]);
            }
            int depth=synchronous?1:markers.Length;
            if(filled==depth){
                if(!markers[head].Drain(ref waits)){
                    Debug.LogWarning("SNOW_MARKER_INVALID");
                    skip=true;return;
                }
            }else filled++;
            markers[head]=markers[head].Issue(stamp);
            head=(head+1)%depth;
        }
        void ReleaseMarkers(){
            if(stamp==null)return;
            for(int i=0;i<filled;i++)markers[i].Drain(ref waits);
            stamp.Release();stamp=null;
            head=filled=0;skip=false;
            Debug.Log($"SNOW_MARKERS waited {waits}");
        }
        bool temporalNeedles;
        int holdFrames;
        Vector3 lastEye;
        Quaternion lastAim;
        float lastLens;
        bool hadView;
        void LateUpdate(){
            if(!snow||!volume)return;
            if(Keyboard.current!=null&&Keyboard.current.vKey.wasPressedThisFrame)enhanced=!enhanced;
            if(!flakes){
                flakes=snow.GetComponent<ParticleSystemRenderer>();
                if(!flakes)return;
                old=flakes.sharedMaterial;
                var shader=Resources.Load<Shader>("Surface08/BlowingSnow");
                if(!shader||!shader.isSupported){enabled=false;return;}
                air=new Material(shader);
            }
            if(configured!=enhanced){
                configured=enhanced;
                flakes.sharedMaterial=enhanced?air:old;
                flakes.renderMode=enhanced?ParticleSystemRenderMode.Stretch:ParticleSystemRenderMode.Billboard;
                flakes.freeformStretching=enhanced;
                flakes.rotateWithStretchDirection=enhanced;
                flakes.velocityScale=enhanced?shutter*.64f:0;
                flakes.lengthScale=1;
                flakes.cameraVelocityScale=0;
                flakes.minParticleSize=enhanced?.00066f:snow.minScreenSize;
                flakes.maxParticleSize=enhanced?.0082f:.013f;
            }
            var r=gallery.region;
            snow.turbulentDisplay=enhanced;
#if UNITY_EDITOR
            valley?.Show(enhanced||inspectForest);
#else
            valley?.Show(enhanced);
#endif
            valley?.Present(gallery.source.eye,r.Visible,r.PublishedBlend);
            if(valley!=null){
                if(valley.Canopy.HasNeedles)holdFrames=12;
                else if(holdFrames>0)holdFrames--;
                var camera=gallery.source.eye;
                var pose=camera.transform;
                bool changed=temporalNeedles!=(holdFrames>0);
                bool cut=hadView && temporalNeedles && (
                    (pose.position-lastEye).sqrMagnitude>1.44f ||
                    Quaternion.Angle(lastAim,pose.rotation)>Mathf.Max(12f,.55f*lastLens) ||
                    Mathf.Abs(camera.fieldOfView-lastLens)>8f);
                if(changed){
                    temporalNeedles=holdFrames>0;
                    ResolveEdges(camera,temporalNeedles);
                }
                if(changed || cut)HDCamera.GetOrCreate(camera).Reset();
                lastEye=pose.position;lastAim=pose.rotation;
                lastLens=camera.fieldOfView;hadView=true;
            }
            // Faster preview clocks speed up deposition, not the optical density of air.
            float wind=r.drift.magnitude*r.ReferenceSettlingSpeed;
            float input=Mathf.Clamp01(r.metresPerSecond/(.03f/3600));
            float target=input*Mathf.Lerp(.30f,1.35f,Mathf.SmoothStep(0,1,wind/16));
            if(!r.paused)density=Mathf.Lerp(density,target,1-Mathf.Exp(-Time.deltaTime/(target>density?1.7f:3.3f)));
            // Residual aerial perspective remains in the valley when the last
            // flakes settle. The close foreground responds to current blowing snow.
            fog.meanFreePath.value=stormFreePath/Mathf.Max(.22f,density*.82f);
            volume.weight=enhanced&&r.Visible?1f:0;
            if(sun)sun.intensity=clearLux*(1-.51f*Mathf.Min(1,density)*volume.weight);
            exposure.fixedExposure.value=10.96f-.79f*Mathf.SmoothStep(0,1,density);
            var gain=enhanced&&r.Visible&&!r.paused?.17f+.21f*Mathf.Clamp01(wind/16f)+.12f*density:0;
            WindSound.volume=Mathf.MoveTowards(WindSound.volume,gain,Time.unscaledDeltaTime*.72f);
        }
        void OnDisable(){
            ReleaseMarkers();
            if(volume)volume.weight=0;
            if(sun)sun.intensity=clearLux;
            if(WindSound)WindSound.volume=0;
            if(snow)snow.turbulentDisplay=false;
            valley?.Show(false);
            if(flakes&&configured){
                flakes.sharedMaterial=old;flakes.renderMode=ParticleSystemRenderMode.Billboard;
                flakes.minParticleSize=snow.minScreenSize;flakes.maxParticleSize=.013f;
                configured=false;
            }
        }
        void OnDestroy(){
            if(weather&&valley!=null){
                weather.WeatherPublished-=valley.Canopy.Advance;
                weather.SnowCleared-=valley.Canopy.Clear;
            }
            if(pacing)QualitySettings.maxQueuedFrames=previousQueue;
            valley?.Dispose();
            if(WindSound&&WindSound.clip)Destroy(WindSound.clip);
            if(air)Destroy(air);
            if(fog)Destroy(fog);
            if(exposure)Destroy(exposure);
            if(grade)Destroy(grade);
            if(profile)Destroy(profile);
        }
    }
}