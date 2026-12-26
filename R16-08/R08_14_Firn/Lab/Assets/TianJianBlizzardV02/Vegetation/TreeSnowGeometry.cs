using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.BlizzardV02
{
    // Branch-local coordinates: +Z along the wood, +Y toward the sky.
    internal static class TreeSnowGeometry
    {
        internal struct Pillow
        {
            public Vector3 seat;
            public int firstVertex, vertexCount;
        }

        internal sealed class Geometry
        {
            internal readonly List<Vector3> vertices = new List<Vector3>();
            internal readonly List<int>[] faces;
            internal readonly List<Pillow> pillows = new List<Pillow>();
            internal Geometry(int slots)
            {
                faces = new List<int>[slots];
                for (int i=0; i<slots; i++) faces[i]=new List<int>();
            }
            internal void Append(Geometry part, Matrix4x4 matrix, int firstSlot=0)
            {
                int start=vertices.Count;
                foreach (var v in part.vertices) vertices.Add(matrix.MultiplyPoint3x4(v));
                for(int s=0;s<part.faces.Length;s++)
                    foreach(var index in part.faces[s]) faces[s+firstSlot].Add(index+start);
            }
            internal Mesh Mesh(string name)
            {
                var result=new Mesh {name=name, indexFormat=vertices.Count>65534 ? IndexFormat.UInt32 : IndexFormat.UInt16};
                result.SetVertices(vertices); result.subMeshCount=faces.Length;
                for (int s=0;s<faces.Length;s++) result.SetTriangles(faces[s],s,false);
                result.RecalculateBounds(); result.RecalculateNormals();
                return result;
            }
            internal void Quad(int s,int a,int b,int c,int d)
            {
                var ix=faces[s];
                ix.Add(a);ix.Add(b);ix.Add(c);ix.Add(a);ix.Add(c);ix.Add(d);
            }
        }
        internal struct Limb
        {
            public Vector3 root;
            public Quaternion rotation;
            public float span,droop,bend,lift;
        }
        static float R(System.Random r,float a,float b) => Mathf.Lerp(a,b,(float)r.NextDouble());
        static Vector3 Heart(float t,float height) =>
            new Vector3(-height*.047f*t*t+Mathf.Sin(t*5f)*height*.015f, height*t, height*.035f*t*t);
        internal static Geometry Trunk(float height, bool dwarf)
        {
            var g=new Geometry(1);
            var points=new Vector3[12];
            var radii=new float[12];
            for(int i=0;i<points.Length;i++) {
                float t=i/(points.Length-1f);
                points[i]=Heart(t,dwarf?height*.72f:height);
                radii[i]=height*(dwarf?.027f:.035f)*Mathf.Pow(1.001f-t,.76f)*(1+.46f*Mathf.Exp(-t*18));
            }
            Tube(g,points,radii,9,0);
            return g;
        }
        internal static Limb[] Limbs(float h, bool dwarf,bool detailed,System.Random r)
        {
            int n=dwarf ? (detailed?16:9) : (detailed?31:18);
            var limbs=new Limb[n];
            float initial=R(r,0,360);
            for(int i=0;i<n;i++) {
                float t=(i+R(r,-.22f,.22f))/(n+.5f);
                float fraction=dwarf ? .13f+.74f*t : .19f+.775f*t;
                float len=(dwarf?1.18f:.52f)*h*Mathf.Pow(1.06f-t,.64f)*R(r,.65f,1.10f);
                float az=initial+i*137.51f+R(r,-17f,17f);
                if(detailed && i==0) { az=dwarf?-91:90; fraction=dwarf?.44f:.30f; len=dwarf?1.18f:2.55f; }
                if(detailed && !dwarf && i==1) { az=100; fraction=.465f;len=2.2f; }
                if(detailed && !dwarf && i==2) { az=70; fraction=.22f;len=2.32f; }
                limbs[i]=new Limb { root=Heart(fraction,dwarf?h*.72f:h),rotation=Quaternion.Euler(0,az,0),
                    span=len,droop=R(r,.07f,.20f),bend=R(r,-.13f,.13f),lift=dwarf?R(r,.16f,.34f):0f };
            }
            return limbs;
        }
        static Vector3 Backbone(Limb b,float t)
        {
            return b.span*new Vector3(b.bend*t*t,
                -.25f*Mathf.Sin(t*Mathf.PI*.88f)*b.droop*4.4f + .055f*t*t+b.lift*Mathf.Sin(t*2.15f), t);
        }
        static Vector3 Along(Limb b,float t) => (Backbone(b,t+.01f)-Backbone(b,t)).normalized;
        internal static void Bough(Limb b, bool detailed, System.Random r, out Geometry foliage,out Geometry load)
        {
            foliage=new Geometry(3); load=new Geometry(1);
            var points=new Vector3[6];
            var radii=new float[points.Length];
            for(int i=0;i<points.Length;i++) {
                float t=i/(points.Length-1f);points[i]=Backbone(b,t);radii[i]=b.span*.025f*(1-.96f*t);
            }
            Tube(foliage,points,radii,detailed?6:4,0);
            int pairs=detailed?8:4;
            for(int i=0;i<pairs;i++) {
                for(int sign=-1;sign<=1;sign+=2) {
                    float t=(i+R(r,.25f,.85f))/(pairs+.5f);
                    Vector3 origin=Backbone(b,t);
                    float length=b.span*Mathf.Lerp(.35f,.13f,t)*R(r,.78f,1.28f);
                    Vector3 axis=(new Vector3(sign*R(r,.53f,.93f),R(r,-.25f,.17f),R(r,.45f,.85f))).normalized;
                    Vector3 fork=origin+axis*length*.58f+Vector3.down*length*.08f;
                    Vector3 tip=origin+axis*length+Vector3.up*length*R(r,.02f,.19f);
                    NeedleSpray(foliage,origin,fork,tip,length,r,detailed);
                    if(detailed && i<pairs-1) {
                        Vector3 twig=(axis+new Vector3(sign*R(r,.5f,1.2f),-.35f,-.2f)).normalized*length*.71f;
                        NeedleSpray(foliage,fork,fork+twig*.5f,fork+twig,length*.57f,r,true);
                        if(i%2==0) {
                            Vector3 fringe=Vector3.Lerp(fork,tip,.45f);
                            Vector3 sideShoot=(axis+new Vector3(-sign*.70f,-.63f,.12f)).normalized*length*.54f;
                            NeedleSpray(foliage,fringe,fringe+sideShoot*.45f,fringe+sideShoot,length*.49f,r,true);
                        }
                    }
                    // Snow bridges the upward-facing forks, with gaps between the unsupported tips.
                    if(t<.88f && r.NextDouble()<(detailed?.54f:.70f)) {
                        Vector3 along=(tip-origin).normalized;
                        Vector3 mid=Vector3.Lerp(origin,tip,R(r,.30f,.51f))+Vector3.up*b.span*.021f;
                        PillowMesh(load,mid,along,length*R(r,.64f,.99f),
                            Mathf.Max(.021f,length*R(r,.18f,.31f)),Mathf.Max(.022f,length*R(r,.17f,.27f)),r,detailed);
                    }
                }
            }
            // Broken central shelves expose patches of bark between the heavier deposits.
            int pockets=3;
            for(int i=0;i<pockets;i++) {
                float t=(i+R(r,.42f,.67f))/(pockets+.22f);
                Vector3 seat=Backbone(b,t)+Vector3.up*b.span*.031f;
                PillowMesh(load,seat,Along(b,t),b.span*R(r,.22f,.34f),
                    b.span*R(r,.070f,.113f)*(1-.44f*t),b.span*R(r,.065f,.104f)*(1-.38f*t),r,detailed);
            }
        }
        static void NeedleSpray(Geometry g,Vector3 start,Vector3 middle,Vector3 tip,float len,System.Random r,bool fine)
        {
            int n=fine?13:5;
            Vector3 axis=(tip-start).normalized;
            Vector3 flank=Vector3.Cross(Vector3.up,axis).normalized;
            Vector3 across=Vector3.Cross(axis,flank);
            if(fine)Tube(g,new[]{start,middle,tip},new[]{len*.021f,len*.012f,len*.003f},4,1);
            for(int i=0;i<n;i++) {
                float t=(i+R(r,.0f,.35f))/n;
                Vector3 foot=t<.54f? Vector3.Lerp(start,middle,t/.54f):Vector3.Lerp(middle,tip,(t-.54f)/.46f);
                int count=fine?4:3;
                float phase=i*2.4f+R(r,-.25f,.25f);
                for(int side=0;side<count;side++) {
                    float a=side*2*Mathf.PI/count+phase;
                    float length=len*R(r,.22f,.43f)*Mathf.Lerp(1,.61f,t);
                    Vector3 outward=flank*Mathf.Cos(a)+across*Mathf.Sin(a);
                    Vector3 dir=(axis*R(r,.48f,.78f)+outward*R(r,.52f,.87f)).normalized;
                    float width=len*(fine?.014f:.041f)*R(r,.7f,1.14f);
                    Needle(g,foot,dir,outward,length,width,r.NextDouble()<.29f?2:1);
                }
            }
        }
        // Slender, curved fascicles with most of their visible width along the shaft. Four whorled
        // shoots around a stem leave a layered dark fringe below a snow load, even against bright fog.
        static void Needle(Geometry g,Vector3 a,Vector3 axis,Vector3 outward,float length,float width,int slot)
        {
            Vector3 side=Vector3.Cross(Vector3.up,axis).normalized*width;
            Vector3 mid=a+axis*length*.46f+outward*length*.075f;
            Vector3 bladeTip=a+axis*length+Vector3.down*length*.10f;
            int i=g.vertices.Count;
            g.vertices.Add(a-side*.52f);g.vertices.Add(a+side*.52f);
            g.vertices.Add(mid-side);g.vertices.Add(mid+Vector3.up*width*.78f);g.vertices.Add(mid+side);
            g.vertices.Add(bladeTip);
            var f=g.faces[slot];
            f.Add(i);f.Add(i+2);f.Add(i+3);f.Add(i);f.Add(i+3);f.Add(i+1);
            f.Add(i+1);f.Add(i+3);f.Add(i+4);f.Add(i+2);f.Add(i+5);f.Add(i+3);
            f.Add(i+3);f.Add(i+5);f.Add(i+4);g.Quad(slot,i+1,i+4,i+2,i);f.Add(i+4);f.Add(i+5);f.Add(i+2);
        }
        static void Tube(Geometry g,Vector3[] pts,float[] widths,int sides,int slot)
        {
            int baseIndex=g.vertices.Count;
            for(int i=0;i<pts.Length;i++) {
                Vector3 axis=(pts[Mathf.Min(pts.Length-1,i+1)]-pts[Mathf.Max(0,i-1)]).normalized;
                Vector3 side=Vector3.Cross(Mathf.Abs(axis.y)>.9f?Vector3.right:Vector3.up,axis).normalized;
                Vector3 up=Vector3.Cross(axis,side);
                for(int s=0;s<sides;s++) {
                    float a=s*Mathf.PI*2/sides;
                    float radius=widths[i]*(1+.075f*Mathf.Sin(s*7.7f+i*.21f));
                    g.vertices.Add(pts[i]+radius*(side*Mathf.Cos(a)+up*Mathf.Sin(a)));
                    if(i==0) continue;
                    int old=baseIndex+(i-1)*sides, now=old+sides, next=(s+1)%sides;
                    g.Quad(slot,old+s,old+next,now+next,now+s);
                }
            }
        }
        static void PillowMesh(Geometry g,Vector3 seat,Vector3 axis,float length,float width,float depth,System.Random r,bool fine)
        {
            int start=g.vertices.Count,sides=fine?18:9;
            axis=Vector3.ProjectOnPlane(axis,Vector3.up).normalized;
            Vector3 side=Vector3.Cross(Vector3.up,axis).normalized;
            float phase=R(r,0,6), skew=R(r,-.20f,.30f);
            width=Mathf.Max(width,length*.255f);
            depth=Mathf.Max(depth,length*.205f);
            // From the underside up to the summit. The overhanging round lip and shallow basins
            // between lobes are part of the silhouette, independent of the lighting normal.
            float[] ring={.015f,.58f,.91f,1f,.88f,.66f,.40f,.17f,.012f};
            float[] crest={-.33f,-.27f,-.08f,.18f,.47f,.71f,.91f,1f,1.035f};
            for(int j=0;j<ring.Length;j++) {
                float radius=ring[j],z=crest[j];
                for(int k=0;k<sides;k++) {
                    float a=(float)k/sides*Mathf.PI*2;
                    float edge=1+.15f*Mathf.Sin(3*a+phase)+.085f*Mathf.Cos(2*a-phase*.7f)+.055f*Mathf.Sin(5*a+phase*.6f);
                    float x=radius*Mathf.Cos(a)*edge;
                    float along=radius*Mathf.Sin(a)*edge;
                    float drift=.16f*radius*Mathf.Cos(2*a+phase);
                    float y=depth*(z+drift+skew*x-.17f*along);
                    g.vertices.Add(seat+side*width*(x-.16f*(1-radius))+axis*(length*.53f)*(along+.08f*(1-radius))+Vector3.up*y);
                    if(j==0) continue;
                    int old=start+(j-1)*sides, now=old+sides, next=(k+1)%sides;
                    g.Quad(0,old+k,now+k,now+next,old+next);
                }
            }
            g.pillows.Add(new Pillow{seat=seat,firstVertex=start,vertexCount=g.vertices.Count-start});
        }
    }
}
