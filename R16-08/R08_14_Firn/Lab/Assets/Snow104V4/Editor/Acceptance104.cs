using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Unity.Profiling;
using static JianXiu.Snow104.Snapshot104;

namespace JianXiu.Snow104.Editor
{
    [InitializeOnLoad]
    public static class Acceptance104
    {
        const string Root="Assets/Snow104V4/", Scene=Root+"104 藏经阁风雪验收.unity", Job="Snow104.Output";
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static Acceptance104(){
            EditorApplication.playModeStateChanged+=s=>{
                if(s!=PlayModeStateChange.EnteredPlayMode)return;
                var dir=SessionState.GetString(Job,"");if(string.IsNullOrEmpty(dir))return;
                SessionState.EraseString(Job);
                void Begin(){
                    EditorApplication.update-=Begin;
                    try{
                        var view=UnityEngine.Object.FindFirstObjectByType<Inspection104>();
                        view.StartCoroutine(Guard(Capture(view,dir)));
                    }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(3);}
                }
                EditorApplication.update+=Begin;
            };
        }
        static IEnumerator Guard(IEnumerator routine){
            while(true){
                try{if(!routine.MoveNext())break;}
                catch(Exception e){Debug.LogException(e);EditorApplication.Exit(4);yield break;}
                yield return routine.Current;
            }
            EditorApplication.Exit(0);
        }
        public static void Bake(){
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var v=new GameObject("104 · 120 s · B snow / P air / 1–6 views").AddComponent<Inspection104>();
            v.snapshot=AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"Frame120.bytes");
            v.lit=Shader.Find("HDRP/Lit");
            var camera=new GameObject("Inspection camera"){tag="MainCamera"};
            v.eye=camera.AddComponent<Camera>();
            camera.AddComponent<HDAdditionalCameraData>().antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
            v.Select(0);
            var key=new GameObject("Winter sun").AddComponent<Light>();
            key.type=LightType.Directional;key.gameObject.AddComponent<HDAdditionalLightData>().angularDiameter=2;
            key.shadows=LightShadows.Soft;key.intensity=9400;key.transform.rotation=Quaternion.Euler(37,-33,0);
            var sky=new GameObject("Fixed exposure · EV11").AddComponent<Volume>();sky.isGlobal=true;
            sky.sharedProfile=AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/TianJianSnowLabV03/Scenes/Neutral daylight.asset");
            if(!sky.sharedProfile||!v.snapshot||!v.lit)throw new InvalidOperationException("Missing 104 dependency");
            if(!EditorSceneManager.SaveScene(scene,Scene))throw new IOException(Scene);
        }
        public static void Run(){
            var args=Environment.GetCommandLineArgs();int n=Array.IndexOf(args,"-snowOutput");
            if(n<0||!Application.isBatchMode)throw new InvalidOperationException("Batch only, supply -snowOutput");
            string dir=args[n+1];Directory.CreateDirectory(dir);
            if(!File.Exists(Scene))Bake();
            EditorSceneManager.OpenScene(Scene);
            SessionState.SetString(Job,dir);
            EditorApplication.EnterPlaymode();
        }
        internal static void Readback(Inspection104 v,string dir,IEnumerable<string> points=null){
            var f=v.frame;var rows=new List<object>();var buffer=new Layer[48];
            using var stream=points==null?new StreamWriter(Path.Combine(dir,"unity-probes.tsv")):null;
            int count=0;
            foreach(string text in points??File.ReadLines(Path.Combine(dir,"XY.tsv"))){
                string[] p=text.Split('\t');double x=double.Parse(p[1],Inv),y=double.Parse(p[2],Inv);
                var xy=Source(v.transform.InverseTransformPoint(v.transform.TransformPoint(World(x,y,0))));
                // Dedicated source probes keep double XY to avoid switching the side of a grid seam.
                bool reference=p[0]!="probe";if(reference){x=xy.x;y=xy.y;}
                int n=f.Column(x,y,ref buffer);var layers=reference?new List<object>():null;
                double Z(double z)=>Source(v.transform.InverseTransformPoint(v.transform.TransformPoint(World(x,y,z)))).z;
                for(int k=0;k<n;k++){
                    var a=buffer[k];double support=Z(a.z),surface=Z(a.Surface(f,x,y,a.z));
                    if(reference)layers.Add(new{layerId=a.id,solidBottomM=Z(a.bottom),supportZM=support,surfaceZM=surface,verticalDepthM=surface-support});
                    else if(a.holder&&a.z>=5.5&&a.z<=16.8)
                        stream.WriteLine(FormattableString.Invariant($"{count}\t{k}\t{a.id}\t{support:R}\t{surface:R}"));
                }
                if(reference)rows.Add(new{name=p[0],x,y,layers});else count++;
            }
            var bounds=new Bounds(World(f.position[0],f.position[1],f.position[2]),Vector3.zero);
            for(int i=3;i<f.position.Length;i+=3)bounds.Encapsulate(World(f.position[i],f.position[i+1],f.position[i+2]));
            if(v.abbGeometry)bounds=v.productionBounds;
            float[] XYZ(Vector3 p)=>new[]{p.x,p.z,p.y};
            var result=new{f.geometry,timeSeconds=f.time,coordinateSystem=new{units="m",up="+Z",sourceBlenderOrigin=f.origin,sourceWorldXYZ="localXYZ + sourceBlenderOrigin"},
                modelLocalBoundsM=new[]{XYZ(bounds.min),XYZ(bounds.max)},columns=rows};
            File.WriteAllText(Path.Combine(dir,"engine-columns.json"),JsonConvert.SerializeObject(result,Formatting.Indented));
            Debug.Log($"Read back {rows.Count} columns and {count} additional sites.");
        }
        internal static IEnumerator Capture(Inspection104 v,string dir){
            if(!v||v.frame==null||v.wetPatches==0||SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Direct3D11)throw new Exception("No 104 DX11 snapshot");
            Readback(v,dir);
            var rt=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            rt.Create();v.eye.targetTexture=rt;
            var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            int[] modes={0,0,0,1,2,3,4,5,4,5};
            string[] files={"overview","bare","parcels","section","left","right","left-3d","right-3d","left-bare","right-bare"};
            var data=new List<object>();
            using var main=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread",1);
            using var render=ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Render Thread",1);
            var times=new FrameTiming[1];
            for(int t=0;t<modes.Length;t++){
                v.Select(modes[t]);v.Visibility(t!=1&&t<8,t==2);
                if(v.snow.gameObject.activeSelf!=(v.covered&&!v.eye.orthographic)||v.air.gameObject.activeSelf!=(t==2)||
                    v.slice.gameObject.activeSelf!=v.eye.orthographic)throw new Exception("Visibility state mismatch");
                for(int k=0;k<(t==0?30:6);k++)yield return null;
                if(t==0){
                    for(int k=0;k<48;k++){
                        FrameTimingManager.CaptureFrameTimings();yield return null;
                        bool valid=FrameTimingManager.GetLatestTimings(1,times)>0;
                        data.Add(new{mainMs=main.Valid?main.LastValue/1e6:0,renderMs=render.Valid?render.LastValue/1e6:0,
                            cpuMs=valid?times[0].cpuFrameTime:0,gpuMs=valid?times[0].gpuFrameTime:0,wallMs=Time.unscaledDeltaTime*1000});
                    }
                }
                var prev=RenderTexture.active;RenderTexture.active=rt;
                tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply(false);RenderTexture.active=prev;
                File.WriteAllBytes(Path.Combine(dir,files[t]+".png"),tex.EncodeToPNG());
                Debug.Log("104 captured "+files[t]);
            }
            var stats=new{version=Application.unityVersion,device=SystemInfo.graphicsDeviceName,cpu=SystemInfo.processorType,
                api=SystemInfo.graphicsDeviceType.ToString(),gpuMB=SystemInfo.graphicsMemorySize,width=rt.width,height=rt.height,
                pipeline=GraphicsSettings.currentRenderPipeline.name,quality=QualitySettings.names[QualitySettings.GetQualityLevel()],
                v.decodeMs,v.buildMs,v.wetPatches,v.triangles,parcels=v.frame.parcels.Length,samples=data};
            File.WriteAllText(Path.Combine(dir,"playmode.json"),JsonConvert.SerializeObject(stats,Formatting.Indented));
            v.eye.targetTexture=null;rt.Release();UnityEngine.Object.Destroy(rt);UnityEngine.Object.Destroy(tex);
        }
    }
}