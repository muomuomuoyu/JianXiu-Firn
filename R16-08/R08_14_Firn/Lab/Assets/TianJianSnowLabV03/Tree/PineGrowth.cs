using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    internal sealed class PineMesh
    {
        internal readonly List<Vector3> pos = new List<Vector3>();
        internal readonly List<Vector3> normals = new List<Vector3>();
        internal readonly List<Vector2> uv = new List<Vector2>();
        internal readonly List<int> indices = new List<int>();

        internal int Vertex(Vector3 p, Vector3 normal, Vector2 tex)
        {
            int id = pos.Count;
            pos.Add(p); normals.Add(normal); uv.Add(tex);
            return id;
        }
        internal void Tri(int a,int b,int c)
        {
            indices.Add(a); indices.Add(b); indices.Add(c);
        }
        internal void Quad(int a,int b,int c,int d) { Tri(a,b,c); Tri(a,c,d); }
        internal void Clear() { pos.Clear(); normals.Clear(); uv.Clear(); indices.Clear(); }
        internal void Write(Mesh mesh)
        {
            mesh.Clear();
            if(pos.Count>65534) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(pos); mesh.SetNormals(normals); mesh.SetUVs(0,uv); mesh.SetTriangles(indices,0);
            mesh.RecalculateBounds();
        }
        internal void Wood(Vector3[] p,float[] radii,int sides,float phase)
        {
            int start=pos.Count;
            for(int j=0;j<p.Length;j++)
            {
                var forward=(p[Mathf.Min(j+1,p.Length-1)]-p[Mathf.Max(0,j-1)]).normalized;
                var side=Vector3.Cross(Mathf.Abs(forward.y)>.9f?Vector3.forward:Vector3.up,forward).normalized;
                var up=Vector3.Cross(forward,side);
                for(int k=0;k<sides;k++)
                {
                    float a=2*Mathf.PI*k/sides;
                    var n=(side*Mathf.Cos(a)+up*Mathf.Sin(a)).normalized;
                    float r=radii[j]*(1+.07f*Mathf.Sin(a*3+phase)+.055f*Mathf.Sin(7*a+j*.41f));
                    Vertex(p[j]+n*r,n,new Vector2((float)k/sides,j*.34f));
                    if(j==0)continue;
                    int i=start+(j-1)*sides+k, next=start+(j-1)*sides+(k+1)%sides;
                    Quad(i,next,next+sides,i+sides);
                }
            }
        }
        internal void Needle(Vector3 basePoint, Vector3 tip, Vector3 facing,float width)
        {
            var axis=(tip-basePoint).normalized;
            var side=Vector3.Cross(axis,facing).normalized;
            if(side.sqrMagnitude<.1f) side=Vector3.Cross(axis,Vector3.right).normalized;
            var n=Vector3.Cross(side,axis).normalized;
            Vector3 middle=Vector3.Lerp(basePoint,tip,.45f)+facing*(tip-basePoint).magnitude*.08f;
            int k=pos.Count;
            Vertex(basePoint-side*width*.42f,n,new Vector2(0,0)); Vertex(basePoint+side*width*.42f,n,new Vector2(1,0));
            Vertex(middle-side*width,n,new Vector2(0,.45f)); Vertex(middle+side*width,n,new Vector2(1,.45f));
            Vertex(tip,n,new Vector2(.5f,1));
            Tri(k,k+2,k+1); Tri(k+1,k+2,k+3); Tri(k+2,k+4,k+3);
            // Closed needles remain legible as the shoot turns over on rebound.
            Tri(k+1,k+2,k); Tri(k+3,k+2,k+1); Tri(k+3,k+4,k+2);
        }
    }

    internal struct Catchment
    {
        internal Vector3 a,b;
        internal float width,weight;
        internal Catchment(Vector3 a,Vector3 b,float width,float weight)
        {this.a=a;this.b=b;this.width=width;this.weight=weight;}
    }

    internal static class PineGrowth
    {
        static float Range(System.Random rng,float low,float high) => Mathf.Lerp(low,high,(float)rng.NextDouble());
        internal static Vector3 Heart(float t,float h) => h*new Vector3(.033f*Mathf.Sin(4.2f*t)-.064f*t*t,t,.031f*t*t);
        internal static PineMesh Trunk(float height, bool bush)
        {
            var mesh=new PineMesh();
            int sides=bush?10:21,n=bush?8:16;
            var points=new Vector3[n]; var radii=new float[n];
            for(int i=0;i<n;i++){
                float t=i/(n-1f);
                points[i]=Heart(t,height);
                radii[i]=height*(bush?.039f:.034f)*Mathf.Pow(1.001f-t,.78f)*(1+.45f*Mathf.Exp(-16*t));
            }
            mesh.Wood(points,radii,sides,.4f);
            return mesh;
        }

        // Every fork and needle spray contributes a vertical catchment at its real geometry.
        // Windward leeward asymmetry and crown occlusion are applied later when snowfall lands.
        internal static void Bough(float length,bool bush,bool detail,int seed,PineMesh wood,PineMesh needles,List<Catchment> supports)
        {
            var r=new System.Random(seed);
            float sweep=Range(r,-.12f,.18f),droop=Range(r,.049f,.12f),lift=bush?.22f:Range(r,.045f,.11f);
            Vector3 Spine(float t) => length*new Vector3(sweep*t*t+.016f*Mathf.Sin(7*t),-droop*Mathf.Sin(t*2.7f)+lift*t*t,t);
            int steps=12;
            var spine=new Vector3[steps];var radii=new float[steps];
            for(int i=0;i<steps;i++){
                float t=i/(steps-1f);
                spine[i]=Spine(t);radii[i]=length*.021f*Mathf.Pow(1.012f-t,.80f);
                if(i>0) supports.Add(new Catchment(spine[i-1]+Vector3.up*radii[i-1],spine[i]+Vector3.up*radii[i],radii[i-1]*1.18f+.005f,.70f));
            }
            wood.Wood(spine,radii,7,.54f);
            int pairs=detail?(bush?8:10):(bush?5:6);
            for(int i=0;i<pairs;i++)for(int s=-1;s<=1;s+=2){
                float t=(i+Range(r,.17f,.91f))/(pairs+.37f);
                if(i==0 && r.NextDouble()<.35)continue;
                Vector3 root=Spine(t);
                float size=length*Mathf.Lerp(.29f,.07f,t)*Range(r,.72f,1.36f);
                var axis=new Vector3(s*Range(r,.68f,1.13f),Range(r,-.27f,.11f),Range(r,.33f,.98f)).normalized;
                var mid=root+size*(axis*.57f+Vector3.down*.068f);
                var tip=root+size*(axis+Vector3.up*Range(r,.02f,.22f));
                wood.Wood(new[]{root,mid,tip},new[]{size*.033f,size*.017f,size*.004f},5,i*.74f);
                Spray(mid,tip,size*.35f,detail,r,needles,supports);
                var flank=Vector3.Cross(Vector3.up,axis).normalized;
                int buds=detail?4:2;
                for(int j=0;j<buds;j++)for(int k=-1;k<=1;k+=2){
                    float u=(j+Range(r,.1f,.9f))/(buds+.3f);
                    var foot=u<.57f?Vector3.Lerp(root,mid,u/.57f):Vector3.Lerp(mid,tip,(u-.57f)/.43f);
                    var twigLen=size*Mathf.Lerp(.57f,.23f,u)*Range(r,.76f,1.2f);
                    var direction=(axis*Range(r,.7f,1f)+k*flank*Range(r,.59f,1.02f)+Vector3.up*Range(r,-.36f,.25f)).normalized;
                    var tiplet=foot+twigLen*direction;
                    wood.Wood(new[]{foot,tiplet},new[]{size*.008f,size*.0018f},3,j);
                    Spray(foot,tiplet,Mathf.Min(length*.076f,twigLen*.8f),detail,r,needles,supports);
                }
            }
        }

        static void Spray(Vector3 foot,Vector3 tip,float needleSize,bool detail,System.Random rng,PineMesh needles,List<Catchment> supports)
        {
            Vector3 stem=tip-foot,axis=stem.normalized;
            Vector3 side=Vector3.Cross(Vector3.up,axis).normalized,up=Vector3.Cross(axis,side);
            supports.Add(new Catchment(foot,tip,needleSize*.39f,.66f));
            int spirals=detail?7:4;
            float rotation=Range(rng,0,6.28f);
            for(int k=0;k<spirals;k++){
                float t=(k+Range(rng,.0f,.35f))/(spirals+.2f);
                var basePoint=foot+stem*t;
                for(int m=0;m<3;m++){
                    float a=rotation+k*2.39996f+m*2.0944f;
                    Vector3 fan=side*Mathf.Cos(a)+up*Mathf.Sin(a);
                    float length=needleSize*Range(rng,.55f,1.20f)*Mathf.Lerp(1,.72f,t);
                    var end=basePoint+length*(axis*.70f+fan*.82f).normalized+Vector3.down*(length*.055f);
                    needles.Needle(basePoint,end,fan,length*.029f);
                    // The upper sprays catch snow up to the actual needles, including beyond a twig's tip.
                    if(fan.y>.03f && (k&1)==0)
                        supports.Add(new Catchment(basePoint,end,Mathf.Max(.010f,needleSize*.24f),.42f));
                }
            }
        }
    }
}

