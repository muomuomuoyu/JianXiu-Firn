using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using JianXiu.Snow104;

namespace JianXiu.Snow
{
    // Scene adapter only. The source supplies geometry, finishes and camera, no snow state.
    [DefaultExecutionOrder(-100)]
    public sealed class GalleryWeather : MonoBehaviour
    {
        public Inspection104 source;
        public SnowRegion region;
        readonly List<Object> assets=new List<Object>();
        Abb104 architecture;
        StaticSunCache shadows;
        OpaqueMaterialCache materialCache;
        Camera eye;
        SnowTracers snowfall;
        OpaqueDepthPolicy depthPolicy;
        Vector3 target;
        float distance,yaw,pitch;
        int direction,view,frames;
        double checkpoint,fps;
        bool cycle=true,hud=true,recording,extended;
        static readonly string[] volumeNames={"SettledSculpture","SettledEave","SettledBeast"};
        readonly TextAsset[] volumeAssets=new TextAsset[volumeNames.Length];
        readonly MeshRenderer[] volumeRenderers=new MeshRenderer[volumeNames.Length];
        MeshRenderer volumeReview;
        bool reviewingVolume;
        bool photoWeather,photoGust,palaceWeather,draggingWeatherControls;
        static readonly string[] photoLabels={"石狮全身","头顶鬃毛","眉眼口鼻","石狮台座","首檐遮挡","露天屋瓦","正吻","檐下斗栱"};
        // Camera bookmarks use the same subjects, bearings and horizontal spans as the offline review.
        static readonly Vector3[] photoTargets={
            new Vector3(-8.20f,1.60f,-7.44f),new Vector3(-8.19f,2.113f,-7.54f),
            new Vector3(-8.19f,2.10f,-7.61f),new Vector3(-8.52f,.841f,-7.76f),
            new Vector3(-6.46f,6.24f,-5.62f),new Vector3(-4.85f,14.83f,-3.62f),
            new Vector3(-5.895f,17.526f,1.286f),new Vector3(-8.605f,5.22f,-4.42f)};
        static readonly Vector3[] photoEyes={
            new Vector3(.73f,.26f,-1),new Vector3(-.92f,.22f,.66f),new Vector3(.72f,.29f,-1),
            new Vector3(-.75f,.36f,-1),new Vector3(.33f,.31f,-1),new Vector3(.34f,.49f,-1),
            new Vector3(.37f,.22f,-1),new Vector3(-.72f,.43f,-1)};
        static readonly float[] photoSpans={2.18f,.83f,.87f,.72f,1.58f,1.72f,1.48f,2.68f};
        // Meter-scale gallery bookmarks. The separate plaster specimen is only visible in this review.
        static readonly string[] palaceLabels={"样墙东面","样墙西面","压顶近景","藏经阁壁板","露天大屋面","下檐遮挡","瓦当与滴水","瓦口近摄"};
        static readonly Vector3[] palaceTargets={
            new Vector3(24,1.76f,0),new Vector3(24,1.76f,0),new Vector3(24.26f,2.96f,0),
            new Vector3(7.28f,2.02f,-1.91f),new Vector3(0,15.55f,-1.8f),
            new Vector3(-6.1f,6.38f,-4.96f),new Vector3(-4.85f,14.83f,-3.62f),new Vector3(-4.80f,14.75f,-3.81f)};
        static readonly Vector3[] palaceEyes={
            new Vector3(1,.155f,-.12f),new Vector3(-1,.155f,.12f),new Vector3(1,.12f,.25f),
            new Vector3(1,.04f,-.05f),new Vector3(.05f,.45f,-1),new Vector3(.13f,.55f,-1),new Vector3(.34f,.49f,-1),new Vector3(.27f,.49f,-1)};
        static readonly float[] palaceSpans={9f,9f,4.8f,3.25f,10.65f,3.05f,1.72f,.64f};
        float photoSpeed=.9f,photoFrom=85f,previousRate;
        bool stormWeather, acceleratedStorm;
        const float StormSnowfall=.030f/3600f;
        void ApplyStormInput(){
            region.metresPerSecond=stormStage==3?0f:acceleratedStorm?PhotoRate:StormSnowfall;
        }
        int stormStage;
        static readonly string[] stormLabels={"持续风 10","阵风 16","反向风 10","停雪保风"};
        float gustStartInput;
        const float PhotoRate=.0075f;
        public bool Ready{get;private set;}
        public void StormBookmark(int number){
            if(!Ready||!stormWeather)return;
            if(number>=20&&number<=27)SelectPhotoCamera(number-20);
            else Select(number);
        }
        public void StormOrbit(float degrees){yaw+=degrees;Place();}
        public string SnowDetail=>region.PhotoStatus;
        public void ToggleSnowDetail()=>region.ToggleCloseup();
        int inspection;
        public void StormCamera(Vector3 centre,float heading,float elevation,float range){
            target=centre;yaw=heading;pitch=elevation;distance=range;Place();
        }
        public void StormInput(int stage,bool accelerated){
            if(!stormWeather||stage<0||stage>3)throw new System.InvalidOperationException("Select storm mode first");
            acceleratedStorm=accelerated;SetStormStage(stage);
        }
        static readonly string[] names={"+X +Z","−X −Z","−X +Z","+X −Z","无风"};
        void Start(){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            eye=source.eye;
            depthPolicy=new OpaqueDepthPolicy(eye,exclusiveDecalFreeView:true);
            eye.cullingMask|=1<<Opaque104.Layer;
            eye.nearClipPlane=.07f;eye.farClipPlane=150;eye.fieldOfView=34;eye.orthographic=false;
            source.house=new GameObject("Original architecture").transform;
            source.house.SetParent(source.transform,false);
            if(MeshCatchment.ClimateOnly)eye.enabled=false;
            else{
            source.frame=Snapshot104.LivePalette(source.snapshot);
            architecture=new Abb104(source,assets,source.house,null,true);
            source.frame=null;
#if UNITY_EDITOR_WIN
            // The one-shot synchronous recorder has finished its source hash
            // and its last decompression. No interactive viewer owns the inputs.
            if(MeshCatchment.LiveHall && !source.isActiveAndEnabled &&
               System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-full104")>=0){
                long freed=0;
                foreach(TextAsset input in new[]{source.snapshot,source.abbGeometry}){
                    if(!input)continue;
                    freed+=UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(input);
                    Resources.UnloadAsset(input);
                }
                Debug.Log($"RELAY_INPUTS finishedBytes={freed}");
            }
#endif
            StaticSunCache.Register(source.house,architecture.Instances);
            architecture.Distance.Register(source.house);
            shadows=new StaticSunCache(eye,source.house,GetComponent<JianXiu.R16.StormAir>()!=null);
            region.SetInspectionView(eye,shadows.Sun);
            materialCache=new OpaqueMaterialCache(eye,source.house,Opaque104.Layer);
            var ground=GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.transform.SetParent(transform,false);
            ground.transform.position=Vector3.down*.06f;
            ground.transform.localScale=new Vector3(30.3f,.12f,27.3f);
            var rock=new Material(source.lit);rock.SetColor("_BaseColor",new Color(.28f,.29f,.28f));
            architecture.Finish.Apply(rock,true);
            rock.SetTextureScale("_BaseColorMap",new Vector2(18,16));
            assets.Add(rock);ground.GetComponent<MeshRenderer>().sharedMaterial=rock;
            }
            var fx=new GameObject("Snowfall").AddComponent<SnowTracers>();
            snowfall=fx;
            fx.transform.SetParent(transform,false);fx.transform.position=Vector3.up*12;
            fx.region=region;fx.volume=new Vector3(39,22,36);fx.maximum=22500;fx.rate=2700;fx.lifetime=26;fx.minScreenSize=.0016f;
            Select(1);Restart(0);Ready=true;
            Debug.Log($"Gallery ready {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} {source.productionObjects} parts, {region.Triangles} snow tris, geometry {timer.ElapsedMilliseconds} ms");
        }
        void LateUpdate(){
            bool changed=architecture?.Distance?.Update(eye,source.productionBounds)??false;
            if(changed)materialCache?.Invalidate();
            // Camera cuts and large changes invalidate all cascades. Small
            // distant index changes follow StaticSunCache's existing motion
            // guards, including its whole-atlas refresh after settling.
            if(shadows!=null)shadows.SnowAtlas=stormWeather;
            shadows?.Update(changed&&architecture.Distance.Cut);materialCache?.Update();
        }
        void OnDestroy(){
            architecture?.Distance?.Dispose();
            depthPolicy?.Dispose();materialCache?.Dispose();shadows?.Dispose();foreach(var a in assets)if(a)Destroy(a);
            if(source&&source.house)Destroy(source.house.gameObject);
        }
        void Select(int k){
            view=k;
            switch(k){
                case 2:target=new Vector3(0,12.6f,-3.2f);yaw=-24;pitch=31;distance=15.8f;break;
                case 3:target=new Vector3(-5.67f,1.72f,-4.5f);yaw=-18;pitch=19;distance=3.55f;break;
                case 4:target=new Vector3(-5.55f,4.72f,-4.66f);yaw=-12;pitch=16;distance=4.6f;break;
                case 5:target=new Vector3(0,1.14f,-5.2f);yaw=-11;pitch=19;distance=9;break;
                case 6:target=new Vector3(-.31f,6.0f,-5.7f);yaw=6;pitch=25;distance=4.4f;break;
                case 8:target=new Vector3(4.8f,1.55f,-6.35f);yaw=97;pitch=11;distance=6.8f;break;
                case 9:target=new Vector3(7.65f,1.6f,-7.1f);yaw=-68;pitch=42;distance=4.5f;break;
                case 10:target=new Vector3(8.18f,1.73f,-7.53f);yaw=-32;pitch=16;distance=2.85f;break;
                case 11:case 12:target=new Vector3(k==11?-6.61f:6.61f,1.55f,-5.85f);yaw=0;pitch=86;distance=2.8f;break;
                case 15:target=new Vector3(-8.60f,5.20f,-4.41f);yaw=36;pitch=15;distance=4.65f;break;
                case 16:target=new Vector3(-2.41f,7.25f,-3.48f);yaw=-24;pitch=10;distance=3.5f;break;
                case 14:target=new Vector3(-6.49f,6.17f,-5.89f);yaw=5;pitch=-10;distance=1.30f;break;
                case 13:target=new Vector3(5.84f,17.46f,1.28f);yaw=-32;pitch=23;distance=2.8f;break;
                case 7:target=new Vector3(0,8.5f,1.2f);yaw=154;pitch=22;distance=38;break;
                default:target=new Vector3(0,8.12f,1.12f);yaw=-24;pitch=17;distance=37.8f;break;
            }Place();
        }
        public void ShowPhotoDetail(){
            StartPhotoWeather();
            SelectPhotoCamera(0);
        }
        public void ShowVolumeSnapshot(){
            if(!Ready)return;
            for(int i=0;i<volumeAssets.Length;i++)
                if(!volumeAssets[i])volumeAssets[i]=Resources.Load<TextAsset>("SnowReviews/"+volumeNames[i]);
            if(!volumeAssets[0])throw new FileNotFoundException("缺少石雕雪体数据。");
            if(!SelectVolumeView(1))return;
            if(palaceWeather)SetPalaceSpecimen(false);
            if(photoWeather)region.metresPerSecond=previousRate;
            reviewingVolume=true;cycle=false;palaceWeather=false;photoWeather=false;stormWeather=false;
            region.paused=true;region.Show(false);
            snowfall.gameObject.SetActive(false);
            volumeReview.enabled=true;
            eye.orthographic=true;
            Place();
        }
        bool SelectVolumeView(int index){
            int part=index<3?0:index-2;
            if(!volumeAssets[part])return false;
            if(!volumeRenderers[part]){
                var holder=new GameObject(volumeAssets[part].name);
                holder.transform.SetParent(transform,true);
                try{
                    var volume=holder.AddComponent<SnowVolumeSnapshot>();
                    volume.windCrust=Mathf.Clamp01(.9f/region.ReferenceSettlingSpeed*.57f);
                    volume.Load(volumeAssets[part]);
                }catch{Destroy(holder);throw;}
                volumeRenderers[part]=holder.GetComponent<MeshRenderer>();
            }
            bool visible=!reviewingVolume||!volumeReview||volumeReview.enabled;
            if(volumeReview)volumeReview.enabled=false;
            volumeReview=volumeRenderers[part];
            volumeReview.enabled=visible;
            if(part==1)SetBookmark(palaceTargets[7],palaceEyes[7],palaceSpans[7],37);
            else{
                int k=part==2?6:index;
                SetBookmark(photoTargets[k],photoEyes[k],photoSpans[k],20+k);
            }
            return true;
        }
        void SelectPhotoCamera(int index){
            SetBookmark(palaceWeather?palaceTargets[index]:photoTargets[index],
                palaceWeather?palaceEyes[index]:photoEyes[index],
                palaceWeather?palaceSpans[index]:photoSpans[index],(palaceWeather?30:20)+index);
        }
        void SetBookmark(Vector3 centre,Vector3 directionFromCentre,float span,int bookmark){
            target=centre;
            Vector3 offset=directionFromCentre.normalized;
            yaw=Mathf.Atan2(-offset.x,-offset.z)*Mathf.Rad2Deg;
            pitch=Mathf.Asin(offset.y)*Mathf.Rad2Deg;
            distance=span/(2f*Mathf.Tan(eye.fieldOfView*Mathf.Deg2Rad*.5f)*eye.aspect);
            view=bookmark;
            Place();
        }
        float CameraDistance=>reviewingVolume?Mathf.Max(4,distance):distance;
        void Place(){
            var r=Quaternion.Euler(pitch,yaw,0);
            if(reviewingVolume)eye.orthographicSize=distance*Mathf.Tan(eye.fieldOfView*Mathf.Deg2Rad*.5f);
            eye.transform.SetPositionAndRotation(target-r*Vector3.forward*CameraDistance,r);
        }
        // Meteorological bearing is the direction the wind comes FROM.
        // This gallery defines north as +Z and east as +X. Game weather uses
        // the same 3.5 m/s conversion when passing measured wind to the solver.
        public static Vector2 MeteorologicalDrift(float fromDegrees,float metresPerSecond,float referenceFallSpeed=SnowRegion.DefaultSettlingSpeed){
            float bearing=fromDegrees*Mathf.Deg2Rad;
            return -new Vector2(Mathf.Sin(bearing),Mathf.Cos(bearing))*(metresPerSecond/Mathf.Max(.1f,referenceFallSpeed));
        }
        public void StartPhotoWeather()=>BeginWeatherReview(false);
        public void ShowPalaceDetail(){
            BeginWeatherReview(true);
            SelectPhotoCamera(0);
        }
        public void ShowStormDetail(){
            if(!Ready)return;
            BeginWeatherReview(false,true);
            SelectPhotoCamera(5);
        }
        void SetStormStage(int stage){
            // Stage changes affect future weather. The existing snow and airborne parcels keep their history.
            stormStage=stage;
            photoSpeed=stage==1?16f:10f;
            photoFrom=stage<2?85f:265f;
            ApplyStormInput();
            UpdatePhotoWind();
        }
        void BeginWeatherReview(bool palace,bool storm=false){
            if(!Ready)return;
            if(reviewingVolume){
                volumeReview.enabled=false;
                reviewingVolume=false;
                eye.orthographic=false;
                snowfall.gameObject.SetActive(true);
            }
            if(!photoWeather)previousRate=region.metresPerSecond;
            if(palaceWeather!=palace)SetPalaceSpecimen(palace);
            palaceWeather=palace;photoWeather=true;cycle=false;photoGust=false;
            photoSpeed=palace?2.8f:.9f;photoFrom=palace?90f:85f;
            region.metresPerSecond=PhotoRate;
            stormWeather=storm;
            RestartPhoto();
        }
        void RestartPhoto(){
            snowfall.ClearFlight();
            if(stormWeather)SetStormStage(0);
            gustStartInput=0;
            region.Domain.Reset();UpdatePhotoWind();region.Sync();region.Show(true);region.paused=false;
        }
        void UpdatePhotoWind(){
            // At fixed source rate, input depth is a simulation clock. Pausing and
            // different frame rates therefore leave this example gust at the same phase.
            float elapsed=Mathf.Max(0,((float)region.Domain.IncidentDepth-gustStartInput)/PhotoRate);
            float phase=Mathf.Repeat(elapsed,12f);
            float pulse=phase>=4f&&phase<=8f?.5f-.5f*Mathf.Cos((phase-4f)*Mathf.PI*.5f):0;
            float speed=photoGust?Mathf.Lerp(photoSpeed,2f,pulse):photoSpeed;
            region.drift=MeteorologicalDrift(photoFrom,speed,region.ReferenceSettlingSpeed);
        }
        void SetPalaceSpecimen(bool active){
            region.ShowPalaceWall(active);
            // Keep the original footprint and extend it past the separate comparison wall.
            snowfall.SetSourceVolume(new Vector3(active?4.5f:0,12,0),new Vector3(active?48f:39f,22,36));
        }
        void Wind(int k){
            if(palaceWeather){SetPalaceSpecimen(false);palaceWeather=false;}
            if(photoWeather){region.metresPerSecond=previousRate;photoWeather=false;stormWeather=false;}
            direction=k;
            region.drift=k==4?Vector2.zero:new Vector2(k==0||k==3?.74f:-.74f,k==0||k==2?.47f:-.47f);
        }
        void Restart(int k){
            snowfall.ClearFlight();
            Wind(k);region.Domain.Reset();region.Sync();region.Show(true);region.paused=false;
        }
        void Update(){
            if(!Ready||recording)return;
            double now=Time.realtimeSinceStartupAsDouble;
            if(checkpoint==0)checkpoint=now;
            else frames++;
            if(now-checkpoint>=.75){
                fps=frames/(now-checkpoint);checkpoint=now;frames=0;
            }
            if(cycle&&!region.paused&&region.Domain.IncidentDepth>=(extended?.49:.16))Restart((direction+1)%4);
            if(photoWeather)UpdatePhotoWind();
            var k=Keyboard.current;
            if(k!=null&&reviewingVolume){
                if(k.bKey.wasPressedThisFrame)volumeReview.enabled=!volumeReview.enabled;
                if(k.hKey.wasPressedThisFrame)hud=!hud;
                for(int i=0;i<5;i++)if(k[Key.Digit1+i].wasPressedThisFrame)SelectVolumeView(i);
                if(k.f8Key.wasPressedThisFrame)ShowPhotoDetail();
                if(k.f11Key.wasPressedThisFrame)ShowPalaceDetail();
            }else if(k!=null){
                for(int i=0;i<7;i++)if(k[Key.F1+i].wasPressedThisFrame)Select(i+10);
                for(int i=0;i<9;i++)if(k[Key.Digit1+i].wasPressedThisFrame)Select(i+1);
                if(k.spaceKey.wasPressedThisFrame)region.paused=!region.paused;
                if(k.bKey.wasPressedThisFrame)region.Show(!region.Visible);
                if(k.rKey.wasPressedThisFrame){cycle=false;if(photoWeather)RestartPhoto();else Restart(direction);}
                if(k.f8Key.wasPressedThisFrame)ShowPhotoDetail();
                if(k.f11Key.wasPressedThisFrame)ShowPalaceDetail();
                if(k.f10Key.wasPressedThisFrame)region.ToggleCloseup();
                if(stormWeather&&k.kKey.wasPressedThisFrame){
                    float t=Mathf.SmoothStep(0,1,54f/83f);
                    StormCamera(new Vector3(0,8.3f,.6f),16+10*t,10+6*t,33.5f+6*t);
                }
                if(stormWeather&&k.f9Key.wasPressedThisFrame){
                    switch(inspection++%5){
                        case 0:StormCamera(new Vector3(-4.67f,14.73f,-3.85f),4,42,1.06f);break;
                        case 1:StormCamera(new Vector3(7.84f,8.51f,-3.04f),-78,20,3.7f);break;
                        case 2:StormCamera(new Vector3(8.76f,1.68f,1.295f),-101,20,3.8f);break;
                        case 3:StormCamera(new Vector3(24.607f,3.133f,-1.324f),74,5,11.3f);break;
                        case 4:StormCamera(new Vector3(23.65f,.96f,-6.34f),86,18,4.2f);break;
                    }
                }
                if(k.f9Key.wasPressedThisFrame&&photoWeather&&!palaceWeather&&!stormWeather){photoGust=!photoGust;gustStartInput=(float)region.Domain.IncidentDepth;UpdatePhotoWind();}
                if(k.cKey.wasPressedThisFrame){
                    cycle=false;
                    if(photoWeather&&!stormWeather){photoGust=false;photoSpeed=0f;RestartPhoto();}
                    else Restart(4);
                }
                if(k.wKey.wasPressedThisFrame){
                    cycle=false;
                    if(stormWeather){
                        if(stormStage==3)photoFrom=Mathf.Repeat(photoFrom+180f,360f);
                        else SetStormStage(stormStage<2?2:0);
                        UpdatePhotoWind();
                    }
                    else if(photoWeather){photoFrom=Mathf.Repeat(photoFrom+180f,360f);UpdatePhotoWind();}
                    else Wind(direction==4?0:direction^1);
                    region.paused=false;
                }
                if(k.qKey.wasPressedThisFrame||k.eKey.wasPressedThisFrame){
                    cycle=false;Restart((direction+(k.qKey.wasPressedThisFrame?3:1))%4);
                }
                if(k.tKey.wasPressedThisFrame){extended=!extended;cycle=true;Restart(direction==4?0:direction);}
                if(k.dKey.wasPressedThisFrame){cycle=!cycle;if(cycle)Restart(0);}
                if(k.hKey.wasPressedThisFrame)hud=!hud;
            }
            var m=Mouse.current;if(m==null)return;
            if(m.leftButton.wasPressedThisFrame){
                var pos=m.position.ReadValue();
                var guiPoint=new Vector2(pos.x,Screen.height-pos.y)/WeatherGuiScale;
                draggingWeatherControls=hud&&photoWeather&&WeatherPanel.Contains(guiPoint);
            }
            if(!m.leftButton.isPressed)draggingWeatherControls=false;
            if(draggingWeatherControls)return;
            var motion=m.delta.ReadValue();
            if(m.leftButton.isPressed){yaw+=motion.x*.18f;pitch=Mathf.Clamp(pitch-motion.y*.18f,-70,88);}
            if(m.middleButton.isPressed)target-=eye.transform.TransformDirection(new Vector3(motion.x,motion.y,0))*(distance*.00058f);
            float scroll=m.scroll.ReadValue().y;
            if(scroll!=0){
                float scale=Mathf.Exp(-Mathf.Sign(scroll)*.15f);
                Ray ray=eye.ScreenPointToRay(m.position.ReadValue());
                float anchorDistance=reviewingVolume?CameraDistance-eye.nearClipPlane:distance;
                var anchor=ray.GetPoint(anchorDistance/Mathf.Max(.15f,Vector3.Dot(ray.direction,eye.transform.forward)));
                target=Vector3.LerpUnclamped(anchor,target,scale);distance=Mathf.Clamp(distance*scale,.42f,69);
            }
            Place();
        }
        static float WeatherGuiScale=>Mathf.Clamp(Screen.width/1800f,.84f,1.6f);
        Rect WeatherPanel=>new Rect(16,16,477,stormWeather?248:photoWeather?222:65);
        void OnGUI(){
            if(!Ready||!hud||recording)return;
            float s=WeatherGuiScale;
            var old=GUI.matrix;GUI.matrix=Matrix4x4.Scale(new Vector3(s,s,1));
            if(reviewingVolume){
                GUI.Box(new Rect(16,16,690,67),"");
                GUI.Label(new Rect(28,22,490,22),"体积雪近景校样    固定微风天气    "+(volumeReview.enabled?"积雪":"裸模"));
                string parts="1 全身   2 鬃毛   3 眉眼"+(volumeAssets[1]?"   4 檐口":"")+(volumeAssets[2]?"   5 吻兽":"");
                GUI.Label(new Rect(28,48,655,22),parts+"    B 裸模   F8 / F11 实时天气   左键环绕   滚轮缩放");
                GUI.matrix=old;
                return;
            }
            GUI.Box(WeatherPanel,"");
            string windLabel=photoWeather?$"来向 {photoFrom:F0}° · 去向 {Mathf.Repeat(photoFrom+180f,360f):F0}°  {region.drift.magnitude*region.ReferenceSettlingSpeed:F2} m/s":"吹向 "+names[direction];
            if(photoWeather&&region.drift.sqrMagnitude<1e-9f)windLabel="无风  0.00 m/s";
            string title=stormWeather?"藏经阁 · 暴雪":palaceWeather?"故宫雪景参照 · 试验风况":"迎泽式藏经阁";
            GUI.Label(new Rect(28,22,460,24),$"{title}    /    {windLabel}    ·    {(region.paused?"暂停":region.metresPerSecond==0?"停雪":"降雪中")}");
            GUI.Label(new Rect(28,48,455,22),$"来雪量 {region.Domain.IncidentDepth*1000:F1} mm     视角 {view}   {fps:F1} FPS   滚轮缩放  左键环绕  中键平移");
            if(stormWeather){
                GUI.Label(new Rect(28,76,232,21),"F9 瓦口 / 背风檐 / 柱脚 / 林冠 / 林下");
                if(GUI.Button(new Rect(266,73,209,25),acceleratedStorm?"供雪  7.5 mm/s  ·  加速":"供雪  30 mm/h  ·  实时")){
                    acceleratedStorm=!acceleratedStorm;ApplyStormInput();
                }
                // Keep the stage controls available while inspecting intermediate winds.
                bool presetWind=Mathf.Approximately(photoSpeed,stormStage==1?16f:10f)
                             && Mathf.Abs(Mathf.DeltaAngle(photoFrom,stormStage<2?85f:265f))<.01f;
                for(int i=0;i<stormLabels.Length;i++){
                    string label=(stormStage==i&&(i==3||presetWind)?"● ":"")+stormLabels[i];
                    if(GUI.Button(new Rect(27+i*114,103,107,25),label))SetStormStage(i);
                }
                float centre=Mathf.Abs(Mathf.DeltaAngle(85f,photoFrom))<=90f?85f:265f;
                GUI.Label(new Rect(28,200,136,22),$"来风方向 {photoFrom:F1}°");
                float bearing=GUI.HorizontalSlider(new Rect(165,208,302,14),photoFrom,centre-8f,centre+8f);
                GUI.Label(new Rect(28,228,136,22),$"风速 {photoSpeed:F1} m/s");
                float speed=GUI.HorizontalSlider(new Rect(165,236,302,14),photoSpeed,10f,16f);
                if(bearing!=photoFrom||speed!=photoSpeed){
                    photoFrom=bearing;photoSpeed=speed;UpdatePhotoWind();
                }
            }else if(photoWeather){
                GUI.Label(new Rect(28,76,146,21),$"设定常风 {photoSpeed:F2} m/s");
                photoSpeed=GUI.HorizontalSlider(new Rect(173,83,163,14),photoSpeed,0f,palaceWeather?3.5f:1.5f);
                if(palaceWeather){
                    if(GUI.Button(new Rect(346,73,132,24),"反转风向")){
                        photoFrom=Mathf.Repeat(photoFrom+180f,360f);UpdatePhotoWind();
                    }
                }else if(GUI.Button(new Rect(346,73,132,24),photoGust?"示例阵风 开":"示例阵风 关")){
                    photoGust=!photoGust;gustStartInput=(float)region.Domain.IncidentDepth;
                }
                GUI.Label(new Rect(28,109,144,20),$"气象来向 {photoFrom:F0}°");
                photoFrom=GUI.HorizontalSlider(new Rect(173,116,293,14),photoFrom,0,359.9f);
                GUI.Label(new Rect(28,199,465,23),$"F10 切换  ·  {region.PhotoStatus}    微风遮挡 {(region.HasBreezeSky?"八向已载入":"基础数据")}");
            }
            if(photoWeather){
                var labels=palaceWeather?palaceLabels:photoLabels;
                for(int i=0;i<labels.Length;i++){
                    if(GUI.Button(new Rect(27+(i%4)*114,140+(i/4)*31,107,25),labels[i]))SelectPhotoCamera(i);
                }
            }
            float y=Screen.height/s-84;
            GUI.Box(new Rect(16,y,704,66),"");
            GUI.Label(new Rect(27,y+6,685,24),"1 全景    2 屋面    3 柱脚    4 梁架    5 石阶    6 檐口    7 背面      空格 暂停    B 裸模    H 界面");
            GUI.Label(new Rect(27,y+32,684,23),"D 四向轮播    Q / E 换向从零下雪    W 保留积雪反向    R 重新降雪    C 无风    F1–F4 细节    F5 瓦当仰视");
            GUI.Label(new Rect(24,y-25,695,24),$"8 侧看台阶    9 石狮俯视    F6 转角斗栱    F7 补间斗栱    F8 实拍微风    F11 故宫    T 轮播来雪量 {(extended?490:160)} mm");
            GUI.matrix=old;
        }
#if UNITY_EDITOR
        IEnumerator ProfileRun(string dir,bool thick=false){
            var rows=new List<string>{"mode,frame,ms,step_ms,wind_ms,forms_ms,flakes_ms,gpu_ms,tris,batches"};
            var timing=new FrameTiming[1];var fx=GetComponentInChildren<SnowTracers>();
            var main=region.GetComponentInChildren<MeshRenderer>();
            foreach(var r in region.GetComponentsInChildren<MeshRenderer>())if(r.name=="Mesh snow")main=r;
            Debug.Log($"Probe {main.name} {Screen.width}x{Screen.height} VSync {QualitySettings.vSyncCount} cap {Application.targetFrameRate}");
            bool fast=File.Exists(Path.Combine(dir,"fast.flag"));
            var original=shadows.Sun.shadows;
            bool travel=File.Exists(Path.Combine(dir,"deep.flag"));
            bool isolate=File.Exists(Path.Combine(dir,"isolate.flag"));
            foreach(var mode in travel?(isolate?new[]{"full","orbit","orbitPost","orbitNoSun","orbitBare","orbitNoHouse"}:new[]{"full","orbit","orbitPost"}):fast?new[]{"full","post","steps","full2","orbit"}:new[]{"full","static","bare","empty","snow","compute","liveBare"}){
                Select(mode=="post"||mode=="orbitPost"?3:mode=="steps"?5:1);
                bool live=travel||mode=="full"||mode=="full2"||mode=="liveBare"||mode=="post"||mode=="steps"||mode=="orbit";
                region.paused=!live;region.Show(mode!="bare"&&mode!="empty"&&mode!="liveBare");
                shadows.Sun.shadows=mode=="orbitNoSun"?LightShadows.None:original;
                if(mode=="orbitBare")region.Show(false);
                shadows?.Update(true);source.house.gameObject.SetActive(mode!="orbitNoHouse"&&mode!="empty"&&mode!="snow"&&mode!="compute");
                for(int i=0;i<24;i++)yield return null;
                double prev=Time.realtimeSinceStartupAsDouble;
                for(int i=0;i<(thick?180:fast?(mode=="orbit"?120:300):90);i++){
                    if(mode=="compute"){main.enabled=false;region.ProbeForm();}
                    if(mode.StartsWith("orbit",System.StringComparison.Ordinal)){yaw+=.20f;Place();}
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    double gpu=FrameTimingManager.GetLatestTimings(1,timing)>0?timing[0].gpuFrameTime:-1;
                    rows.Add(System.FormattableString.Invariant($"{mode},{i},{(now-prev)*1000:F4},{region.StepMs:F4},{region.WindMs:F4},{region.FormMs:F4},{fx.Cost:F4},{gpu:F4},{UnityEditor.UnityStats.triangles},{UnityEditor.UnityStats.batches}"));
                    prev=now;
                }
                if(mode=="orbit"||mode=="orbitPost"){
                    yield return new WaitForEndOfFrame();
                    var shot=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,(thick?"thick-":"")+mode+".png"),shot.EncodeToPNG());Destroy(shot);
                }
                File.WriteAllLines(Path.Combine(dir,thick?"thick.csv":"timing.csv"),rows);Debug.Log("Probe done "+mode);
            }
            shadows.Sun.shadows=original;
            source.house.gameObject.SetActive(true);shadows?.Update(true);region.Show(true);region.paused=true;
            if(travel)yield break;
            for(int w=0;w<2;w++){
                Select(1);Restart(w);Time.captureFramerate=24;region.metresPerSecond=.012f;
                for(int j=0;j<240;j++){yield return new WaitForEndOfFrame();if(j==0||j==239)region.AuditMesh(Path.Combine(dir,$"field-{w}-{j}.bin"));}
                region.paused=true;
                foreach(var k in new[]{1,3,5,6}){
                    Select(k);materialCache?.Invalidate();
                    for(int j=0;j<2;j++)yield return null;
                    yield return new WaitForEndOfFrame();
                    var refImage=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,$"direct-{w}-view{k}.png"),refImage.EncodeToPNG());Destroy(refImage);
                    for(int j=0;j<13;j++)yield return null;
                    yield return new WaitForEndOfFrame();
                    var im=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,$"wind-{w}-view{k}.png"),im.EncodeToPNG());Destroy(im);
                }
            }
            Debug.Log("Visual probe finished");
        }
        IEnumerator CaptureFrozenView(string file,System.Action<Color32[]> samples=null,int stableFrames=9){
            // Identical camera and stock for both captures; allow camera caches to settle.
            for(int i=0;i<stableFrames;i++)yield return null;
            yield return new WaitForEndOfFrame();
            var texture=ScreenCapture.CaptureScreenshotAsTexture();
            try{
                File.WriteAllBytes(file,texture.EncodeToPNG());
                if(samples!=null)samples(texture.GetPixels32());
            }
            finally{Destroy(texture);}
        }
        public IEnumerator CheckVolumeViews(string dir){
            if(recording){Debug.LogWarning("校样正在采集。");yield break;}
            recording=true;
            try{
                ShowVolumeSnapshot();
                while(UnityEditor.ShaderUtil.anythingCompiling)yield return null;
                var rows=new List<string>{"view,width,height,bare_repeat_change,snow_change,magenta_change"};
                for(int i=0;i<5;i++){
                    if(!SelectVolumeView(i))continue;
                    string stem=Path.Combine(dir,"volume-"+(i+1));
                    Color32[] bare=null,covered=null,again=null;
                    volumeReview.enabled=false;
                    yield return CaptureFrozenView(stem+"-bare.png",p=>bare=p,24);
                    volumeReview.enabled=true;
                    yield return CaptureFrozenView(stem+"-snow.png",p=>covered=p,24);
                    volumeReview.enabled=false;
                    yield return CaptureFrozenView(stem+"-bare-repeat.png",p=>again=p,24);
                    if(bare.Length!=covered.Length||bare.Length!=again.Length)
                        throw new InvalidDataException("校样采集时窗口尺寸变化。");
                    int repeat=0,snow=0,magenta=0;
                    for(int k=0;k<bare.Length;k++){
                        if(Different(bare[k],again[k]))repeat++;
                        if(Different(bare[k],covered[k])){
                            snow++;
                            var pixel=covered[k];
                            if(pixel.r>180&&pixel.b>180&&pixel.g<65)magenta++;
                        }
                    }
                    rows.Add($"{i+1},{Screen.width},{Screen.height},{repeat},{snow},{magenta}");
                    File.WriteAllLines(Path.Combine(dir,"visibility.csv"),rows);
                    if(snow<=Mathf.Max(80,bare.Length/500)||snow<=3*repeat||magenta>snow/20)
                        throw new InvalidDataException("雪体未呈现清晰差异，或存在错误着色。请检查 "+stem);
                }
                Debug.Log("Volume comparison captured: "+dir);
            }finally{
                if(volumeReview)volumeReview.enabled=true;
                if(reviewingVolume)SelectVolumeView(1);
                recording=false;
            }
        }
        static bool Different(Color32 a,Color32 b)=>
            Mathf.Abs(a.r-b.r)>18||Mathf.Abs(a.g-b.g)>18||Mathf.Abs(a.b-b.b)>18;
        public IEnumerator Review(string dir){
            recording=true;
            int rate=Time.captureFramerate;
            try{
                region.paused=true;
                for(int i=0;i<36;i++)yield return null;
                while(UnityEditor.ShaderUtil.anythingCompiling)yield return null;
                bool palace=File.Exists(Path.Combine(dir,"palace-weather.flag"));
                if(palace||File.Exists(Path.Combine(dir,"photo-weather.flag"))){
                    if(palace)ShowPalaceDetail();else ShowPhotoDetail();
                    string prefix=palace?"palace":"photo";
                    region.metresPerSecond=.0075f;
                    Time.captureFramerate=10;
                    foreach(int step in new[]{10,50,180}){
                        double target=step*.00075;
                        while(region.Domain.IncidentDepth+1e-7<target)yield return null;
                        region.paused=true;
                        for(int i=0;i<(palace?palaceLabels.Length:photoLabels.Length);i++){
                            SelectPhotoCamera(i);
                            int v=view;
                            yield return CaptureFrozenView(Path.Combine(dir,$"{prefix}-{step}-view{v}.png"));
                            if(region.PhotoEnabled){
                                region.ToggleCloseup();
                                try{yield return CaptureFrozenView(Path.Combine(dir,$"{prefix}-{step}-view{v}-base.png"));}
                                finally{region.ToggleCloseup();}
                            }
                            bool previous=region.Visible;
                            region.Show(false);
                            try{yield return CaptureFrozenView(Path.Combine(dir,$"{prefix}-{step}-view{v}-bare.png"));}
                            finally{region.Show(previous);}
                        }
                        File.WriteAllText(Path.Combine(dir,$"{prefix}-{step}.txt"),
                            System.FormattableString.Invariant($"wind_from_deg={photoFrom:R}\nwind_speed_scenario_ms={photoSpeed:R}\nincident_depth_m={region.Domain.IncidentDepth:R}\nbreeze_asset={region.HasBreezeSky}\ncloseup_enabled={region.PhotoEnabled}\nrenderer={SystemInfo.graphicsDeviceType}\n"));
                        region.paused=false;
                    }
                    yield break;
                }
                if(File.Exists(Path.Combine(dir,"deep.flag"))){
                    Restart(2);yield return ProfileRun(dir);Time.captureFramerate=10;
                    if(File.Exists(Path.Combine(dir,"mass.flag")))region.EnableMassAudit();
                    Restart(2);
                    for(int step=1;step<=650;step++){
                        yield return new WaitForEndOfFrame();
                        if(step!=50&&step!=180&&step!=650)continue;
                        region.paused=true;
                        Debug.Log($"Deep test {step} input {region.Domain.IncidentDepth*1000:F2} mm");
                        region.AuditMesh(Path.Combine(dir,$"deep-{step}.bin"));
                        foreach(int v in new[]{8,9,5,3,1,10,11,12,13,6,14}){
                            Select(v);
                            yield return CaptureFrozenView(Path.Combine(dir,$"deep-{step}-{v}.png"));
                            if(v==6||v==10||v==13||v==14){
                                bool wasVisible=region.Visible;
                                region.Show(false);
                                try{yield return CaptureFrozenView(Path.Combine(dir,$"bare-{step}-{v}.png"));}
                                finally{region.Show(wasVisible);}
                            }
                        }
                        region.paused=false;
                    }
                    region.EnableMassAudit(false);
                    Time.captureFramerate=0;yield return ProfileRun(dir,true);
                    Debug.Log("Deep test done");yield break;
                }
                if(File.Exists(Path.Combine(dir,"profile.flag"))||File.Exists(Path.Combine(dir,"fast.flag"))){
                    Restart(0);for(int i=0;i<110;i++)yield return null;
                    yield return ProfileRun(dir);yield break;
                }
                bool film=File.Exists(Path.Combine(dir,"record.flag"));
                Directory.CreateDirectory(Path.Combine(dir,"frames"));
                Time.captureFramerate=24;
                region.metresPerSecond=.012f;
                for(int w=0;w<(film?4:2);w++){
                    region.paused=true;yield return null;
                    Select(1);Restart(w);
                    for(int j=0;j<240;j++){
                        yield return new WaitForEndOfFrame();
                        if(j==0||j==8||j==24||j==239)region.AuditMesh(Path.Combine(dir,$"field-{w}-{j}.bin"));
                        if(film||j==0||j==8||j==24||j==239){
                            var frame=ScreenCapture.CaptureScreenshotAsTexture();
                            if(film)File.WriteAllBytes(Path.Combine(dir,"frames",((w*240)+j).ToString("D4")+".jpg"),frame.EncodeToJPG(95));
                            if(j==0||j==8||j==24||j==239)File.WriteAllBytes(Path.Combine(dir,$"wind-{w}-{j}.png"),frame.EncodeToPNG());
                            Destroy(frame);
                        }
                    }
                    region.paused=true;
                    Debug.Log($"Gallery direction {w} stock input {region.Domain.IncidentDepth:F4} m");
                    foreach(int k in new[]{2,3,4,5,6,7}){
                        Select(k);for(int j=0;j<4;j++)yield return null;
                        yield return new WaitForEndOfFrame();
                        var image=ScreenCapture.CaptureScreenshotAsTexture();
                        File.WriteAllBytes(Path.Combine(dir,$"wind-{w}-view{k}.png"),image.EncodeToPNG());Destroy(image);
                    }
                }
                Time.captureFramerate=rate;
                Select(1);Restart(0);
                for(int i=0;i<16;i++)yield return null;
                var ms=new string[120];
                double t=Time.realtimeSinceStartupAsDouble;
                for(int i=0;i<ms.Length;i++){
                    yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    ms[i]=((now-t)*1000).ToString("F4",System.Globalization.CultureInfo.InvariantCulture);t=now;
                }
                File.WriteAllLines(Path.Combine(dir,"display-ms.txt"),ms);
                Debug.Log("Gallery capture complete");
            }finally{
                region.EnableMassAudit(false);Time.captureFramerate=rate;region.metresPerSecond=.0075f;recording=false;
                if(File.Exists(Path.Combine(dir,"deep.flag"))){
                    extended=true;cycle=false;Select(10);region.paused=true;
                }else if(File.Exists(Path.Combine(dir,"palace-weather.flag"))||File.Exists(Path.Combine(dir,"photo-weather.flag"))){
                    cycle=false;SelectPhotoCamera(0);region.paused=true;
                }else{cycle=true;Select(1);Restart(0);}
            }
        }
#endif
    }
}