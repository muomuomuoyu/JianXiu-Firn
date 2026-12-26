using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace TianJian.SnowLabV3.Editor
{
    static class RegressionSession
    {
        public static void Begin(string dir,Action<int> quit){
            var host=new GameObject("V03 compatibility checks");Object.DontDestroyOnLoad(host);
            host.AddComponent<PerformanceRoute>().StartCoroutine(Run(dir,quit));
        }
        static IEnumerator Run(string dir,Action<int> quit){
            int errors=0;Time.captureDeltaTime=1f/60f;
            Application.LogCallback track=(m,st,k)=>{if(k==LogType.Error||k==LogType.Exception||k==LogType.Assert)errors++;};
            Application.logMessageReceived+=track;
            using(var log=new StreamWriter(Path.Combine(dir,"versions.tsv"))){
                log.AutoFlush=true;log.WriteLine("scene\tactiveScene\tactor\tweather\tleftFootWrites\trightFootWrites\ttravelMetres\tmanualLightning\tV03Components");
                foreach(string ver in new[]{"","V02"}){
                    string scene="Assets/TianJianBlizzard"+ver+"/Lab/MountainPass.unity";
                    yield return EditorSceneManager.LoadSceneAsyncInPlayMode(scene,new LoadSceneParameters(LoadSceneMode.Single));
                    for(int i=0;i<24;i++)yield return null;
                    var all=Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
                    string prefix="TianJian.Blizzard"+ver+".";
                    var actor=Array.Find(all,x=>x&&x.GetType().FullName==prefix+"BlizzardTestWalker");
                    var weather=Array.Find(all,x=>x&&x.GetType().FullName==prefix+"WeatherManager");
                    var flash=Array.Find(all,x=>x&&x.GetType().FullName==prefix+"StormLightning");
                    int foot=0,rightFoot=0;float light=0,travel=0;
                    if(actor){var type=actor.GetType();type.GetProperty("ExternalControl").SetValue(actor,true);
                        var count=type.GetProperty("LeftCount");int first=(int)count.GetValue(actor);
                        var right=type.GetProperty("RightCount");int firstRight=(int)right.GetValue(actor);var start=actor.transform.position;
                        var move=type.GetMethod("Drive");move.Invoke(actor,new object[]{Vector2.up,false});
                        if(flash)flash.GetType().GetMethod("Trigger",Type.EmptyTypes).Invoke(flash,null);
                        for(int n=0;n<240;n++){yield return null;if(flash)light=Mathf.Max(light,(float)flash.GetType().GetProperty("Flash01").GetValue(flash));}
                        foot=(int)count.GetValue(actor)-first;rightFoot=(int)right.GetValue(actor)-firstRight;
                        travel=Vector3.ProjectOnPlane(actor.transform.position-start,Vector3.up).magnitude;}
                    int leaks=Object.FindObjectsByType<SpecimenRoom>(FindObjectsSortMode.None).Length;
                    if(!actor||!weather||light<=0||foot<=0||rightFoot<=0||travel<.5f||leaks!=0)errors++;
                    log.WriteLine(FormattableString.Invariant($"{scene}\t{SceneManager.GetActiveScene().path}\t{(bool)actor}\t{(bool)weather}\t{foot}\t{rightFoot}\t{travel:F3}\t{light:F4}\t{leaks}"));
                }
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/OutdoorsScene.unity",new LoadSceneParameters(LoadSceneMode.Single));
                for(int n=0;n<20;n++)yield return null;
                var scripts=Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
                log.WriteLine("Outdoors\t"+SceneManager.GetActiveScene().path+"\nactiveWeatherManagers\t"+scripts.Count(x=>x&&x.GetType().Name=="WeatherManager"));
                log.WriteLine("roots\t"+SceneManager.GetActiveScene().rootCount+"\nerrors\t"+errors);
            }
            Application.logMessageReceived-=track;quit(errors==0?0:3);
        }
    }
}
