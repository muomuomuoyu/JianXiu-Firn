using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using TianJian.Blizzard;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104.Editor
{
    [InitializeOnLoad]
    public static class ShowDynamic104
    {
        const string Folder="Assets/Snow104V4/",Scene=Folder+"104 藏经阁 · 动态风雪.unity",Ticket="Snow104.Live.Output";
        static ShowDynamic104(){
            EditorApplication.playModeStateChanged+=state=>{
                if(state!=PlayModeStateChange.EnteredPlayMode)return;
                var dir=SessionState.GetString(Ticket,"");if(dir.Length==0)return;
                SessionState.EraseString(Ticket);
                EditorApplication.delayCall+=()=>{
                    var d=Object.FindFirstObjectByType<Dynamic104>();
                    if(!d){Debug.LogError("No 104 v4 demo");return;}
                    d.StartCoroutine(Record(d,dir));
                };
            };
        }
        public static void Show(){
            var args=Environment.GetCommandLineArgs();string dir=args[Array.IndexOf(args,"-snowOutput")+1];
            if(EditorApplication.isPlaying||SceneManager.GetActiveScene().isDirty)throw new InvalidOperationException("Unsaved scene");
            Inspection104.SkipPreview=true;
            try{
                if(!File.Exists(Scene)){
                    var s=EditorSceneManager.OpenScene(Folder+"104 藏经阁风雪 · 最新整栋.unity");
                    var v=Object.FindFirstObjectByType<Inspection104>();
                    if(!v.abbGeometry)throw new IOException("Missing ABB104");
                    var w=new GameObject("天剑宗 · 暴风雪风场");w.AddComponent<WindField>();
                    var wm=w.AddComponent<WeatherManager>();
                    wm.preset=AssetDatabase.LoadAssetAtPath<WeatherProfile>("Assets/TianJianBlizzard/Profiles/Blizzard.asset");
                    wm.initialFraction=0;wm.quality=1;wm.focus=v.eye.transform;
                    var d=v.gameObject.AddComponent<Dynamic104>();
                    d.weather=wm;d.atmosphere=w.AddComponent<BlizzardAtmosphere>();
                    d.displacement=AssetDatabase.LoadAssetAtPath<ComputeShader>(Folder+"Drift104.compute");
                    if(!d.displacement||!wm.preset)throw new IOException("Missing wind or compute asset");
                    v.name="104 · 迎泽式藏经阁  /  R 重新积雪  /  空格 暂停  /  ← → 风向";v.Select(0);
                    if(!EditorSceneManager.SaveScene(s,Scene))throw new IOException(Scene);
                }else EditorSceneManager.OpenScene(Scene);
                SessionState.SetString(Ticket,dir);EditorApplication.EnterPlaymode();
            }finally{Inspection104.SkipPreview=false;}
        }
        static IEnumerator Record(Dynamic104 d,string dir){
            var v=d.GetComponent<Inspection104>();
            var game=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();game.maximized=true;game.Repaint();
            for(int j=0;j<6;j++)yield return null;
            if(v.productionObjects!=11680||d.failure!=null){Debug.LogError("104 live setup failed "+d.failure);yield break;}
            if(File.Exists(Path.Combine(dir,"review"))){
                string name=File.ReadAllText(Path.Combine(dir,"review")).Trim();
                if(File.Exists(Path.Combine(dir,"test-perf")))yield return Profile104.Measure(d,v,dir,false);
                yield return WorldReview104.Run(d,v,dir,name);
                if(name=="early"){
                    while(!File.Exists(Path.Combine(dir,"recheck")))yield return null;
                    yield return WorldReview104.Run(d,v,dir,"old");
                }
            }
            if(File.Exists(Path.Combine(dir,"profile-only"))){
                yield return Profile104.Measure(d,v,dir,true);
                yield break;
            }
            if(!File.Exists(Path.Combine(dir,"skip-record"))){
                var frames=Directory.CreateDirectory(Path.Combine(dir,"frames")).FullName;
                var rt=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                rt.Create();v.eye.targetTexture=rt;
                var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                void Grab(string name){
                    var prev=RenderTexture.active;RenderTexture.active=rt;
                    tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply(false);RenderTexture.active=prev;
                    if(name.EndsWith(".png"))File.WriteAllBytes(Path.Combine(dir,name),tex.EncodeToPNG());
                    else File.WriteAllBytes(Path.Combine(frames,name),tex.EncodeToJPG(95));
                }
                try{
                    bool edgeTest=File.Exists(Path.Combine(dir,"edge-check"));
                    foreach(bool calm in edgeTest?new[]{false}:new[]{false,true}){
                    string prefix=calm?"calm-":"wind-";
                    frames=Directory.CreateDirectory(Path.Combine(dir,prefix+"frames")).FullName;
                    d.freeze=true;v.Select(0);v.Visibility(true,true);d.Weather(calm);
                    for(int j=0;j<15;j++)yield return null;
                    Grab(prefix+"bare.png");d.freeze=false;
                    int frame=0,last=0,stage=0;
                    int[] marks=edgeTest?new[]{4,16,38,48,76}:calm?new[]{1,4,8,16}:new[]{1,4,8,16,24,36,48};
                    var start=Time.realtimeSinceStartup;
                    using(var log=new StreamWriter(Path.Combine(dir,prefix+"play.csv"),false)){
                        log.AutoFlush=true;log.WriteLine("frame,wall_s,parcels,weatherFlakes,sim_s,input,air,settled,escaped,error,speed,azimuth,rate,left,right,south,north,ridge,groundSW,groundNE,filmKg,postsKg,railKg,openingsKg,otherKg");
                        while(stage<marks.Length){
                            if(d.failure!=null||Time.realtimeSinceStartup-start>260)throw new IOException("104 stalled "+d.failure);
                            yield return null;
                            if(last==d.packet)continue;
                            last=d.packet;
                            log.WriteLine(FormattableString.Invariant($"{frame},{Time.realtimeSinceStartup-start:F3},{d.particles},{d.atmosphere.LiveParticles},")+string.Join(",",d.data.Select(x=>x.ToString("R",CultureInfo.InvariantCulture))));
                            if(System.Math.Abs(d.data[0]-3.8)<.01){
                                d.Pause(true);for(int j=0;j<3;j++)yield return null;
                                Grab(prefix+"3.8.png");
                                d.Dump(Path.Combine(dir,prefix+"3.8.depth"));
                                v.Select(4);v.Visibility(true,false);
                                for(int j=0;j<4;j++)yield return null;
                                Grab(prefix+"early-left.png");
                                v.Select(0);v.Visibility(true,true);d.Pause(false);
                            }
                            if(!edgeTest||frame%5==0)Grab(frame.ToString("D5")+".jpg");frame++;
                            if(edgeTest&&(Math.Abs(d.data[0]-38)<.01||Math.Abs(d.data[0]-75.4)<.01)){
                                d.Pause(true);
                                string phase=d.data[0]<50?"38":"75";
                                d.Dump(Path.Combine(dir,"edges"+phase+".depth"));
                                foreach(var close in new[]{(9,"landing"),(10,"steps"),(11,"finial"),(12,"tiles"),(13,"base"),(14,"sill")}){
                                    v.Select(close.Item1);v.Visibility(true,false);
                                    for(int j=0;j<5;j++)yield return null;
                                    Grab(phase+"-"+close.Item2+".png");
                                    if(phase=="38"){
                                        v.Visibility(false,false);for(int j=0;j<4;j++)yield return null;
                                        Grab("bare-"+close.Item2+".png");
                                    }
                                }
                                v.Select(0);v.Visibility(true,true);d.Pause(false);
                                if(phase=="38")d.turnWind=false;
                                Debug.Log("104 edge capture "+phase);
                            }
                            if(d.data[0]+.001>=marks[stage]){
                                d.Pause(true);for(int j=0;j<3;j++)yield return null;
                                if(marks[stage]==1||marks[stage]==8||marks[stage]==16||marks[stage]==48)
                                    d.Dump(Path.Combine(dir,prefix+marks[stage]+".depth"));
                                Grab(prefix+"t"+marks[stage]+".png");Debug.Log("104 dynamic capture "+prefix+marks[stage]);stage++;d.Pause(false);
                            }
                        }
                    }
                    d.Pause(true);
                    foreach(var shot in new[]{(0,"overview"),(4,"left"),(5,"right"),(6,"posts"),(7,"rail"),(8,"top"),(1,"section")}){
                        v.Select(shot.Item1);v.Visibility(true,false);
                        for(int j=0;j<5;j++)yield return null;
                        Grab(prefix+shot.Item2+".png");
                        if(shot.Item1==1)continue;
                        if(shot.Item1==4||shot.Item1==5||shot.Item1==6){
                            if(!d.TestPick(new Vector2(960,600)))Debug.LogWarning("104 pick missed "+shot.Item2);
                            for(int j=0;j<4;j++)yield return null;
                            Grab(prefix+shot.Item2+"-zoom.png");v.Select(shot.Item1);
                        }
                        v.Visibility(false,false);
                        for(int j=0;j<4;j++)yield return null;
                        Grab(prefix+shot.Item2+"-bare.png");
                    }
                    }
                }finally{
                    v.eye.targetTexture=null;rt.Release();Object.Destroy(rt);Object.Destroy(tex);
                    v.Select(0);v.Visibility(true,true);d.freeze=false;d.Weather(false);
                }
            }
            for(int j=0;j<8;j++)yield return null;
            game.Focus();game.maximized=true;game.Repaint();
            File.WriteAllText(Path.Combine(dir,"showing.txt"),DateTime.Now.ToString("O")+" "+SceneManager.GetActiveScene().path+" "+v.productionObjects+" "+SystemInfo.graphicsDeviceName+" "+SystemInfo.graphicsDeviceType+" "+Screen.width+"x"+Screen.height+" "+Application.unityVersion);
            Debug.Log("104 interactive drift ready");
            var times=new System.Collections.Generic.List<string>(500){"time_s,packet,displayFlakes"};
            double t0=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-t0<9){
                yield return null;
                times.Add(FormattableString.Invariant($"{Time.realtimeSinceStartupAsDouble-t0:F6},{d.packet},{d.DisplayCount}"));
            }
            File.WriteAllLines(Path.Combine(dir,"timing.csv"),times);
            Debug.Log("104 frame samples "+times.Count);
        }
    }
}