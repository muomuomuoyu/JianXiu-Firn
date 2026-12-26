using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.InputSystem;

namespace TianJian.SnowLabV3
{
    public enum Sample { Field, Pine, Roof, Stairs, Storm }
    public sealed class SpecimenRoom : MonoBehaviour
    {
        public Sample sample;
        public Material granite,cedar,tile;
        public Camera view;
        public bool Automated {get;set;}
        public SnowPatch Ground {get;private set;}
        public SnowArchitecture Architecture {get;private set;}
        public BranchSpecimen Pine {get;private set;}
        public BranchSpecimen Bush {get;private set;}
        public StormSpecimen Weather {get;private set;}
        public GaitSpecimen Gait {get;private set;}
        public SnowPatch[] Strips {get;private set;}
        public int StairHits {get;private set;}
        public float LastTime {get;private set;}
        public int Mode {get;private set;}=2;
        GameObject bench;
        GaitRig stairRig;
        readonly Vector3[] stairFeet=new Vector3[2];
        readonly Quaternion[] stairRotation=new Quaternion[2];
        TreeContactWitness witness;
        Vector3 pineTarget,oldPrint;
        int depthStage=-1,stepIndex=-1;
        float playback;
        bool batch=true,paused,freeLook,showKeys;
        float yaw,pitch=26,inspectDistance=2;
        Vector3 orbitTarget;
        void Start(){
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            ResetSample(sample,true);
        }
        public void ResetSample(Sample kind,bool optimized)
        {
            if(stairRig!=null){stairRig.Dispose();stairRig=null;}
            if(bench){bench.SetActive(false);Destroy(bench);}
            bench=new GameObject("Specimen "+kind);
            sample=kind;batch=optimized;playback=0;LastTime=-.001f;stepIndex=-1;depthStage=-1;StairHits=0;
            var sunObject=GameObject.Find("Broad winter sun");
            if(sunObject&&sunObject.TryGetComponent<Light>(out var sun))sun.intensity=kind==Sample.Storm?5800:9800;
            Gait=null;Pine=null;Bush=null;Architecture=null;Weather=null;Ground=null;Strips=null;witness=null;oldPrint=Vector3.zero;
            if(kind!=Sample.Storm)Block("Neutral measurement floor",new Vector3(0,-.055f,0),new Vector3(22,.10f,22),granite);
            if(kind==Sample.Field){
                Ground=Patch("5 × 5 metres",Vector3.zero,5,5,.22f,321);
                Gait=Node("Articulated test boots",Vector3.zero).AddComponent<GaitSpecimen>();Gait.Configure(Ground);
                Strips=new SnowPatch[3];
                for(int i=0;i<3;i++)Strips[i]=Patch("Depth witness "+i,new Vector3(-1.1f+i*1.1f,0,3.0f),.97f,.76f,new[]{.035f,.12f,.25f}[i],73);
                foreach(var strip in Strips){var p=strip.transform.position;strip.Stamp(new Vector3(p.x,strip.Height(p),p.z),Vector3.forward,true,.78f,0);}
                var states=new[]{"loose","packed","wind","ice"};
                for(int i=0;i<states.Length;i++){
                    var witness=Patch("Optical witness · "+states[i],new Vector3((i-1.5f)*.61f,0,4.27f),.59f,.61f,.085f,49);
                    witness.GetComponent<MeshRenderer>().sharedMaterial=SnowLook.Material(states[i]);
                }
            }else if(kind==Sample.Pine){
                Ground=Patch("Snow under branches",Vector3.zero,5.4f,5.4f,.078f,193);
                Pine=Tree("Laden pine",Vector3.zero,false);Bush=Tree("Trail shrub",new Vector3(2.07f,.015f,-1.34f),true);
                pineTarget=Pine.ContactPoint;
                witness=Node("Contact witness",Vector3.zero).AddComponent<TreeContactWitness>();
                witness.Configure(Pine,Bush,p=>Ground.Height(p));
            }else if(kind==Sample.Roof||kind==Sample.Stairs){
                Architecture=Node("Removable snow receiver",Vector3.zero).AddComponent<SnowArchitecture>();
                Architecture.tile=tile;Architecture.timber=cedar;Architecture.granite=granite;
                if(kind==Sample.Roof)Architecture.Roof(optimized);
                else {Architecture.Steps(.148f);foreach(var tread in Architecture.stairs)tread.BatchUploads=batch;stairRig=new GaitRig(Node("Stair test walker",Vector3.zero).transform);}
            }else{
                Weather=Node("Storm and discharge rig",Vector3.zero).AddComponent<StormSpecimen>();
                Weather.Configure(view);Weather.SetForce(.88f);
            }
        }
        BranchSpecimen Tree(string name,Vector3 p,bool bush){
            var tree=Node(name,p).AddComponent<BranchSpecimen>();tree.BatchFoliage=batch;tree.snowMaterial=SnowLook.Material("tree");tree.Configure(bush);
            tree.GroundHeight=p=>Ground?Ground.Height(p):0f;
            tree.Deposit=(where,volume)=>{if(Ground)Ground.Deposit(where,volume*125f);};return tree;
        }
        SnowPatch Patch(string name,Vector3 p,float w,float l,float d,int r){
            var patch=Node(name,p).AddComponent<SnowPatch>();patch.BatchUploads=batch;patch.Configure(w,l,d,r);return patch;
        }
        public void PrepareRender(){
            if(Ground)Ground.Flush();
            if(Architecture&&Architecture.stairs!=null)foreach(var step in Architecture.stairs)step.Flush();
        }
        GameObject Node(string name,Vector3 p){var o=new GameObject(name);o.transform.SetParent(bench.transform,false);o.transform.position=p;return o;}
        GameObject Block(string name,Vector3 p,Vector3 scale,Material material,PrimitiveType shape=PrimitiveType.Cube){
            var o=GameObject.CreatePrimitive(shape);o.name=name;o.transform.SetParent(bench.transform,false);o.transform.position=p;o.transform.localScale=scale;
            if(material)o.GetComponent<Renderer>().sharedMaterial=material;return o;
        }
        public static float Duration(Sample s,int mode){
            if(mode==3)return 10;
            if(s==Sample.Pine && mode==2)return 23;
            if(s==Sample.Field && mode==2)return 15;
            if(s==Sample.Storm)return mode==2?10:6;
            return mode==2?9:6;
        }
        static float Ease(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        public void Aim(Vector3 eye,Vector3 target,float fov){
            view.transform.position=eye;view.transform.LookAt(target);view.fieldOfView=fov;
        }
        public void Frame(int mode,float t){
            Mode=mode;float last=LastTime,dt=Mathf.Max(0,t-last);LastTime=t;
            if(sample==Sample.Field){
                if(mode==3){
                    if(t<5){var eye=new Vector3(-1.91f+2.35f*Ease(0,5,t),.83f,1.95f);
                        Aim(eye,new Vector3(eye.x+.60f,.135f,3.02f),48);}
                    else {float x=Mathf.Lerp(-.92f,.92f,Ease(5,10,t));
                        Aim(new Vector3(x-.26f,.58f,3.73f),new Vector3(x,.08f,4.27f),46);}
                    return;
                }
                Gait.Seek(t);
                var p=Gait.Focus;
                if(mode==0){
                    if(t>1.12f&&t<1.6f)oldPrint=Gait.LastContact;
                    var target=t<3.35f?Gait.LeftSole:oldPrint;
                    target.y=Ground.Height(target)+.017f;
                    Vector3 orbit=t<3.35f?new Vector3(.65f,.43f,-.67f):new Vector3(.38f,.76f,-.48f);
                    Aim(target+orbit,target+Vector3.up*.015f,48);
                }else if(mode==1)Aim(new Vector3(2.9f,1.47f,-3.45f),new Vector3(-.25f,.31f,.01f),52);
                else Aim(p+new Vector3(1.34f,.78f,-1.42f),p+Vector3.up*.14f,51);
            }else if(sample==Sample.Pine){
                witness.Sample(t,last,dt);
                Vector3 p=pineTarget;
                if(mode==0)Aim(p+new Vector3(.64f,.49f,-1.32f),p+new Vector3(-.13f,-.04f,0),45);
                else if(mode==1)Aim(new Vector3(3.75f,1.66f,-5.7f),new Vector3(.18f,1.82f,0),48);
                else if(t>14.1f&&t<16.2f){var b=Bush.ContactPoint;Aim(b+new Vector3(.70f,.40f,-1.39f),b,48);}
                else if(t>10.9f&&t<13.9f)Aim(new Vector3(2.7f,1.32f,-3.45f),new Vector3(.33f,1.37f,0),51);
                else Aim(p+new Vector3(.88f,.40f,-1.72f),p+new Vector3(-.19f,-.08f,0),48);
            }else if(sample==Sample.Roof){
                int tier=Mathf.Min(2,(int)(3*t/Duration(sample,mode)));
                if(tier!=depthStage){depthStage=tier;Architecture.SetDepth(new[]{.028f,.105f,.242f}[tier]);}
                if(mode==0)Aim(new Vector3(.76f,1.78f,2.14f),new Vector3(.14f,1.44f,.56f),43);
                else if(mode==1)Aim(new Vector3(3.28f,2.4f,4.59f),new Vector3(0,1.65f,.04f),48);
                else {float u=t/Duration(sample,mode);Aim(new Vector3(1.38f-.95f*u,2.02f,2.87f),new Vector3(-.17f,1.56f,.29f),49);}
            }else if(sample==Sample.Stairs){
                int index=Mathf.Min(5,(int)(6*t/Duration(sample,mode)));
                var patch=Architecture.stairs[index];float z=patch.transform.position.z;
                float x=(index%2==0?-.19f:.20f),phase=Mathf.Repeat(6*t/Duration(sample,mode),1);
                var p=new Vector3(x,0,z);p.y=patch.Height(p);var h=p.y;
                int active=index%2;var rear=Architecture.stairs[Mathf.Max(0,index-1)];
                var support=new Vector3(-x,0,rear.transform.position.z);support.y=rear.Height(support);
                if(index==0){support.z-=.36f;support.y=.002f;}
                var start=new Vector3(x,Mathf.Max(0,h-.34f),z-.98f);
                if(phase>.53f&&stepIndex!=index){patch.Stamp(p,Vector3.forward,active==0,.88f,0);stepIndex=index;StairHits++;}
                float swing=Ease(0,.52f,phase);
                stairFeet[active]=Vector3.Lerp(start,new Vector3(x,patch.Height(p),z),swing)+Vector3.up*(.15f*Mathf.Sin(swing*Mathf.PI));
                stairFeet[1-active]=support;
                stairRotation[active]=Quaternion.Euler(8*Mathf.Sin(swing*Mathf.PI*2),active==0?-5:5,0);
                stairRotation[1-active]=Quaternion.Euler(0,active==0?5:-5,0);
                var centre=Vector3.Lerp(support,stairFeet[active],.32f+.36f*Ease(.45f,.99f,phase));
                stairRig.Place(centre,Vector3.forward,stairFeet,stairRotation,.09f,0,t*3,0,centre+Vector3.forward*.6f);
                if(mode==0)Aim(p+new Vector3(.46f,.34f,-.67f),new Vector3(x,h,z),48);
                else if(mode==1)Aim(new Vector3(2.72f,1.42f,-3.56f),new Vector3(0,.54f,0),49);
                else Aim(p+new Vector3(1.38f,.63f,-1.56f),p,49);
            }else{
                if(t>=1.45f&&last<1.45f)Weather.Flash(false);
                if(mode==2&&t>=6.15f&&last<6.15f)Weather.Flash(true);
                if(mode==0)Aim(new Vector3(-2.8f,1,-5),new Vector3(1.5f,.55f,3.8f),48);
                else Aim(new Vector3(4.8f-(mode==2?t*.12f:0),2.1f,-8.6f),new Vector3(0,2.9f,10),56);
            }
        }
        void Update(){
            if(Automated || !bench)return;
            var k=Keyboard.current;
            if(k!=null){if(k.digit1Key.wasPressedThisFrame){Mode=0;Replay();}if(k.digit2Key.wasPressedThisFrame){Mode=1;Replay();}
                if(k.digit3Key.wasPressedThisFrame){Mode=2;Replay();}if(k.rKey.wasPressedThisFrame)Replay();
                if(k.tabKey.wasPressedThisFrame){freeLook=false;ResetSample((Sample)(((int)sample+1)%5),true);}
                if(k.spaceKey.wasPressedThisFrame)paused=!paused;
                if(k.f1Key.wasPressedThisFrame)showKeys=!showKeys;
                if(k.fKey.wasPressedThisFrame&&Weather)Weather.Flash(k.shiftKey.isPressed);
                if(k.digit4Key.wasPressedThisFrame&&sample==Sample.Field){Mode=3;Replay();}}
            if(playback>Duration(sample,Mode))Replay();
            if(!paused){Frame(Mode,playback);playback+=Mathf.Min(.08f,Time.deltaTime);}
            var mouse=Mouse.current;
            if(mouse!=null){
                if(mouse.rightButton.wasPressedThisFrame){
                    freeLook=true;
                    var ray=view.ScreenPointToRay(mouse.position.ReadValue());
                    orbitTarget=Physics.Raycast(ray,out var hit,30)?hit.point:ray.GetPoint(2);
                    var offset=view.transform.position-orbitTarget;inspectDistance=Mathf.Max(.20f,offset.magnitude);
                    yaw=Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg;pitch=Mathf.Asin(offset.y/inspectDistance)*Mathf.Rad2Deg;
                }
                if(freeLook){
                    if(mouse.rightButton.isPressed){var d=mouse.delta.ReadValue();yaw+=d.x*.24f;pitch=Mathf.Clamp(pitch+d.y*.24f,-10,86);}
                    inspectDistance=Mathf.Clamp(inspectDistance*Mathf.Exp(-mouse.scroll.ReadValue().y*.007f),.18f,23);
                    Vector3 orbit=Quaternion.Euler(-pitch,yaw,0)*Vector3.forward*inspectDistance;
                    Aim(orbitTarget+orbit,orbitTarget,48);
                }
            }
        }
        void OnGUI(){
            if(!Automated&&showKeys)GUI.Box(new Rect(12,12,510,52),sample+"     Tab: next specimen    1 / 2 / 3: near / mid / motion    4: snow depths\nSpace: hold camera sequence    RMB + wheel: inspect    R: replay    F / Shift+F: lightning");
        }
        void Replay(){freeLook=false;paused=false;ResetSample(sample,batch);}
    }
}
