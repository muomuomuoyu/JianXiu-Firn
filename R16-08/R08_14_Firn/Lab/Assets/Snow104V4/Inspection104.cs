using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JianXiu.Snow104
{
    [ExecuteAlways,DisallowMultipleComponent]
    public sealed class Inspection104 : MonoBehaviour
    {
        public static bool SkipPreview;
        public TextAsset snapshot,abbGeometry;
        public Material[] finishes;
        [NonSerialized] public Bounds productionBounds;
        [NonSerialized] public int productionObjects;
        public Shader lit;
        public Camera eye;
        [NonSerialized] public Snapshot104 frame;
        internal Geometry104 geometry;
        [NonSerialized] public double decodeMs,buildMs;
        [NonSerialized] public int wetPatches,triangles;
        [NonSerialized] public Transform house,snow,section,slice,air;
        [NonSerialized] public bool covered=true,airborne=true;
        [NonSerialized] public int mode;
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        Transform group;
        internal Vector3 focus;
        public Vector3 OrbitFocus=>focus;
        internal int viewRevision;
        Transform Part(string label,Transform parent){
            var o=new GameObject(label){hideFlags=HideFlags.HideAndDontSave};
            o.transform.SetParent(parent,false);return o.transform;
        }
        void OnEnable(){
            if(Application.IsPlaying(gameObject))Load();
#if UNITY_EDITOR
            else if(!Application.isBatchMode&&!SkipPreview&&!(UnityEditor.EditorApplication.timeSinceStartup<180&&Array.IndexOf(Environment.GetCommandLineArgs(),"-abbLab")>=0))UnityEditor.EditorApplication.delayCall+=Preview;
#endif
        }
#if UNITY_EDITOR
        void Preview(){
            if(!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode&&this&&isActiveAndEnabled&&gameObject.scene.isLoaded&&!Application.isPlaying&&snapshot&&eye&&lit)Load();
        }
#endif
        public void Load(){
            if(group)return;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            frame=new Snapshot104(snapshot);decodeMs=timer.Elapsed.TotalMilliseconds;timer.Restart();
            wetPatches=triangles=0;group=Part("104 · runtime",transform);
            house=Part("Architecture",group);snow=Part("Stock",group);air=Part("Air",group);
            section=Part("Y=0",group);slice=Part("Y=0 stock",group);
            if(GetComponent<Dynamic104>()){frame.StartLive();frame.time=0;}
            geometry=new Geometry104(this,owned);
            buildMs=timer.Elapsed.TotalMilliseconds;Select(0);
            Debug.Log($"104 snapshot {frame.time}s / {wetPatches} wet patches / {triangles} triangles / {decodeMs:F2} + {buildMs:F2} ms");
        }
        void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.delayCall-=Preview;
#endif
            void Release(UnityEngine.Object o){if(!o)return;if(Application.isPlaying)Destroy(o);else DestroyImmediate(o);}
            if(group)Release(group.gameObject);
            foreach(var o in owned)Release(o);owned.Clear();geometry=null;frame=null;group=null;
        }
        public void Visibility(bool wet,bool particles){
            covered=wet;airborne=particles;bool cut=mode>=1&&mode<=3;
            house.gameObject.SetActive(!cut);snow.gameObject.SetActive(!cut&&wet);
            air.gameObject.SetActive(!cut&&wet&&particles);
            section.gameObject.SetActive(cut);slice.gameObject.SetActive(cut&&wet);
        }
        public void Select(int preset){
            viewRevision++;mode=preset;bool cut=mode>=1&&mode<=3;
            eye.orthographic=cut;eye.fieldOfView=34;eye.nearClipPlane=.05f;eye.farClipPlane=150;
            if(cut){
                float x=mode==1?0:mode==2?-8.99f:8.99f,y=mode==1?9.08f:6.62f;
                eye.orthographicSize=mode==1?9.95f:1.8f;
                focus=new Vector3(x,y,0);eye.transform.SetPositionAndRotation(focus+Vector3.back*25,Quaternion.identity);
            }else{
                int side=mode==4?-1:1;
                focus=mode==0?new Vector3(0,7.55f,0):new Vector3(side*9.56f,6.35f,0);
                eye.transform.position=mode==0?new Vector3(20.4f,17.9f,-38):focus+new Vector3(side*3.1f,1.72f,-2.82f);
                if(mode>=6){
                    focus=mode==6?new Vector3(-5.5f,3.25f,-6.3f):mode==7?new Vector3(4.4f,7.65f,-5.85f):new Vector3(0,7,0);
                    eye.transform.position=mode==6?new Vector3(-7.4f,3.75f,-13.7f):mode==7?new Vector3(6.2f,8.65f,-11.4f):new Vector3(.01f,43,-.1f);
                }
                if(mode>=9){
                    switch(mode){
                        case 9: focus=new Vector3(-.96f,1.30f,-4.35f);eye.transform.position=new Vector3(.34f,2.14f,-7.28f);break;
                        case 10:focus=new Vector3(-.5f,.58f,-7.69f);eye.transform.position=new Vector3(-.9f,.94f,-10.08f);break;
                        case 11:focus=new Vector3(-5.56f,17.34f,1.28f);eye.transform.position=new Vector3(-6.73f,17.84f,-.70f);break;
                        case 12:focus=new Vector3(.4f,6.14f,-5.27f);eye.transform.position=new Vector3(.29f,7.06f,-7.36f);break;
                        case 13:focus=new Vector3(-1.76f,1.32f,-4.73f);eye.transform.position=new Vector3(-.95f,1.67f,-5.85f);break;
                        case 15:focus=new Vector3(8.9f,1.5f,0);eye.transform.position=new Vector3(15.1f,2.9f,-1.9f);break;
                        case 16:focus=new Vector3(5.56f,2.94f,-4.73f);eye.transform.position=new Vector3(6.5f,3.24f,-8.25f);break;
                        case 17:focus=new Vector3(0,1.46f,-4.96f);eye.transform.position=new Vector3(1.05f,2.64f,-9.1f);break;
                        case 14:focus=new Vector3(-.1f,1.31f,-3.59f);eye.transform.position=new Vector3(.1f,1.54f,-4.80f);break;
                    }
                }
                eye.transform.LookAt(focus);
            }
            if(group)Visibility(covered,airborne);
        }
        void Update(){
            if(!Application.isPlaying||!group)return;
            var k=Keyboard.current;
            if(k!=null){
                if(frame.live!=null){
                    if(k.uKey.wasPressedThisFrame)Select(15);
                    if(k.iKey.wasPressedThisFrame)Select(16);
                    if(k.oKey.wasPressedThisFrame)Select(17);
                    if(k.zKey.wasPressedThisFrame)Select(9);
                    if(k.xKey.wasPressedThisFrame)Select(10);
                    if(k.jKey.wasPressedThisFrame)Select(11);
                    if(k.kKey.wasPressedThisFrame)Select(12);
                    if(k.nKey.wasPressedThisFrame)Select(13);
                    if(k.lKey.wasPressedThisFrame)Select(14);
                }
                if(k.bKey.wasPressedThisFrame)Visibility(!covered,airborne);
                if(k.pKey.wasPressedThisFrame)Visibility(covered,!airborne);
                for(int i=0;i<(frame.live==null?6:9);i++)if(k[(Key)((int)Key.Digit1+i)].wasPressedThisFrame)Select(i);
            }
            if(frame.live!=null)return;
            var m=Mouse.current;if(m==null)return;
            float factor=Mathf.Exp(-m.scroll.ReadValue().y*.0012f);
            if(eye.orthographic){eye.orthographicSize=Mathf.Clamp(eye.orthographicSize*factor,.12f,20);return;}
            var t=eye.transform;
            if(m.leftButton.isPressed){
                Vector2 d=m.delta.ReadValue();
                t.RotateAround(focus,Vector3.up,d.x*.2f);t.RotateAround(focus,t.right,-d.y*.2f);
            }
            if(factor!=1)t.position=focus+(t.position-focus).normalized*Mathf.Clamp((t.position-focus).magnitude*factor,.3f,75);
        }
    }
}