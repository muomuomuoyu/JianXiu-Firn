using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    internal sealed class GaitRig
    {
        readonly Transform root, tor, head, edge, guard, grip;
        readonly Transform[] thigh=new Transform[2],shin=new Transform[2],arm=new Transform[2],fore=new Transform[2];
        readonly List<Mesh> owned=new List<Mesh>();
        readonly Material leather,rubber,cloth,steel;
        public readonly Transform[] boots=new Transform[2];
        readonly Vector3[] coatSurface;
        public Vector3 SteelTip=>edge.TransformPoint(Vector3.up*.5f);
        struct Row {public float y,x,z,back;public Row(float y,float x,float z,float back=0){this.y=y;this.x=x;this.z=z;this.back=back;}}
        static Material Lit(string label,Color c,float rough,float metal=0)
        {
            var m=new Material(Shader.Find("HDRP/Lit")){name=label};
            m.SetColor("_BaseColor",c);m.SetFloat("_Smoothness",1-rough);m.SetFloat("_Metallic",metal);return m;
        }
        public GaitRig(Transform parent)
        {
            root=parent;leather=Lit("Oiled hide",new Color(.19f,.126f,.077f),.61f);
            rubber=Lit("Sewn dark outsole",new Color(.101f,.081f,.062f),.79f);
            cloth=Lit("Deep indigo wool",new Color(.125f,.188f,.217f),.87f);
            steel=Lit("Worn steel",new Color(.54f,.56f,.56f),.41f,.84f);
            tor=Rings("Travelling coat",new[]{new Row(-.39f,.294f,.26f,-.044f),new Row(-.32f,.280f,.24f,-.05f),
                new Row(.00f,.193f,.145f),new Row(.24f,.234f,.17f),new Row(.455f,.258f,.156f),new Row(.501f,.14f,.13f)},cloth,root,32,.009f);
            coatSurface=tor.GetComponent<MeshFilter>().sharedMesh.vertices;
            head=Rings("Lined storm hood",new[]{new Row(0,.11f,.11f),new Row(.065f,.157f,.166f),new Row(.255f,.153f,.16f),new Row(.33f,.092f,.084f),new Row(.348f,.02f,.034f)},cloth,root,24,.003f);
            for(int i=0;i<2;i++){
                var foot=new GameObject(i==0?"Left boot sole socket":"Right boot sole socket").transform;foot.SetParent(root,false);boots[i]=foot;
                Boot(foot,i==0,false);Boot(foot,i==0,true);
                thigh[i]=LinkPart("Wool trouser leg",cloth);shin[i]=LinkPart("Gaiter",leather);
                arm[i]=LinkPart("Upper sleeve",cloth);fore[i]=LinkPart("Forearm sleeve",cloth);
            }
            edge=LinkPart("Steel blade",steel,true);guard=LinkPart("Sword guard",leather,true);grip=LinkPart("Sword grip",leather,true);
        }
        Transform Draw(string label,Transform parent,Mesh mesh,Material mat)
        {
            owned.Add(mesh);var node=new GameObject(label);node.transform.SetParent(parent,false);
            node.AddComponent<MeshFilter>().sharedMesh=mesh;node.AddComponent<MeshRenderer>().sharedMaterial=mat;return node.transform;
        }
        Transform Rings(string label,Row[] rows,Material mat,Transform parent,int around,float folds)
        {
            var v=new Vector3[rows.Length*around];var tri=new List<int>();
            for(int j=0;j<rows.Length;j++)for(int i=0;i<around;i++){
                float a=i*2*Mathf.PI/around,f=folds*(Mathf.Sin(7*a+j*.24f)+.55f*Mathf.Cos(11*a-j*.19f));
                var r=rows[j];int k=j*around+i;v[k]=new Vector3(Mathf.Sin(a)*(r.x+f),r.y,r.back+Mathf.Cos(a)*(r.z+f));
                if(j+1<rows.Length){int q=j*around+(i+1)%around;tri.Add(k);tri.Add(q);tri.Add(k+around);tri.Add(q);tri.Add(q+around);tri.Add(k+around);}
            }
            var m=new Mesh{name=label,vertices=v,triangles=tri.ToArray()};m.RecalculateNormals();m.RecalculateBounds();return Draw(label,parent,m,mat);
        }
        void Boot(Transform socket,bool left,bool upper)
        {
            var rows=upper?new[]{new Row(.022f,.98f,.97f),new Row(.042f,1.0f,.97f),new Row(.065f,.93f,.89f,-.006f),new Row(.096f,.89f,.65f,-.032f),
                new Row(.12f,.81f,.5f,-.052f),new Row(.167f,.88f,.43f,-.058f),new Row(.211f,.90f,.44f,-.059f),
                new Row(.219f,.99f,.49f,-.058f),new Row(.231f,.95f,.48f,-.059f)}:
                new[]{new Row(0,.98f,.99f),new Row(.006f,1.04f,1.02f),new Row(.017f,1.04f,1.02f),new Row(.026f,1.0f,1.0f)};
            int n=BootSole.Right.Length;var v=new Vector3[rows.Length*n+2];var tri=new List<int>();
            for(int j=0;j<rows.Length;j++)for(int i=0;i<n;i++){
                var p=BootSole.Right[left?i:n-1-i];var r=rows[j];int k=j*n+i;
                v[k]=new Vector3(p.x*r.x*(left?-1:1),r.y,r.back+p.y*r.z);
                if(j+1<rows.Length){int q=j*n+(i+1)%n;tri.Add(k);tri.Add(q);tri.Add(k+n);tri.Add(q);tri.Add(q+n);tri.Add(k+n);}
            }
            int baseCenter=v.Length-2,topCenter=v.Length-1;v[baseCenter]=Vector3.up*rows[0].y;var top=rows[rows.Length-1];v[topCenter]=new Vector3(0,top.y,top.back);
            int last=(rows.Length-1)*n;
            for(int i=0;i<n;i++){int q=(i+1)%n;tri.Add(baseCenter);tri.Add(q);tri.Add(i);tri.Add(topCenter);tri.Add(last+i);tri.Add(last+q);}
            // BootSole goes clockwise viewed against the ground normal. Orient the shell using a face probe.
            var test=Vector3.Cross(v[tri[1]]-v[tri[0]],v[tri[2]]-v[tri[0]]);
            if(Vector3.Dot(test,new Vector3(v[tri[0]].x,0,v[tri[0]].z))<0)
                for(int i=0;i<tri.Count;i+=3){int q=tri[i+1];tri[i+1]=tri[i+2];tri[i+2]=q;}
            var mesh=new Mesh{name=upper?"Hiking boot upper":"Left/right outsole",vertices=v,triangles=tri.ToArray()};mesh.RecalculateNormals();mesh.RecalculateBounds();
            Draw(mesh.name,socket,mesh,upper?leather:rubber);
        }
        Transform LinkPart(string label,Material mat,bool box=false)
        {
            var go=GameObject.CreatePrimitive(box?PrimitiveType.Cube:PrimitiveType.Capsule);
            var col=go.GetComponent<Collider>();col.enabled=false;Object.Destroy(col);
            go.name=label;go.transform.SetParent(root,false);go.GetComponent<MeshRenderer>().sharedMaterial=mat;return go.transform;
        }
        public Vector3 CoatContact(SnowPatch patch,out float clearance)
        {
            var best=tor.position;clearance=float.PositiveInfinity;
            foreach(var local in coatSurface){
                var vertex=tor.TransformPoint(local);
                if(!patch.Contains(vertex))continue;
                float gap=vertex.y-patch.Height(vertex);
                if(gap<clearance){clearance=gap;best=vertex;}
            }
            return best;
        }
        static void Between(Transform piece,Vector3 a,Vector3 b,float w,float side=1,bool cube=false)
        {
            var delta=b-a;piece.position=(a+b)*.5f;
            if(delta.sqrMagnitude>.000001f)piece.rotation=Quaternion.FromToRotation(Vector3.up,delta);
            piece.localScale=new Vector3(w,Mathf.Max(.006f,delta.magnitude)*(cube?1:.5f),w*side);
        }
        public void Place(Vector3 center,Vector3 direction,Vector3[] feet,Quaternion[] rotations,float squat,float roll,float phase,float strike,Vector3 swordTip)
        {
            var forward=direction.normalized;var side=Vector3.Cross(Vector3.up,forward);
            Quaternion spin=Quaternion.AngleAxis(roll,side);
            float folded=Mathf.Sin(Mathf.Clamp01(roll/360f)*Mathf.PI);
            Vector3 pivot=center+Vector3.up*(.83f-.50f*squat-.42f*folded);
            Vector3 hips=pivot+spin*(Vector3.up*(-.07f*folded));
            Vector3 shoulders=hips+spin*(Vector3.up*.47f+forward*(.065f+.14f*squat));
            var bodyRotation=spin*Quaternion.LookRotation(forward,Vector3.up);
            tor.SetPositionAndRotation(hips,bodyRotation);head.SetPositionAndRotation(shoulders+spin*(Vector3.up*.02f),bodyRotation);
            for(int i=0;i<2;i++){
                float sign=i==0?-1:1;var foot=feet[i];
                boots[i].SetPositionAndRotation(foot,rotations[i]);
                var ankle=boots[i].TransformPoint(new Vector3(0,.16f,-.052f));
                var hip=hips+side*(sign*.108f);
                var knee=(ankle+hip)*.5f+forward*(.065f+.23f*squat+.13f*folded);
                Between(thigh[i],hip,knee,.176f);Between(shin[i],knee,ankle,.15f);
                var shoulder=shoulders+side*(sign*.203f);
                var elbow=shoulder+spin*(Vector3.down*.24f+forward*(.075f+.10f*Mathf.Sin(phase+sign*1.57f)));
                var hand=elbow+spin*(Vector3.down*.19f+forward*(.12f+.07f*strike));
                if(i==1&&strike>0){hand=Vector3.Lerp(hand,hips+side*.24f+forward*.42f+Vector3.up*.13f,strike);elbow=(hand+shoulder)*.5f+side*.07f;}
                Between(arm[i],shoulder,elbow,.143f);Between(fore[i],elbow,hand,.119f);
                if(i==1){
                    var tip=Vector3.Lerp(hand-forward*.12f-Vector3.up*.68f,swordTip,strike);
                    var blade=(tip-hand).normalized;Between(grip,hand-blade*.065f,hand+blade*.12f,.029f,1,true);
                    Between(guard,hand+blade*.12f-side*.075f,hand+blade*.12f+side*.075f,.024f,1,true);
                    Between(edge,hand+blade*.14f,tip,.042f,.22f,true);
                }
            }
        }
        public void Dispose(){foreach(var m in owned)if(m)Object.Destroy(m);Object.Destroy(cloth);Object.Destroy(leather);Object.Destroy(rubber);Object.Destroy(steel);}
    }
}
