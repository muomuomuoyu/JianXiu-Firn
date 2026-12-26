using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using JianXiu.Snow104;
using JianXiu.Snow;
namespace JianXiu.R16 {
    // Dedicated scene. No interaction with the full-domain stock solver.
    public sealed class RoofLab : MonoBehaviour {
        public Inspection104 source;
        public Light sun;
        readonly List<Object> owned=new List<Object>();
        readonly Dictionary<string,GameObject> examples=new Dictionary<string,GameObject>();
        static readonly string[] states={"ordinary_old","ordinary_fresh","historic_old","historic_fresh"};
        static readonly string[] labels={"普通积雪","普通积雪 + 1 mm","历史厚雪","历史厚雪 + 1 mm"};
        int state=3, view;
        bool guide=true,bare,alternate,ui=true;
        float zoom=1;
        public Camera Eye=>source.eye;
        public void Build(){
            if(source.house)return;
            source.house=new GameObject("原始建筑").transform;
            source.house.SetParent(source.transform,false);
            source.frame=new Snapshot104(source.snapshot);
            new Abb104(source,owned,source.house,null);
            source.frame=null;
            Eye.cullingMask=-1;
            Eye.nearClipPlane=.035f;
            Eye.farClipPlane=95;
            Eye.orthographic=true;
            Eye.GetComponent<HDAdditionalCameraData>().antialiasing=HDAdditionalCameraData.AntialiasingMode.None;
            Eye.allowDynamicResolution=false;
        }
        void Start(){Build();Refresh();}
        public void Display(string key,Vector3 centre,Vector3 from,float width,bool secondSun){
            foreach(var pair in examples)pair.Value.SetActive(pair.Key==key);
            if(key!=""&&!examples.ContainsKey(key)){
                var asset=Resources.Load<TextAsset>(key);
                if(!asset)throw new System.IO.FileNotFoundException(key);
                var go=new GameObject(key);
                go.transform.SetParent(transform,false);
                var snow=go.AddComponent<SnowVolumeSnapshot>();
                snow.Load(asset);
                examples.Add(key,go);
            }
            Eye.transform.SetPositionAndRotation(centre+from.normalized*4,Quaternion.LookRotation(-from));
            Eye.orthographicSize=width/(2*Eye.aspect);
            Vector3 l=secondSun?new Vector3(.48f,.84f,-.24f):new Vector3(-.48934323f,.78926328f,-.37095374f);
            sun.transform.rotation=Quaternion.LookRotation(-l);
        }
        public void SetView(int mode,int weather,bool corrected,bool naked,bool sun2,bool rotate=false){
            state=weather;view=mode;guide=corrected;bare=naked;alternate=sun2;
            Vector3 target=new Vector3(-4.8f,14.75f,-3.81f);
            var from=rotate?new Vector3(.14710713f,1.28287686f,-2.7078749f):new Vector3(.27f,.49f,-1);
            float width=.64f;
            string asset="Surface08/"+states[state]+(guide?"_08":"_07");
            if(mode==0){
                target=new Vector3(-5.1f,14.706f,-3.8f);
                from=rotate?new Vector3(.47f,.70f,-1):new Vector3(.18f,.92f,-.35f);
                width=.265f;
            }else if(mode==1)asset="Surface08/control_"+(state>=2?"historic":"ordinary");
            else if(mode==2)asset="SnowReviews/SettledEave";
            else if(mode==3){asset="SnowReviews/SettledSculpture";target=new Vector3(-8.19f,2.113f,-7.54f);from=new Vector3(-.92f,.22f,.66f);width=.83f;}
            else if(mode==4){asset="SnowReviews/SettledBeast";target=new Vector3(-5.895f,17.526f,1.286f);from=new Vector3(.37f,.22f,-1);width=1.48f;}
            Display(bare?"":asset,target,from,width*zoom,sun2);
        }
        void Refresh()=>SetView(view,state,guide,bare,alternate);
        void Update(){
            var k=Keyboard.current;if(k==null)return;
            bool changed=false;
            for(int i=0;i<5;i++)if(k[Key.Digit1+i].wasPressedThisFrame){view=i;zoom=1;bare=false;changed=true;}
            if(k.bKey.wasPressedThisFrame){bare=!bare;changed=true;}
            if(k.nKey.wasPressedThisFrame){guide=!guide;changed=true;}
            if(k.lKey.wasPressedThisFrame){alternate=!alternate;changed=true;}
            if(k.spaceKey.wasPressedThisFrame){state=(state+1)%4;changed=true;}
            if(k.hKey.wasPressedThisFrame)ui=!ui;
            var mouse=Mouse.current;
            if(mouse!=null&&mouse.scroll.ReadValue().y!=0){zoom=Mathf.Clamp(zoom*Mathf.Pow(.88f,Mathf.Sign(mouse.scroll.ReadValue().y)),.22f,3.8f);changed=true;}
            if(changed)Refresh();
        }
        void OnGUI(){
            if(!ui)return;
            GUI.Box(new Rect(15,14,610,64),"");
            string label=view==0?("16 cm 实验区  ·  "+labels[state]+(guide?"  ·  R16-08 原瓦引导":"  ·  R16-07 法线")):
                view==1?("整檐历史对照  ·  "+(state>=2?"厚雪":"普通")):"原工程冻结校样";
            GUI.Label(new Rect(28,21,575,24),bare?"原建筑":label);
            GUI.Label(new Rect(28,46,575,24),"1 局部   2 整檐   3 瓦口   4 石狮   5 正吻   空格 雪况   N 法线   B 裸模   L 太阳   H 隐藏");
        }
        void OnDestroy(){if(Application.isPlaying)foreach(var a in owned)if(a)Destroy(a);}
    }
}
