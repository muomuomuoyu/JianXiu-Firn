using System;
using System.Collections.Generic;
using UnityEngine;
using TianJian.BlizzardV02;

namespace TianJian.SnowLabV3
{
    // Isolated review actor. These actual posed sockets drive the same branch interface as a production rig.
    public sealed class TreeContactWitness : MonoBehaviour
    {
        BranchSpecimen pine,bush;
        Func<Vector3,float> ground;
        TravellerMantle mantle;
        Vector3 pineMark,shrubMark,previousRoot,previousShoulder,previousHand;
        bool havePose;
        float phase;
        Transform[] upper=new Transform[2],lower=new Transform[2],gloves=new Transform[2];
        Transform[] thigh=new Transform[2],shin=new Transform[2],soles=new Transform[2];
        Transform weapon;
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        static float Ramp(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        Material Fabric(string label,Color color,float smooth,float metal=0)
        {
            var m=new Material(Shader.Find("HDRP/Lit")){name=label,enableInstancing=true};
            m.SetColor("_BaseColor",color);m.SetFloat("_Smoothness",smooth);m.SetFloat("_Metallic",metal);
            owned.Add(m);return m;
        }
        Transform Capsule(string name,Material material,Transform parent)
        {
            var g=GameObject.CreatePrimitive(PrimitiveType.Capsule);
            g.name=name;g.transform.SetParent(parent,false);
            var c=g.GetComponent<Collider>();c.enabled=false;Destroy(c);
            g.GetComponent<MeshRenderer>().sharedMaterial=material;return g.transform;
        }
        static void Segment(Transform t,Vector3 start,Vector3 end,float width)
        {
            var d=end-start;
            t.SetPositionAndRotation((start+end)*.5f,Quaternion.FromToRotation(Vector3.up,d.normalized));
            t.localScale=new Vector3(width,Mathf.Max(.015f,d.magnitude*.5f+.012f),width);
        }
        public void Configure(BranchSpecimen p,BranchSpecimen j,Func<Vector3,float> height)
        {
            if(mantle)return;
            pine=p;bush=j;ground=height;pineMark=pine.ContactPoint;shrubMark=bush.ContactPoint;
            var cloth=Fabric("Pine witness wool",new Color(.14f,.22f,.24f),.24f);
            var leather=Fabric("Pine witness leather",new Color(.18f,.12f,.079f),.31f);
            var skin=Fabric("Pine witness skin",new Color(.58f,.39f,.30f),.33f);
            var steel=Fabric("Weathered steel",new Color(.46f,.49f,.50f),.58f,.68f);
            mantle=gameObject.AddComponent<TravellerMantle>();mantle.Build(cloth,leather,skin);
            for(int i=0;i<2;i++){
                upper[i]=Capsule("Wool upper sleeve",cloth,transform);lower[i]=Capsule("Wrapped forearm",cloth,transform);
                gloves[i]=Capsule("Leather mitt",leather,transform);
                thigh[i]=Capsule("Trousers",cloth,transform);shin[i]=Capsule("Boot gaiter",leather,transform);
                var mount=new GameObject("Sole anchor").transform;mount.SetParent(transform,false);
                mantle.Boot(mount,leather);soles[i]=mount;
            }
            weapon=new GameObject("Short review sword").transform;weapon.SetParent(transform,false);
            var blade=new PineMesh();
            Vector3[] verts={new(-.022f,0,0),new(.022f,0,0),new(0,.009f,0),new(0,-.009f,0),
                new(-.017f,0,.68f),new(.017f,0,.68f),new(0,.006f,.68f),new(0,-.006f,.68f),new(0,0,.93f)};
            foreach(var v in verts)blade.Vertex(v,Vector3.up,new Vector2(v.x,v.z));
            blade.Quad(0,4,6,2);blade.Quad(2,6,5,1);blade.Quad(3,7,4,0);blade.Quad(1,5,7,3);
            blade.Tri(4,8,6);blade.Tri(6,8,5);blade.Tri(5,8,7);blade.Tri(7,8,4);
            var mesh=new Mesh{name="Blunt contact blade"};blade.Write(mesh);mesh.RecalculateNormals();owned.Add(mesh);
            var edge=new GameObject("Blade");edge.transform.SetParent(weapon,false);edge.AddComponent<MeshFilter>().sharedMesh=mesh;
            edge.AddComponent<MeshRenderer>().sharedMaterial=steel;
            var guard=Capsule("Bronze crossguard",leather,weapon);guard.localRotation=Quaternion.Euler(0,0,90);guard.localScale=new Vector3(.028f,.073f,.032f);
            var hilt=Capsule("Wrapped sword grip",leather,weapon);hilt.localPosition=new Vector3(0,0,-.076f);
            hilt.localRotation=Quaternion.Euler(90,0,0);hilt.localScale=new Vector3(.030f,.076f,.030f);
        }
        Vector3 AtHeight(Vector3 p){p.y=ground!=null?ground(p):transform.position.y;return p;}
        public void Sample(float t,float last,float dt)
        {
            if(!mantle)return;
            var mark=pineMark;
            var facing=new Vector3(-.50f,0,-.86f).normalized;
            Quaternion turn=Quaternion.LookRotation(facing);
            var right=turn*Vector3.right;
            bool brush=t>.65f&&t<2.8f,push=t>=2.8f&&t<5.55f;
            bool cutting=t>5.85f&&t<9.36f;
            bool impact=t>10.9f&&t<12.15f;
            bool bushContact=t>14.1f&&t<16.25f;
            float contact=brush?Mathf.Sin(Mathf.PI*Mathf.InverseLerp(.75f,2.75f,t)):
                push?Mathf.Sin(Mathf.PI*Mathf.InverseLerp(3,5.4f,t)):0;
            float brushDist=Mathf.Lerp(.91f,.025f,contact);
            float standDist=brush?brushDist:push?Mathf.Lerp(.91f,.465f,contact):.94f;
            Vector3 root=mark-right*.20f-facing*standDist;
            var trunk=pine.transform.position;
            var towardTrunk=trunk+new Vector3(.195f,0,-.83f);
            if(t>9.36f){
                root=Vector3.Lerp(root,towardTrunk,Ramp(9.36f,10.93f,t));
                turn=Quaternion.Slerp(turn,Quaternion.identity,Ramp(9.36f,10.93f,t));
            }
            if(impact){
                float lunge=Ramp(10.9f,11.50f,t)*(1-Ramp(11.62f,12.15f,t));
                root+=Vector3.forward*lunge*.68f;
            }
            var shrubDirection=new Vector3(.28f,0,-1).normalized;
            var shrubRight=Vector3.Cross(Vector3.up,shrubDirection);
            var enterShrub=shrubMark-shrubRight*.095f-shrubDirection*.72f;
            if(t>12.15f){
                root=Vector3.Lerp(root,enterShrub,Ramp(12.15f,14.22f,t));
                turn=Quaternion.Slerp(turn,Quaternion.LookRotation(shrubDirection),Ramp(12.15f,14.12f,t));
            }
            if(t>14.22f)root=enterShrub+shrubDirection*(1.71f*Ramp(14.22f,16.17f,t)+.92f*Ramp(16.17f,17.45f,t));
            root=AtHeight(root);transform.SetPositionAndRotation(root,turn);
            facing=turn*Vector3.forward;right=turn*Vector3.right;
            float moved=havePose?Vector3.Distance(previousRoot,root):0;
            float speed=dt>.0001f?Mathf.Clamp(moved/dt,0,3):0;
            phase+=moved*7.6f;
            float hipY=Mathf.Clamp(mark.y-root.y-.50f,.56f,.90f);
            if(t>9.36f)hipY=Mathf.Lerp(hipY,.79f,Ramp(9.36f,10.7f,t));
            if(impact)hipY-=.16f*Ramp(10.9f,11.5f,t)*(1-Ramp(11.62f,12.15f,t));
            Vector3 hip=root+Vector3.up*(hipY+.012f*Mathf.Sin(phase*2)*Mathf.Min(1,speed));
            Vector3 shoulder=hip+Vector3.up*.48f+facing*(.065f+contact*.042f);
            mantle.Follow(hip,shoulder,transform,phase,speed,0,false);
            var leadShoulder=shoulder+right*.205f;
            Vector3 wrist=leadShoulder+facing*.145f+Vector3.down*.43f;
            if(push)wrist=Vector3.Lerp(wrist,mark+facing*.055f,Mathf.SmoothStep(0,1,contact));
            float sw=t<7.5f?Mathf.InverseLerp(6,7.15f,t):Mathf.InverseLerp(8,9,t);
            var weaponDir=(right*(.93f*Mathf.Cos(sw*Mathf.PI))+facing*(.96f*Mathf.Sin(sw*Mathf.PI))+Vector3.up*.094f).normalized;
            if(cutting)wrist=leadShoulder+facing*.32f-Vector3.up*.102f+right*(.073f*Mathf.Cos(sw*Mathf.PI));
            Vector3 guardPoint=wrist+weaponDir*.105f;
            weapon.SetPositionAndRotation(guardPoint,Quaternion.LookRotation(weaponDir));
            weapon.gameObject.SetActive(cutting);
            for(int i=0;i<2;i++){
                float sign=i==0?-1:1;
                var socket=shoulder+right*(sign*.205f);
                Vector3 palm=i==1?wrist:socket+facing*(.11f+.045f*Mathf.Cos(phase))+Vector3.down*.45f;
                var elbow=(socket+palm)*.5f+right*(sign*(cutting?.07f:.10f))-facing*.065f;
                Segment(upper[i],socket,elbow,.143f);Segment(lower[i],elbow,palm,.11f);
                gloves[i].SetPositionAndRotation(palm,Quaternion.FromToRotation(Vector3.up,(palm-elbow).normalized));
                gloves[i].localScale=new Vector3(.083f,.067f,.087f);
                float stride=phase+(i==0?0:Mathf.PI);
                Vector3 foot=AtHeight(root+right*(sign*.111f)+facing*(.18f*Mathf.Sin(stride)*Mathf.Min(1,speed)));
                foot+=Vector3.up*.109f*Mathf.Max(0,Mathf.Cos(stride))*Mathf.Min(1,speed);
                soles[i].SetPositionAndRotation(foot,turn*Quaternion.Euler(0,sign*5,0));
                Vector3 ankle=foot+Vector3.up*.082f,legRoot=hip+right*(sign*.12f);
                Vector3 knee=(ankle+legRoot)*.5f+facing*(.065f+.15f*Mathf.Max(0,.79f-hipY));
                Segment(thigh[i],legRoot,knee,.147f);Segment(shin[i],knee,ankle,.122f);
                if(bushContact && havePose && dt<.2f)bush.Body(ankle,knee,.76f);
            }
            if(havePose&&dt<.2f){
                if(brush)pine.Body(previousShoulder,leadShoulder,.41f);
                if(push)pine.Body(previousHand,wrist,.93f);
                if(cutting&&((t>6&&t<7.15f)||(t>8&&t<9.0f)))pine.Blade(guardPoint,guardPoint+weaponDir*.93f,1.25f);
                if(t>=11.5f&&last<11.5f)pine.TrunkImpact(shoulder-right*.205f,1.2f);
                if(t>=13.3f&&last<13.3f)pine.Gust(new Vector3(19,1,8));
                if(t>17)pine.Snowfall(dt,.05f);
            }
            previousRoot=root;previousShoulder=leadShoulder;previousHand=wrist;havePose=true;
        }
        void OnDestroy(){foreach(var m in owned)if(m)Destroy(m);}
    }
}
