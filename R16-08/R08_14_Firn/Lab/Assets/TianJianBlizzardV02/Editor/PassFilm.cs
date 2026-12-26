using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace TianJian.BlizzardV02.Editor
{
    [InitializeOnLoad]
    public static class PassFilm
    {
        const string Pending="TianJian.BlizzardV02.ReviewFilm";
        const string Interactive="TianJian.BlizzardV02.InteractivePass";
        const int Fps=24;
        static readonly string[] Names={"01-storm","02-lightning","03-footprints","04-actions","05-tree-snow","06-architecture"};
        static readonly int[] Length={7,8,7,10,10,8};
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static PassFilm()
        {
            EditorApplication.playModeStateChanged+=s=>{
                if(s==PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Interactive,false)){
                    SessionState.EraseBool(Interactive);
                    EditorApplication.delayCall+=()=>{
                        var player=Object.FindFirstObjectByType<BlizzardTestWalker>();
                        var weather=WeatherManager.Active;
                        if(player && Camera.main && weather && !player.ExternalControl)
                            Debug.Log("Interactive mountain pass ready | "+SceneManager.GetActiveScene().path+" | "+weather.preset.name+" | "+SystemInfo.graphicsDeviceType);
                    };
                }
                var dir=SessionState.GetString(Pending,"");
                if(s!=PlayModeStateChange.EnteredPlayMode || dir.Length==0)return;
                EditorApplication.delayCall+=()=>{
                    EditorApplication.LockReloadAssemblies();
                    var host=Object.FindFirstObjectByType<WeatherManager>();
                    if(!host) { End(dir,4,"Missing weather scene"); return; }
                    host.StartCoroutine(Guard(Roll(dir,host),dir));
                };
            };
        }
        public static void Run()
        {
            var args=Environment.GetCommandLineArgs();int arg=Array.IndexOf(args,"-blizzardOutput");
            if(arg<0||arg+1>=args.Length)throw new ArgumentException("Supply -blizzardOutput");
            var dir=Path.GetFullPath(args[arg+1]);Directory.CreateDirectory(dir);
            EditorSceneManager.OpenScene(BlizzardLabAssets.ScenePath);
            PassFinishes.Apply();PassArchitecture.Apply();
            foreach(var id in AssetDatabase.FindAssets("t:Shader",new[]{BlizzardLabAssets.Root})){
                var shader=AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(id));
                if(ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException(shader.name+" has compiler errors");
            }
            SessionState.SetString(Pending,dir);EditorApplication.EnterPlaymode();
        }
        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Play revised mountain pass")]
        public static void PlayForReview()
        {
            if(Application.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene(BlizzardLabAssets.ScenePath);
            var gameView=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if(gameView!=null)EditorWindow.GetWindow(gameView).Focus();
            SessionState.SetBool(Interactive,true);
            EditorApplication.delayCall+=EditorApplication.EnterPlaymode;
        }
        static void End(string dir,int status,string detail){
            File.WriteAllText(Path.Combine(dir,"capture-status.txt"),detail);
            SessionState.EraseString(Pending);EditorApplication.UnlockReloadAssemblies();EditorApplication.Exit(status);
        }
        static IEnumerator Guard(IEnumerator run,string dir)
        {
            while(true){
                object step;
                try {if(!run.MoveNext())break;step=run.Current;}
                catch(Exception e){(run as IDisposable)?.Dispose();End(dir,3,e.ToString());yield break;}
                yield return step;
            }
        }
        static void Place(BlizzardTestWalker actor,Vector3 where)
        {
            actor.Drive(Vector2.zero);
            var motor=actor.GetComponent<CharacterController>();motor.enabled=false;
            actor.transform.SetPositionAndRotation(where,Quaternion.identity);motor.enabled=true;
            foreach(var sole in actor.GetComponentsInChildren<SnowInteractionEmitter>())sole.Release();
            Physics.SyncTransforms();
        }
        static void Aim(Camera view,Vector3 eye,Vector3 target,float fov)
        {
            view.transform.position=eye;view.transform.LookAt(target);view.fieldOfView=fov;
        }
        static IEnumerator Roll(string dir,WeatherManager manager)
        {
            var errors=new List<string>();
            void Log(string message,string trace,LogType kind){if(kind==LogType.Exception||kind==LogType.Error||kind==LogType.Assert)errors.Add(message+"\n"+trace);}
            Application.logMessageReceived+=Log;
            Time.captureFramerate=Fps;Time.timeScale=1;UnityEngine.Random.InitState(57137);
            var actor=Object.FindFirstObjectByType<BlizzardTestWalker>();
            var cam=Camera.main;cam.GetComponent<BlizzardOrbitCamera>().enabled=false;
            cam.GetComponent<HDAdditionalCameraData>().antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
            var weather=manager.GetComponent<BlizzardAtmosphere>();var lightning=manager.GetComponent<StormLightning>();
            var surface=manager.GetComponent<SnowSurfaceSystem>();
            actor.ExternalControl=true;manager.quality=2;manager.focus=actor.transform;
            // All clips run the playable storm profile. Suppress spontaneous discharges to repeat the lighting take.
            manager.Profile.lightningInterval=0;
            for(int i=0;i<36;i++)yield return null;
            var tree=GameObject.Find("Trail snow pine").GetComponent<TreeSnow>();
            var shrub=GameObject.Find("Pass dwarf juniper").GetComponent<TreeSnow>();
            var point=tree.ContactPoint;
            var selected=Environment.GetEnvironmentVariable("TJ_FILM_SHOTS")??"";
            using(var info=new StreamWriter(Path.Combine(dir,"run.txt"))){
                info.WriteLine(DateTime.UtcNow.ToString("O"));info.WriteLine(SceneManager.GetActiveScene().path);
                info.WriteLine(Application.unityVersion+" "+SystemInfo.graphicsDeviceType+" "+SystemInfo.graphicsDeviceName);
                info.WriteLine("Profile "+manager.preset.name+"; 1920 x 1080; fixed simulation 24 fps; tree contact "+point);
            }
            foreach(int shot in new[]{4,0,1,2,3,5})
            {
                if(selected.Length>0 && Array.IndexOf(selected.Split(','),(shot+1).ToString())<0)continue;
                string stem=Path.Combine(dir,Names[shot]);
                var origins=new[]{new Vector3(-.72f,.036f,-10.7f),new Vector3(1,.036f,-5),new Vector3(-.4f,.036f,-5.70f),
                    new Vector3(.35f,.036f,-13),new Vector3(point.x,.036f,point.z-3.1f),new Vector3(4,.036f,-2.5f)};
                Place(actor,origins[shot]);surface.ClearState();
                for(int warm=0;warm<20;warm++)yield return null;
                Debug.Log("Recording "+Names[shot]);
                int baselineLeft=actor.LeftCount, baselineRight=actor.RightCount;
                int baselinePowder=weather.PowderParticlesEmitted;
                using(var data=new StreamWriter(stem+".csv"))
                using(var film=new PassFilmWriter(stem,cam,1920,1080,Fps))
                {
                    data.WriteLine("frame,t,actor_x,actor_y,actor_z,wind_mps,fog_m,airborne,ground_batches,curtains,flash,branches,left_writes,right_writes,surface_pages,powder,landings,slide_writes,pine_body,pine_weapon,pine_wind,pine_snow_fraction,pine_clumps,pine_powder,shrub_body,shrub_weapon");
                    for(int i=0;i<Length[shot]*Fps;i++)
                    {
                        float t=(float)i/Fps, u=t/Length[shot];var p=actor.transform.position;
                        if(shot==0) {
                            actor.Drive(Vector2.up);
                            Aim(cam,p+new Vector3(-2.05f+.8f*u,1.35f,-3.65f),p+new Vector3(.5f,1.35f,3.8f),54);
                        } else if(shot==1){
                            // Across the ridge, above the conifer canopy; leave negative space for branching.
                            Aim(cam,new Vector3(-3.6f,2.1f,-4.7f),new Vector3(-9.0f,9.5f,14.4f),63);
                            if(i==32)lightning.Trigger(StormKind.Near);
                            if(i==166)lightning.Trigger(StormKind.CloudToCloud);
                        } else if(shot==2){
                            actor.Drive(t<3.65f?Vector2.up:Vector2.zero);
                            var track=Vector3.Lerp(origins[shot],actor.transform.position,.25f+.70f*Mathf.Clamp01((t-3.75f)/3.3f));
                            if(t<3.75f)Aim(cam,p+new Vector3(1.05f,.67f,-1.23f),p+new Vector3(0,.15f,-.27f),52);
                            else Aim(cam,track+new Vector3(.50f,.70f,-1.05f),track+new Vector3(.02f,.14f,.02f),49);
                        } else if(shot==3){
                            actor.Drive((t<1.6f || (t>2.2f && t<3.66f) || (t>5.1f && t<6.6f))?Vector2.up:Vector2.zero,true);
                            if(i==39)actor.Act(BlizzardAction.Brake);
                            if(i==88)actor.Act(BlizzardAction.Slide);
                            if(i==150)actor.Act(BlizzardAction.Jump);
                            if(i==193)actor.Act(BlizzardAction.Roll);
                            Aim(cam,p+new Vector3(2.22f,1.04f,-2.85f),p+new Vector3(0,.58f,.08f),49);
                        } else if(shot==4){
                            if(t<6.8f){
                                Aim(cam,new Vector3(1.35f,1.12f,3.8f),point+new Vector3(-.44f,-.01f,-.02f),49);
                                if(t<3.05f)actor.Drive(t>.64f && p.z<point.z-1.06f?Vector2.up:Vector2.zero);
                                else {
                                    // After the branch has settled from the cut, walk under it and withdraw.
                                    Vector2 walk=Vector2.zero;
                                    if(t>4.80f && t<5.66f)walk=Vector2.up;
                                    if(t>5.99f && t<6.74f)walk=Vector2.down;
                                    actor.Drive(walk);
                                    if(i==81)actor.Act(BlizzardAction.Strike);
                                }
                            } else {
                                var bush=shrub.ContactPoint;
                                if(i==164)Place(actor,new Vector3(bush.x,.036f,bush.z-1.42f));
                                actor.Drive(t>7.23f && p.z<bush.z+.12f?Vector2.up:Vector2.zero);
                                Aim(cam,bush+new Vector3(1.55f,.40f,-1.36f),bush+new Vector3(-.1f,.03f,.05f),53);
                            }
                        } else {
                            var anchor=new Vector3(6,0,3.7f);
                            if(t<3.1f)Aim(cam,anchor+new Vector3(-4.4f+1.15f*u,2.13f,-6.3f+2.6f*u),anchor+new Vector3(-.25f,2.55f,.08f),47);
                            else if(t<5.5f)Aim(cam,anchor+new Vector3(-2.7f+.46f*(t-3.1f),3.7f,-4.8f),anchor+new Vector3(-.71f,3.57f,-1.9f),46);
                            else Aim(cam,new Vector3(.66f,.89f+.13f*(t-5.5f),4.4f+.62f*(t-5.5f)),new Vector3(-.65f,1.55f,9.55f+.5f*(t-5.5f)),53);
                        }
                        yield return null;
                        film.Capture();
                        p=actor.transform.position;
                        var line=FormattableString.Invariant($"{i},{t:F3},{p.x:F3},{p.y:F3},{p.z:F3},{manager.WindAt(p).magnitude:F2},{weather.FogDistance:F2},{weather.LiveParticles},{weather.GroundEmissions},{weather.SnowCurtains},{lightning.Flash01:F4},{lightning.BranchCount},{actor.LeftCount-baselineLeft},{actor.RightCount-baselineRight},{surface.PageCount},{weather.PowderParticlesEmitted-baselinePowder},{actor.LandingCount},{actor.SlideCount},{tree.BodyReleases},{tree.WeaponReleases},{tree.WindReleases},{tree.RemainingSnow01:F6},{tree.ClumpsEmitted},{tree.PowderEmitted},{shrub.BodyReleases},{shrub.WeaponReleases}");
                        data.WriteLine(line);
                    }
                }
                actor.Drive(Vector2.zero);
            }
            Application.logMessageReceived-=Log;File.WriteAllLines(Path.Combine(dir,"game-errors.txt"),errors);
            End(dir,errors.Count==0?0:2,errors.Count==0?"finished":"runtime errors "+errors.Count);
        }
    }
}
