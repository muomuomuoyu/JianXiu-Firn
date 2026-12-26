using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace TianJian.SnowLabV3.Editor
{
    [InitializeOnLoad]
    public static class SampleSession
    {
        public const string Root="Assets/TianJianSnowLabV03";
        const string Job="SnowLabV03.Job",Folder="SnowLabV03.Output";
        static string ScenePath(Sample s)=>Root+"/Scenes/"+s+".unity";
        static T Load<T>(string file) where T:UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(file);
        static SampleSession(){
            EditorApplication.playModeStateChanged+=s=>{
                if(s!=PlayModeStateChange.EnteredPlayMode)return;
                string job=SessionState.GetString(Job,"");if(job.Length==0)return;
                var room=UnityEngine.Object.FindFirstObjectByType<SpecimenRoom>();
                room.Automated=true;var dest=SessionState.GetString(Folder,"");
                SessionState.EraseString(Job);
                void Launch(){
                    EditorApplication.update-=Launch;
                    File.WriteAllText(Path.Combine(dest,"job.txt"),job+" entered Play Mode");
                    EditorApplication.LockReloadAssemblies();
                    void Quit(int n){
                        if(job=="bench")PlayerSettings.enableFrameTimingStats=SessionState.GetBool("SnowLabV03.OriginalTimingStats",false);
                        EditorApplication.UnlockReloadAssemblies();EditorApplication.Exit(n);
                    }
                    if(job=="bench")room.gameObject.AddComponent<PerformanceRoute>().Begin(room,dest,Quit);
                    else if(job=="frame")FrameInspection.Begin(room,dest,Quit);
                    else if(job=="regression")RegressionSession.Begin(dest,Quit);
                    else FilmSession.Start(room,dest,Quit);
                }
                EditorApplication.update+=Launch;
            };
        }
        static void SetStage(){
            Directory.CreateDirectory(Root+"/Scenes");AssetDatabase.Refresh();
            string skyPath=Root+"/Scenes/Neutral daylight.asset";
            var profile=Load<VolumeProfile>(skyPath);
            if(!profile){
                profile=ScriptableObject.CreateInstance<VolumeProfile>();AssetDatabase.CreateAsset(profile,skyPath);
                var env=profile.Add<VisualEnvironment>();env.skyType.Override((int)SkyType.Gradient);
                var sky=profile.Add<GradientSky>();sky.top.Override(new Color(.29f,.42f,.57f));sky.middle.Override(new Color(.67f,.73f,.78f));
                sky.bottom.Override(new Color(.33f,.34f,.35f));sky.exposure.Override(10f);
                var exposure=profile.Add<Exposure>();exposure.mode.Override(ExposureMode.Fixed);exposure.fixedExposure.Override(11);
                var blur=profile.Add<MotionBlur>();blur.active=false;blur.intensity.Override(0);
                var fog=profile.Add<Fog>();fog.enabled.Override(false);
                foreach(var c in profile.components)AssetDatabase.AddObjectToAsset(c,profile);
                EditorUtility.SetDirty(profile);AssetDatabase.SaveAssets();
            }
            foreach(Sample s in Enum.GetValues(typeof(Sample))){
                if(Load<SceneAsset>(ScenePath(s)))continue;
                var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
                var room=new GameObject("Snow laboratory · "+s).AddComponent<SpecimenRoom>();room.sample=s;
                const string materials="Assets/TianJianBlizzardV02/Lab/Assets/";
                room.granite=Load<Material>(materials+"Carved granite.mat");room.cedar=Load<Material>(materials+"Weathered cedar.mat");room.tile=Load<Material>(materials+"Glazed roof tile.mat");
                var cam=new GameObject("Specimen camera");room.view=cam.AddComponent<Camera>();cam.tag="MainCamera";
                room.view.nearClipPlane=.028f;room.view.farClipPlane=750;cam.AddComponent<AudioListener>();
                cam.AddComponent<HDAdditionalCameraData>().antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
                cam.transform.position=new Vector3(3.1f,2,-4.5f);cam.transform.LookAt(new Vector3(0,.63f,0));
                var key=new GameObject("Broad winter sun").AddComponent<Light>();key.type=LightType.Directional;
                var hd=key.gameObject.AddComponent<HDAdditionalLightData>();hd.angularDiameter=4.2f;
                key.intensity=s==Sample.Storm?5800:9800;key.shadows=LightShadows.Soft;key.color=new Color(.97f,.96f,.93f);key.transform.rotation=Quaternion.Euler(25,-42,0);
                var volume=new GameObject("Fixed neutral exposure").AddComponent<Volume>();volume.isGlobal=true;volume.priority=0;volume.sharedProfile=profile;
                EditorSceneManager.SaveScene(scene,ScenePath(s));
            }
            AssetDatabase.SaveAssets();
            foreach(var guid in AssetDatabase.FindAssets("t:Shader",new[]{Root})){
                var shader=Load<Shader>(AssetDatabase.GUIDToAssetPath(guid));
                if(shader&&ShaderUtil.ShaderHasError(shader))throw new Exception("Shader import: "+shader.name+" "+string.Join(" ",ShaderUtil.GetShaderMessages(shader).Select(e=>e.message)));
            }
        }
        public static void Execute(){
            string job=PerformanceRoute.Arg("-snowJob"),folder=PerformanceRoute.Arg("-snowOutput");
            if(string.IsNullOrEmpty(job)||string.IsNullOrEmpty(folder))throw new ArgumentException("Supply -snowJob and -snowOutput");
            Directory.CreateDirectory(folder);SetStage();
            if(job=="build"){
                var opts=new BuildPlayerOptions{scenes=Enum.GetValues(typeof(Sample)).Cast<Sample>().Select(ScenePath).ToArray(),
                    locationPathName=Path.Combine(folder,"SnowLab.exe"),target=BuildTarget.StandaloneWindows64,options=BuildOptions.Development};
                bool timing=PlayerSettings.enableFrameTimingStats;
                BuildReport report;
                try{PlayerSettings.enableFrameTimingStats=true;report=BuildPipeline.BuildPlayer(opts);}
                finally{PlayerSettings.enableFrameTimingStats=timing;}
                File.WriteAllText(Path.Combine(folder,"build.txt"),report.summary.result+"\nErrors "+report.summary.totalErrors+"\nBytes "+report.summary.totalSize);
                EditorApplication.Exit(report.summary.result==BuildResult.Succeeded?0:4);return;
            }
            if(job=="bench"){
                SessionState.SetBool("SnowLabV03.OriginalTimingStats",PlayerSettings.enableFrameTimingStats);
                PlayerSettings.enableFrameTimingStats=true;
            }
            EditorSceneManager.OpenScene(ScenePath(Sample.Field));
            SessionState.SetString(Job,job);SessionState.SetString(Folder,folder);EditorApplication.EnterPlaymode();
        }
        [MenuItem("Tools/Tian Jian/Snow V0.3/Open five-sample lab")]
        public static void Open(){
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene(ScenePath(Sample.Field));
            var game=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");if(game!=null)EditorWindow.GetWindow(game).Focus();
            EditorApplication.delayCall+=EditorApplication.EnterPlaymode;
        }
    }
}
