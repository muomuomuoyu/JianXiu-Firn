using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace JianXiu.Snow.Editor
{
    [InitializeOnLoad]
    public static class SnowCourtBuilder
    {
        const string Root="Assets/JianXiuSnow/",ScenePath=Root+"积雪实验场 · 石阶圆柱横梁.unity",Token="JianXiu.Snow.Review";
        const string Lab="Assets/TianJianBlizzardV02/Lab/Assets/";
        static SnowCourtBuilder(){
            EditorApplication.playModeStateChanged+=s=>{
                if(s!=PlayModeStateChange.EnteredPlayMode)return;
                string dir=SessionState.GetString(Token,"");
                if(dir.Length==0)return;
                SessionState.EraseString(Token);
                EditorApplication.delayCall+=()=>{
                    var room=UnityEngine.Object.FindFirstObjectByType<SnowCourt>();
                    if(!room)return;
                    var game=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
                    game.Focus();game.maximized=true;game.Repaint();
                    if(Directory.Exists(dir))room.StartCoroutine(room.Review(dir));
                };
            };
        }
        [MenuItem("JianXiu/Snow/打开通用积雪实验场")]
        public static void Show(){
            if(EditorApplication.isPlaying||Enumerable.Range(0,SceneManager.sceneCount).Any(i=>SceneManager.GetSceneAt(i).isDirty))
                throw new InvalidOperationException("Save edited scenes before opening the snow court.");
            if(!File.Exists(ScenePath))Create();else EditorSceneManager.OpenScene(ScenePath);
            var args=Environment.GetCommandLineArgs();int j=Array.IndexOf(args,"-courtReview");
            SessionState.SetString(Token,j>=0&&j+1<args.Length?args[j+1]:"-");
            EditorApplication.EnterPlaymode();
        }
        // Bevel only display geometry. Colliders retain exact dimensions for aperture measurements.
        static Mesh Block(Vector3 size,float bevel){
            var p=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var tri=new List<int>();
            Vector3 half=size*.5f,inner=half-Vector3.one*bevel;
            foreach(var normal in new[]{Vector3.up,Vector3.down,Vector3.right,Vector3.left,Vector3.forward,Vector3.back}){
                var x=Mathf.Abs(normal.x)>.5f?Vector3.forward:Vector3.right;
                var y=Vector3.Cross(normal,x);
                float a=Mathf.Abs(Vector3.Dot(half,x)),b=Mathf.Abs(Vector3.Dot(half,y));
                int first=p.Count;
                foreach(float v in new[]{-b,-b+bevel*.5f,-b+bevel,b-bevel,b-bevel*.5f,b})
                foreach(float u in new[]{-a,-a+bevel*.5f,-a+bevel,a-bevel,a-bevel*.5f,a}){
                    var q=Vector3.Scale(normal,half)+u*x+v*y;
                    var center=Vector3.Max(-inner,Vector3.Min(inner,q));
                    var direction=(q-center).normalized;
                    p.Add(center+bevel*direction);n.Add(direction);uv.Add(new Vector2(u,v)*.69f);
                }
                for(int j=0;j<5;j++)for(int i=0;i<5;i++){
                    int k=first+j*6+i;tri.AddRange(new[]{k,k+1,k+6,k+6,k+1,k+7});
                }
            }
            var mesh=new Mesh();mesh.SetVertices(p);mesh.SetNormals(n);mesh.SetUVs(0,uv);mesh.SetTriangles(tri,0);mesh.RecalculateTangents();return mesh;
        }
        static Mesh Post(float radius,float height){
            const int pieces=128;
            var p=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var tri=new List<int>();
            for(int j=0;j<2;j++)for(int i=0;i<=pieces;i++){
                float a=i*2*Mathf.PI/pieces;var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                p.Add(radial*radius+Vector3.up*(height*j));n.Add(radial);uv.Add(new Vector2(a*radius,j*height)*.75f);
                if(j==0&&i<pieces){int b=i+pieces+1;tri.AddRange(new[]{i,b,i+1,i+1,b,b+1});}
            }
            for(int j=0;j<2;j++){
                int center=p.Count;
                for(int i=-1;i<=pieces;i++){
                    float a=i*2*Mathf.PI/pieces;
                    var q=i<0?Vector3.zero:new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*radius;
                    p.Add(q+Vector3.up*(height*j));n.Add(j==0?Vector3.down:Vector3.up);uv.Add(new Vector2(q.x,q.z));
                    if(i>0)tri.AddRange(j==0?new[]{center,center+i,center+i+1}:new[]{center,center+i+1,center+i});
                }
            }
            var mesh=new Mesh();mesh.SetVertices(p);mesh.SetNormals(n);mesh.SetUVs(0,uv);mesh.SetTriangles(tri,0);mesh.RecalculateTangents();return mesh;
        }
        static void Create(){
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var court=new GameObject("积雪标准样本").AddComponent<SnowCourt>();
            var region=new GameObject("Static bearing geometry").AddComponent<SnowRegion>();
            court.region=region;region.meshSpacing=.008f;region.stockSpacing=.04f;
            var boxes=new List<BoxCollider>();var posts=new List<MeshFilter>();
            var stone=AssetDatabase.LoadAssetAtPath<Material>(Lab+"Carved granite.mat");
            var wood=AssetDatabase.LoadAssetAtPath<Material>(Lab+"Weathered cedar.mat");
            var lacquer=new Material(wood){name="朱漆木构"};
            lacquer.SetColor("_BaseColor",new Color(.72f,.22f,.135f));lacquer.SetFloat("_Smoothness",.39f);
            HDMaterial.ValidateMaterial(lacquer);
            const string path=Root+"Court geometry.asset";
            if(File.Exists(path))throw new IOException("Existing sample geometry asset. Keep it intact.");
            AssetDatabase.CreateAsset(lacquer,path);
            MeshFilter Piece(string label,Vector3 at,Mesh mesh,Material mat){
                mesh.name=label;AssetDatabase.AddObjectToAsset(mesh,path);
                var go=new GameObject(label);go.transform.SetParent(region.transform);go.transform.position=at;
                var f=go.AddComponent<MeshFilter>();f.sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;return f;
            }
            void Bar(string label,Vector3 at,Vector3 size,Material mat,float radius=.006f){
                var f=Piece(label,at,Block(size,radius),mat);
                var box=f.gameObject.AddComponent<BoxCollider>();box.size=size;boxes.Add(box);
            }
            Bar("基底",new Vector3(0,-.1f,.15f),new Vector3(7.4f,.2f,5.6f),stone);
            for(int j=0;j<4;j++){
                float height=.164f*(j+1);
                foreach(int side in new[]{-1,1})
                    Bar("拼石 "+(j+1)+" · "+side,new Vector3(side*.95075f,height*.5f,-1.14f+.36f*j),new Vector3(1.8985f,height,.36f),stone,.003f);
            }
            Bar("平台",new Vector3(0,.328f,.93f),new Vector3(3.8f,.656f,1.62f),stone);
            foreach(int sign in new[]{-1,1}){
                float x=sign*1.28f;
                Bar("柱础",new Vector3(x,.722f,.53f),new Vector3(.61f,.132f,.61f),stone,.014f);
                Bar("压顶石",new Vector3(x,.826f,.53f),new Vector3(.496f,.076f,.496f),stone,.012f);
                var f=Piece("圆柱",new Vector3(x,.864f,.53f),Post(.16f,1.836f),lacquer);
                var c=f.gameObject.AddComponent<MeshCollider>();c.sharedMesh=f.sharedMesh;posts.Add(f);
                Bar("柱头",new Vector3(x,2.765f,.53f),new Vector3(.48f,.13f,.49f),wood);
            }
            Bar("通长横梁",new Vector3(0,2.96f,.53f),new Vector3(4.42f,.26f,.37f),wood,.009f);
            region.blocks=boxes.ToArray();region.shafts=posts.ToArray();
            var camera=new GameObject("样本观察").AddComponent<Camera>();camera.tag="MainCamera";camera.nearClipPlane=.014f;camera.farClipPlane=80;camera.fieldOfView=35;
            var hd=camera.gameObject.AddComponent<HDAdditionalCameraData>();hd.antialiasing=HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
            court.eye=camera;court.Preset(1);
            var key=new GameObject("冬日斜光").AddComponent<Light>();key.type=LightType.Directional;
            var data=key.gameObject.AddComponent<HDAdditionalLightData>();data.angularDiameter=3;
            key.shadows=LightShadows.Soft;key.intensity=8700;key.color=new Color(1,.918f,.824f);
            key.transform.rotation=Quaternion.Euler(27,-51,0);court.key=key;
            var volume=new GameObject("固定曝光 · 无雾").AddComponent<Volume>();volume.isGlobal=true;
            volume.sharedProfile=AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/TianJianSnowLabV03/Scenes/Neutral daylight.asset");
            if(!volume.sharedProfile||!wood||!stone)throw new InvalidOperationException("Missing daylight/materials");
            AssetDatabase.SaveAssetIfDirty(lacquer);
            if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException(ScenePath);
        }
    }
}
