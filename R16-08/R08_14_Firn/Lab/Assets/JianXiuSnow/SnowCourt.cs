using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using System.Collections.Generic;
using System;
using System.Collections;
using System.IO;
using System.Globalization;

namespace JianXiu.Snow
{
    public sealed class SnowCourt : MonoBehaviour
    {
        public Camera eye;
        public SnowRegion region;
        public Light key;
        Vector3 focus;
        float yaw,tilt,distance;
        int view,mode=1;
        bool hud=true;
        string probe="";
        public bool Capturing{get;private set;}
        public void Preset(int index){
            view=index;probe="";if(index!=15)vectors=false;
            float lift=region&&region.Domain!=null?Mathf.Clamp((float)region.Domain.IncidentDepth-.085f,0,1.2f):0;
            switch(index){
                case 1: Aim(new Vector3(0,1.41f,.31f),-18,15,7.25f);break;
                case 2: Aim(new Vector3(0,.39f+lift,-.66f),4,18,2.08f+lift);break;
                case 3: Aim(new Vector3(-1.28f,1.23f+lift*.88f,.43f),-31,14,2.17f);break;
                case 4: Aim(new Vector3(1.3f,2.98f,.51f),29,14,1.75f);break;
                case 5: Aim(new Vector3(.38f,.55f,-.535f),-28,18,.72f);break;
                case 7:Aim(new Vector3(1.91f,.34f,.02f),-46,33,2.85f);break;
                case 8:Aim(new Vector3(.2f,.64f,-.73f),83,8,2.9f);break;
                case 9:Aim(new Vector3(-1.28f,.98f,.50f),-33,54,1.45f);break;
                case 10:Aim(new Vector3(2.09f,3.15f,.53f),-68,20,1.27f);break;
                case 11:Aim(new Vector3(-1.18f,1.02f+lift*.72f,.59f),-119,27,.95f);break;
                case 12:Aim(new Vector3(2.16f,3.096f,.38f),-56,6,.49f);break;
                case 13:Aim(new Vector3(2.16f,3.094f,.38f),-68,-3,.47f);break;
                case 14:Aim(new Vector3(-1.28f,1.095f,.53f),6,24,2.15f);break;
                case 15:Aim(new Vector3(-1.28f,1.79f,.53f),-41,54,1.51f);break;
                case 16:Aim(new Vector3(.65f,3.118f,.49f),-28,27,1.24f);break;
                default: Aim(new Vector3(0,.66f,-.25f),0,47,3.8f);break;
            }
        }
        void Aim(Vector3 target,float angle,float pitch,float d){
            focus=target;yaw=angle;tilt=pitch;distance=d;Place();
        }
        void Place(){
            var rot=Quaternion.Euler(tilt,yaw,0);
            eye.transform.SetPositionAndRotation(focus-rot*Vector3.forward*distance,rot);
        }
        void Prepare(int steps){
            region.Domain.Reset();
            for(int i=0;i<steps;i++)region.Domain.Step(.001,region.drift.x,region.drift.y,.1);
            region.Sync();probe="";
        }
        // Controlled shelter comparison in the sample only. Rebuild from empty stock.
        readonly List<BoxCollider> omitted=new List<BoxCollider>();
        void OpenSky(bool open){
            if(open==(omitted.Count>0))return;
            region.enabled=false;
            if(open){
                float ceiling=float.MinValue;
                foreach(var p in region.shafts)ceiling=Mathf.Max(ceiling,p.GetComponent<Renderer>().bounds.max.y);
                foreach(var c in region.blocks)if(c.enabled&&c.bounds.min.y>=ceiling-.0001f){
                    omitted.Add(c);c.enabled=false;c.GetComponent<Renderer>().enabled=false;
                }
            }else{
                foreach(var c in omitted){c.enabled=true;c.GetComponent<Renderer>().enabled=true;}
                omitted.Clear();
            }
            region.enabled=true;
        }
        void SetWind(int index){
            mode=index;region.drift=mode==0?Vector2.zero:new Vector2(mode==1||mode==4?.59f:-.59f,mode<3?.35f:-.35f);
        }
        readonly List<Mesh> displayMeshes=new List<Mesh>();
        void Daylight(){
            key.transform.rotation=Quaternion.Euler(31,-109,0);
            key.color=new Color(1,.975f,.939f);key.intensity=9000;
            var bounce=new GameObject("Diffuse snow bounce").AddComponent<Light>();
            bounce.type=LightType.Directional;bounce.gameObject.AddComponent<HDAdditionalLightData>();
            bounce.transform.rotation=Quaternion.Euler(12,22,0);
            bounce.intensity=1850;bounce.color=new Color(.89f,.944f,1);bounce.shadows=LightShadows.None;
            var volume=FindFirstObjectByType<Volume>();
            if(volume&&volume.profile.TryGet<GradientSky>(out var sky)){
                sky.exposure.Override(10.65f);
                sky.middle.Override(new Color(.46f,.62f,.81f));
                sky.bottom.Override(new Color(.25f,.33f,.44f));
            }
            // Keep project library textures unchanged. Lay out face UVs in metres along the grain.
            foreach(var box in region.blocks){
                var filter=box.GetComponent<MeshFilter>();var mesh=filter.mesh;displayMeshes.Add(mesh);
                var coords=mesh.uv;
                bool timber=box.GetComponent<MeshRenderer>().sharedMaterial.name.Contains("cedar");
                for(int i=0;i<coords.Length;i++){
                    var p=coords[i];coords[i]=timber?new Vector2(p.y*2.8f,p.x*.9f):p*3.1f;
                }
                mesh.uv=coords;mesh.RecalculateTangents();
            }
        }
        void OnDestroy(){foreach(var mesh in displayMeshes)Destroy(mesh);}
        void Start(){
            Daylight();region.metresPerSecond=.01f;
            var fx=new GameObject("Falling grains");fx.transform.position=Vector3.up*4.5f;
            fx.transform.SetParent(transform);fx.AddComponent<SnowTracers>().region=region;
            SetWind(1);Prepare(78);Preset(1);region.paused=true;
            Debug.Log($"SnowCourt ready · {Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} · {region.Domain.Sheets.Length} sheets {region.Triangles} tris");
        }
        bool vectors,demonstrating;
        int sweep;
        void NewRun(int direction){
            SetWind(direction);Prepare(0);region.Show(true);region.paused=false;
        }
        void Segment(Vector2 a,Vector2 b,float thickness){
            Vector2 d=b-a;var old=GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y-thickness*.5f,d.magnitude,thickness),Texture2D.whiteTexture);
            GUI.matrix=old;
        }
        // Read-only horizontal slice of the same field used by the grains and drift flux.
        void WindOverlay(){
            if(Event.current.type!=EventType.Repaint||region.shafts.Length==0)return;
            var post=region.shafts[0].GetComponent<Renderer>().bounds;
            var origin=post.center;origin.y=post.min.y+.46f*post.size.y;
            float radius=post.extents.x;
            Color save=GUI.color;
            for(int j=-6;j<=6;j++)for(int i=-11;i<=11;i++){
                Vector3 p=origin+new Vector3(i*.56f,0,j*.56f)*radius;
                Vector3 diff=p-origin;
                if(diff.sqrMagnitude<radius*radius*1.03f)continue;
                var ray=eye.transform.position-p;ray.y=0;
                if((diff+ray*Mathf.Clamp01(-Vector3.Dot(diff,ray)/Mathf.Max(.001f,ray.sqrMagnitude))).sqrMagnitude<radius*radius)continue;
                var air=region.LocalDrift(p);
                Vector3 a=eye.WorldToScreenPoint(p);
                if(a.z<.02f||a.x<4||a.x>Screen.width-4||a.y<8||a.y>Screen.height-8)continue;
                var delta=Vector2.ClampMagnitude(air,1.18f)*(.49f*radius);
                Vector3 b=eye.WorldToScreenPoint(p+new Vector3(delta.x,0,delta.y));
                Vector2 tail=new Vector2(a.x,Screen.height-a.y),tip=new Vector2(b.x,Screen.height-b.y);
                var f=tip-tail;if(f.sqrMagnitude<4)continue;
                var h=f.normalized*Mathf.Min(10,f.magnitude*.42f);var t=new Vector2(h.y,-h.x)*.55f;
                GUI.color=Vector2.Dot(air,region.drift)<0?new Color(1,.34f,.05f,1):new Color(.06f,.79f,1,.90f);
                Segment(tail,tip,2);Segment(tip,tip-h+t,2);Segment(tip,tip-h-t,2);
            }
            GUI.color=save;
        }
        void Update(){
            if(Capturing)return;
            if(demonstrating&&!region.paused&&region.Domain.IncidentDepth>=.22){
                sweep=(sweep+1)%4;
                NewRun(sweep==0?1:sweep==1?3:sweep==2?2:4);
            }
            var k=Keyboard.current;
            if(k!=null){
                if(k.rKey.wasPressedThisFrame||k.wKey.wasPressedThisFrame||k.cKey.wasPressedThisFrame||k.uKey.wasPressedThisFrame||k.gKey.wasPressedThisFrame||k.tKey.wasPressedThisFrame||k.qKey.wasPressedThisFrame||k.eKey.wasPressedThisFrame)demonstrating=false;
                if(k.dKey.wasPressedThisFrame){demonstrating=!demonstrating;if(demonstrating){sweep=0;NewRun(1);Preset(14);vectors=false;}}
                if(k.vKey.wasPressedThisFrame){vectors=!vectors;Preset(vectors?15:14);}
                if(k.fKey.wasPressedThisFrame){vectors=false;Preset(14);}
                if(k.yKey.wasPressedThisFrame&&omitted.Count==0){vectors=false;Preset(16);}
                if(k.qKey.wasPressedThisFrame||k.eKey.wasPressedThisFrame){SetWind(mode==0?1:1+(mode-1+(k.qKey.wasPressedThisFrame?1:3))%4);region.paused=false;}
                for(int i=0;i<9;i++)if(k[Key.Digit1+i].wasPressedThisFrame)Preset(i+1);
                if(k.digit0Key.wasPressedThisFrame)Preset(10);
                if(k.uKey.wasPressedThisFrame){
                    OpenSky(omitted.Count==0);SetWind(0);Prepare(440);Preset(11);region.paused=true;region.Show(true);
                }
                if(k.jKey.wasPressedThisFrame)Preset(11);
                if(k.kKey.wasPressedThisFrame&&omitted.Count==0)Preset(12);
                if(k.iKey.wasPressedThisFrame&&omitted.Count==0)Preset(13);
                if(k.gKey.wasPressedThisFrame){Prepare(440);region.Show(true);region.paused=true;}
                if(k.bKey.wasPressedThisFrame)region.Show(!region.Visible);
                if(k.hKey.wasPressedThisFrame)hud=!hud;
                if(k.spaceKey.wasPressedThisFrame)region.paused=!region.paused;
                if(k.rKey.wasPressedThisFrame){Prepare(0);region.paused=false;region.Show(true);}
                if(k.cKey.wasPressedThisFrame){SetWind(0);Prepare(78);region.paused=true;}
                if(k.wKey.wasPressedThisFrame){SetWind(mode==0?1:1+(mode+1)%4);region.paused=false;}
                if(k.tKey.wasPressedThisFrame){Prepare(78);region.paused=true;}
                if(k.lKey.wasPressedThisFrame)key.transform.rotation=Quaternion.Euler(23,key.transform.eulerAngles.y+63,0);
            }
            var m=Mouse.current;if(m==null)return;
            Vector2 motion=m.delta.ReadValue();
            if(m.leftButton.isPressed){yaw+=motion.x*.18f;tilt=Mathf.Clamp(tilt-motion.y*.18f,-65,86);}
            if(m.middleButton.isPressed)focus-=eye.transform.TransformDirection(new Vector3(motion.x,motion.y,0))*(distance*.0011f);
            distance=Mathf.Clamp(distance*Mathf.Exp(-Mathf.Clamp(m.scroll.ReadValue().y,-240,240)*.00155f),.18f,16);
            Place();
            if(m.rightButton.wasPressedThisFrame)Measure(eye.ScreenPointToRay(m.position.ReadValue()));
        }
        void Measure(Ray ray){
            probe="未命中承托面";
            if(!Physics.Raycast(ray,out RaycastHit hit,50))return;
            var p=hit.point;
            foreach(var layer in region.Domain.Sheets){
                var b=layer.Bed;
                double u=b.U(p.x,p.z),v=b.V(p.x,p.z);
                if(layer.Mantle){
                    if(p.y<b.Bottom||p.y>b.Top||Math.Abs(Math.Sqrt(Math.Pow(u-b.W*.5,2)+Math.Pow(v-b.D*.5,2))-b.W*.5)>.003)continue;
                    u=Math.Atan2(v-b.D*.5,u-b.W*.5)*b.W*.5;v=p.y-b.Bottom;
                }else if(Math.Abs(p.y-layer.SupportAt(p.x,p.z))>.002||!b.Inside(p.x,p.z))continue;
                probe=$"承托面采样 · {(layer.Mantle?"径向":"垂直")} {layer.Read(u,v)*1000:F1} mm";return;
            }
        }
        void OnGUI(){
            if(vectors)WindOverlay();
            if(!hud||Capturing)return;
            var prev=GUI.matrix;
            float s=Mathf.Clamp(Screen.width/1680f,.88f,1.6f);
            GUI.matrix=Matrix4x4.Scale(new Vector3(s,s,1));
            float h=Screen.height/s;
            GUI.Box(new Rect(18,17,533,85),"");
            GUI.Label(new Rect(31,23,514,24),$"积雪实验场    /    {new[]{"自由","全景","石阶","圆柱","横梁","雪粒","俯视","侧面","低角度","柱础","梁端","柱脚接触","梁角接触","梁角仰视","迎风堆雪","绕柱风场","横梁雪缘"}[view]}     ·     {new[]{"无风","吹向 +X +Z","吹向 −X +Z","吹向 −X −Z","吹向 +X −Z"}[mode]}     ·     {(region.paused?"已暂停":"降雪中")}");
            GUI.Label(new Rect(31,46,363,22),probe==""?"左键旋转      中键平移      滚轮缩放      右键测厚":probe);
            GUI.Label(new Rect(31,69,514,23),$"{(demonstrating?"四向演示 · 每轮从零开始":"连续累积")}    来雪 {region.Domain.IncidentDepth*1000:F0} mm    {(vectors?"橙色为局部回流":"W 反向   Q / E 转向")}");
            GUI.Box(new Rect(18,h-108,885,59),"");
            GUI.Label(new Rect(31,h-101,860,22),"F  迎风堆雪     Y  梁缘     V  绕流开关     D  四向演示     W  保留积雪反向     Q / E  转向");
            GUI.Label(new Rect(31,h-78,840,26),"J  柱脚接触     K  梁端接触     I  仰视梁底     U  无风对照（切换时重算 44 秒）     "+(omitted.Count==0?"有梁":"露天"));
            GUI.Box(new Rect(18,h-53,885,36),"");
            GUI.Label(new Rect(31,h-47,874,25),"0–9  视角    G  厚雪     B  裸模     R  从零降雪     空格  暂停     C  无风对照     W  换风     T  标准雪厚     L  换光     H  隐藏");
            GUI.matrix=prev;
        }
#if UNITY_EDITOR
        public IEnumerator Review(string dir){
            Capturing=true;
            try{
                for(int i=0;i<45;i++)yield return null;
                while(UnityEditor.ShaderUtil.anythingCompiling)yield return null;
                for(int i=0;i<20;i++)yield return null;
                foreach(int stage in new[]{1,5,2,6,3,0,4}){
                    OpenSky(stage==4);
                    SetWind(stage==0||stage==4?0:stage==2?2:stage==5?3:stage==6?4:1);Prepare(stage==3?78:440);
                    for(int j=0;j<3;j++)yield return null;
                    region.Inspect(Path.Combine(dir,"physical-"+stage+".csv"));
                    foreach(int cam in stage==4?new[]{11}:new[]{14,16,11,12,13}){
                        Preset(cam);
                        for(int j=0;j<5;j++)yield return null;
                        yield return new WaitForEndOfFrame();
                        var pic=ScreenCapture.CaptureScreenshotAsTexture();
                        File.WriteAllBytes(Path.Combine(dir,"inspect-"+stage+"-"+cam+".png"),pic.EncodeToPNG());Destroy(pic);
                    }
                }
                OpenSky(false);
                SetWind(1);Prepare(140);vectors=true;Preset(15);
                for(int j=0;j<5;j++)yield return null;
                yield return new WaitForEndOfFrame();
                var map=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir,"air.png"),map.EncodeToPNG());Destroy(map);
                vectors=false;Preset(14);
                if(File.Exists(Path.Combine(dir,"probe.flag"))){Debug.Log("SnowCourt contact probe complete");yield break;}
                SetWind(1);Prepare(78);
                foreach(int index in new[]{1,2,3,4,5,6,7,8,9}){
                    Preset(index==7?2:index==8?1:index==9?3:index);
                    if(index==7){SetWind(0);Prepare(78);}
                    if(index==8)region.Show(false);
                    if(index==9){region.Show(true);SetWind(2);Prepare(78);}
                    for(int i=0;i<6;i++)yield return null;
                    yield return new WaitForEndOfFrame();
                    var tex=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,"view-"+index+".png"),tex.EncodeToPNG());
                    Destroy(tex);
                }
                SetWind(1);Prepare(25);
                foreach(int v in new[]{7,10,9,8,1,2,7,3,4,10}){
                    if(v==9){Prepare(440);}
                    Preset(v);
                    for(int j=0;j<5;j++)yield return null;
                    yield return new WaitForEndOfFrame();
                    var shot=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,(region.Domain.Input<2?"thin-":"deep-")+v+".png"),shot.EncodeToPNG());Destroy(shot);
                }
                region.Audit(Path.Combine(dir,"contacts-440.csv"));
                for(int i=440;i<1000;i++){
                    region.Domain.Step(.001,region.drift.x,region.drift.y,.1);
                    if(i%32==0)yield return null;
                }
                region.Sync();
                foreach(int v in new[]{7,8,9,1}){
                    Preset(v);
                    if(v==8)Aim(new Vector3(0,1.19f,-.68f),78,11,3.65f);
                    if(v==9)Aim(new Vector3(-1.28f,1.49f,.53f),-33,42,2.0f);
                    for(int j=0;j<5;j++)yield return null;
                    yield return new WaitForEndOfFrame();
                    var shot=ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(Path.Combine(dir,"long-"+v+".png"),shot.EncodeToPNG());Destroy(shot);
                }
                region.Audit(Path.Combine(dir,"contacts-1000.csv"));
                SetWind(1);Preset(1);Prepare(0);region.paused=false;
                for(int k=0;k<30;k++)yield return null;
                var interval=new double[240];double previous=Time.realtimeSinceStartupAsDouble;
                for(int k=0;k<interval.Length;k++){
                    yield return null;
                    double t=Time.realtimeSinceStartupAsDouble;interval[k]=(t-previous)*1000;previous=t;
                    yaw+=.093f;Place();
                }
                File.WriteAllLines(Path.Combine(dir,"orbit-ms.txt"),System.Array.ConvertAll(interval,x=>x.ToString("F4",CultureInfo.InvariantCulture)));
                Preset(1);Prepare(0);
                if(File.Exists(Path.Combine(dir,"record.flag"))){
                    string film=Path.Combine(dir,"frames");Directory.CreateDirectory(film);
                    int saved=Time.captureFramerate;
                    try{
                        Time.captureFramerate=24;region.metresPerSecond=.024f;
                        for(int shot=0;shot<4;shot++){
                            NewRun(shot==1?3:1);
                            vectors=shot==3;
                            Preset(shot==2?16:shot==3?15:14);
                            // Establish airborne grains before measuring a fresh accumulation.
                            for(int warm=0;warm<75;warm++)yield return null;
                            Prepare(0);
                            for(int k=0;k<192;k++){
                                if(shot>=2&&k==96)SetWind(3);
                                yield return new WaitForEndOfFrame();
                                var frame=ScreenCapture.CaptureScreenshotAsTexture();
                                File.WriteAllBytes(Path.Combine(film,(shot*192+k).ToString("D4")+".jpg"),frame.EncodeToJPG(96));
                                Destroy(frame);
                            }
                        }
                    }finally{Time.captureFramerate=saved;region.metresPerSecond=.01f;}
                }
                sweep=0;demonstrating=true;NewRun(1);Preset(14);
                var domain=region.Domain;
                Debug.Log($"SnowCourt review saved {dir} balance {domain.Input-domain.Volume-domain.Exported:E4}");
            }finally{OpenSky(false);Capturing=false;region.Show(true);vectors=false;region.paused=!demonstrating;}
        }
#endif
    }
}
