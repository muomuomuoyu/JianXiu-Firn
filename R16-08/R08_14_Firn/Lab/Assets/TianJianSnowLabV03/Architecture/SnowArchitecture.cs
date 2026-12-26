using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    // A removable snow skin. The supporting model keeps its original vertices and materials.
    public sealed class SnowArchitecture : MonoBehaviour
    {
        public Material tile, timber, granite;
        public MeshFilter roofSkin;
        public SnowPatch[] stairs;
        public float thickness;
        public int tileCount;
        readonly List<Mesh> owned=new List<Mesh>();
        readonly List<MeshFilter> units=new List<MeshFilter>();
        readonly Dictionary<int,Mesh> driftSkins=new Dictionary<int,Mesh>();
        bool reuseDrifts;
        MeshFilter merged;
        static float N(float x,float z) => Mathf.PerlinNoise(x+13.17f,z+7.86f);
        const float HalfWidth=1.83f,HalfRun=1.23f;
        static float Pitch(float x,float z) => 1.08f+.61f*(HalfRun-z)+.06f*z*z+
            .115f*Mathf.Pow(Mathf.Abs(x/HalfWidth),3.7f);
        static float Course(float x,float z)
        {
            float course=(z+HalfRun)/.257f;
            float lap=course-Mathf.Floor(course);
            float wave=.5f+.5f*Mathf.Cos(2*Mathf.PI*x/.26f);
            return .064f*wave*wave+.024f*lap;
        }
        Material Get(Material m)=>m ? m : SnowLook.Material("packed");
        GameObject Part(string label,Material material,Mesh mesh,Transform parent)
        {
            var go=new GameObject(label);go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial=Get(material);
            return go;
        }
        Mesh MeshOf(string name,List<Vector3> v,List<int> ix,List<Vector2> uv)
        {
            var mesh=new Mesh{name=name,indexFormat=v.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(ix,0);mesh.RecalculateNormals();
            mesh.RecalculateTangents();mesh.RecalculateBounds();owned.Add(mesh);return mesh;
        }
        void Box(string label,Vector3 centre,Vector3 size,Material finish)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=label;go.transform.SetParent(transform,false);
            go.transform.localPosition=centre;go.transform.localScale=size;go.GetComponent<MeshRenderer>().sharedMaterial=Get(finish);
        }
        public void Roof(bool batch)
        {
            // Separate overlapping rows include an exposed ceramic return at each downslope end.
            for(int j=0;j<10;j++)for(int i=0;i<14;i++){
                float l=(i-7)*.26f, back=-HalfRun+j*.257f;
                var v=new List<Vector3>();var uv=new List<Vector2>();var ix=new List<int>();
                for(int row=0;row<4;row++)for(int col=0;col<=10;col++){
                    float x=l+col*.026f;
                    float z=back+(row==3?.273f:row*.1365f);
                    float wave=.5f+.5f*Mathf.Cos(2*Mathf.PI*x/.26f);
                    float y=Pitch(x,z)+.064f*wave*wave+.024f*(z-back)/.257f-.011f*(row==3?1:0);
                    v.Add(new Vector3(x,y,z));uv.Add(new Vector2(x*2.7f,z*2.7f));
                    if(row<3&&col<10){int k=row*11+col;ix.AddRange(new[]{k,k+11,k+1,k+1,k+11,k+12});}
                }
                units.Add(Part("Fired tile course",tile,MeshOf("Overlapping ceramic tile",v,ix,uv),transform).GetComponent<MeshFilter>());
            }
            tileCount=units.Count;
            var sources=new CombineInstance[units.Count];
            for(int i=0;i<sources.Length;i++)sources[i]=new CombineInstance{mesh=units[i].sharedMesh,transform=Matrix4x4.identity};
            var all=new Mesh{name="Roof courses, identical static vertices"};all.CombineMeshes(sources,true,true);owned.Add(all);
            merged=Part("Batched fired tiles",tile,all,transform).GetComponent<MeshFilter>();
            SetBatch(batch);
            for(int i=0;i<4;i++){float x=(i%2==0?-1:1)*1.5f,z=(i<2?-.89f:.89f);
                float y=Pitch(x,z);Box("Wooden roof prop",new Vector3(x,y*.5f-.045f,z),new Vector3(.105f,y-.09f,.13f),timber);}
            for(int i=0;i<2;i++){float z=i==0?-1.15f:1.15f;Box("Eave purlin",new Vector3(0,Pitch(0,z)-.095f,z),new Vector3(3.64f,.16f,.12f),timber);}
            roofSkin=Part("Snow above interlocking tiles",SnowLook.Material("loose"),null,transform).GetComponent<MeshFilter>();
            reuseDrifts=batch;
            if(batch){SetDepth(.028f);SetDepth(.105f);SetDepth(.242f);}
            SetDepth(.115f);
        }
        public void SetBatch(bool value){
            if(!merged)return;
            merged.GetComponent<Renderer>().enabled=value;
            foreach(var unit in units)unit.GetComponent<Renderer>().enabled=!value;
        }
        public void SetDepth(float metres)
        {
            thickness=metres;
            if(!roofSkin)return;
            int depthKey=Mathf.RoundToInt(metres*1000);
            if(reuseDrifts&&driftSkins.TryGetValue(depthKey,out var cached)){roofSkin.sharedMesh=cached;return;}
            var previous=roofSkin.sharedMesh;
            const int nx=210,nz=118;
            var v=new List<Vector3>();var uv=new List<Vector2>();var ix=new List<int>();
            var h=new float[(nx+1)*(nz+1)];
            for(int j=0;j<=nz;j++)for(int i=0;i<=nx;i++){
                float x=Mathf.Lerp(-1.826f,1.826f,(float)i/nx),z=Mathf.Lerp(-HalfRun,1.35f,(float)j/nz);
                float n=N(x*1.72f,z*2.4f),fine=N(x*8.6f,z*10.4f);
                float course=Course(x,z);
                float lip=Mathf.Min(1.824f-Mathf.Abs(x),Mathf.Min(z+HalfRun,1.35f-z));
                float lipScale=Mathf.SmoothStep(0,1,Mathf.Clamp01((lip+.011f+.007f*fine)/(.038f+.048f*n)));
                float mass=metres*(.30f+1.23f*n+.28f*fine+.23f*(1-(x+HalfWidth)/(2*HalfWidth)));
                float crestLoss=(.07f+.21f*(1-n))*course+.010f*(1-fine);
                // Thin snow settles in the pan. As the drift deepens, its top bridges convex tile ribs.
                float top=Pitch(x,z)+Mathf.Lerp(course,.044f,Mathf.SmoothStep(0,1,Mathf.Clamp01(metres/.24f)))+
                    (mass-crestLoss)*lipScale-.012f*(1-lipScale);
                float surface=Pitch(x,z)+course;
                h[j*(nx+1)+i]=top-surface;
                v.Add(new Vector3(x,top,z));uv.Add(new Vector2(x,z));
            }
            for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){
                int k=j*(nx+1)+i,b=k+nx+1;
                if(h[k]+h[b]+h[k+1]>.005f)ix.AddRange(new[]{k,b,k+1});
                if(h[k+1]+h[b]+h[b+1]>.005f)ix.AddRange(new[]{k+1,b,b+1});
            }
            roofSkin.sharedMesh=MeshOf("Drift in tile troughs",v,ix,uv);
            if(reuseDrifts)driftSkins[depthKey]=roofSkin.sharedMesh;
            else if(previous){owned.Remove(previous);Destroy(previous);}
        }
        public void Steps(float depth){
            thickness=depth;stairs=new SnowPatch[6];
            for(int i=0;i<stairs.Length;i++){
                float z=(i-2.5f)*.49f,y=.17f*(i+1);
                Box("Chiselled granite tread "+i,new Vector3(0,y*.5f,z),new Vector3(2.42f,y,.487f),granite);
                var go=new GameObject("Local snow on tread "+i);go.transform.SetParent(transform,false);
                go.transform.localPosition=new Vector3(0,y+.0015f,z);
                var patch=go.AddComponent<SnowPatch>();int index=i;
                patch.DepthScale=(x,w)=>{
                    float n=N(x*2.6f+index*1.7f,w*3.1f),grain=N(x*13+index*.8f,w*15);
                    float front=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.242f,-.175f+.075f*(1-n),w+.025f*(grain-.5f)));
                    float side=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.085f+.09f*n,1.21f-Mathf.Abs(x)));
                    return front*side*(.29f+.68f*n+.39f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.245f,w))+.15f*x);
                };
                patch.Configure(2.42f,.488f,depth,97);stairs[i]=patch;
            }
        }
        void OnDestroy(){foreach(var mesh in owned)if(mesh)Destroy(mesh);}
    }
}
