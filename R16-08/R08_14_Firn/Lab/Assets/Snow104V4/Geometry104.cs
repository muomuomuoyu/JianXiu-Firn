using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using static JianXiu.Snow104.Snapshot104;

namespace JianXiu.Snow104
{
    internal sealed class Geometry104
    {
        readonly Snapshot104 f;
        readonly Inspection104 view;
        readonly List<UnityEngine.Object> owned;
        readonly List<Vector3> verts=new List<Vector3>(180000);
        readonly List<int> tris=new List<int>(270000);
        Layer[] col=new Layer[48];
        Material[] palette;
        Material snow,ink;
        Material Make(string label,Color color,float gloss){
            var m=new Material(view.lit){name=label,hideFlags=HideFlags.HideAndDontSave};
            owned.Add(m);m.SetColor("_BaseColor",color);m.SetFloat("_Smoothness",gloss);
            m.SetFloat("_DoubleSidedEnable",1);HDMaterial.ValidateMaterial(m);return m;
        }
        Mesh MeshOf(string label){
            var mesh=new Mesh{name=label,indexFormat=IndexFormat.UInt32,hideFlags=HideFlags.HideAndDontSave};
            owned.Add(mesh);mesh.SetVertices(verts);verts.Clear();return mesh;
        }
        void Show(Transform parent,Mesh mesh,Material[] materials,bool cast=false){
            var obj=new GameObject(mesh.name){hideFlags=HideFlags.HideAndDontSave};
            obj.transform.SetParent(parent,false);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            view.triangles+=(int)mesh.GetIndexCount(0)/3;
            for(int k=1;k<mesh.subMeshCount;k++)view.triangles+=(int)mesh.GetIndexCount(k)/3;
            mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=obj.AddComponent<MeshRenderer>();r.sharedMaterials=materials;
            r.shadowCastingMode=cast?ShadowCastingMode.On:ShadowCastingMode.Off;
        }
        void Flush(Transform group,Material mat,string label){
            if(verts.Count==0)return;
            var mesh=MeshOf(label);mesh.SetTriangles(tris,0);tris.Clear();
            Show(group,mesh,new[]{mat});
        }
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d){
            int i=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);verts.Add(d);
            tris.Add(i);tris.Add(i+1);tris.Add(i+2);tris.Add(i);tris.Add(i+2);tris.Add(i+3);
        }
        List<int>[] Groups(){
            var g=new List<int>[palette.Length];for(int k=0;k<g.Length;k++)g[k]=new List<int>();return g;
        }
        void Multi(Transform group,List<int>[] g,string label,bool cast){
            Mesh mesh=MeshOf(label);mesh.subMeshCount=g.Length;
            for(int k=0;k<g.Length;k++)mesh.SetTriangles(g[k],k,false);
            Show(group,mesh,palette,cast);
        }
        internal Abb104 abb;
        void Building(Transform parent){
            if(view.abbGeometry)abb=new Abb104(view,owned,parent,palette);
            else DisplayMesh(parent);
            Ground(parent);
        }
        void DisplayMesh(Transform parent){
            var g=Groups();
            for(int k=0;k<f.position.Length;k+=3)verts.Add(World(f.position[k],f.position[k+1],f.position[k+2]));
            for(int k=0;k<f.index.Length;k+=3){
                var t=g[f.material[k/3]];t.Add(f.index[k]);t.Add(f.index[k+2]);t.Add(f.index[k+1]);
            }
            Multi(parent,g,"104 · 迎泽式藏经阁 / model104.bin",true);
        }
        void Ground(Transform parent){
            double x=f.x0,y=f.y0,r=x+f.nx*f.dx,b=y+f.ny*f.dx;
            Quad(World(x,y,0),World(x,b,0),World(r,b,0),World(r,y,0));Flush(parent,palette[0],"Ground");
        }
        // Close only exposed material. Compare intervals across the footprint edge, never
        // bridge a void to the higher roof or pull the snow bed down to the display mesh.
        Layer[] neighbor=new Layer[48];
        void Rim(Layer a,double x,double y,double u,double v,Vector3 from,Vector3 to){
            const double eps=.000001;
            double X=x+u,Y=y+v,dx=Math.Sign(u)*eps,dy=Math.Sign(v)*eps;
            double lo=a.Bed(u,v),hi=a.Surface(f,X,Y,lo);
            if(hi<=lo)return;
            int n=f.Column(X+dx,Y+dy,ref neighbor);
            double l=a.Bed(u-v,v+u),r=a.Bed(u+v,v-u);
            for(int i=0;i<n;i++){
                var b=neighbor[i];if(b.bottom>=hi)break;
                var bed=b.Bed(-dx,-dy);
                double z=b.Surface(f,X,Y,bed);
                if(z<=lo)continue;
                if(z>=hi-.00005)return;
                double left=b.Bed(-dx-v,-dy+u),right=b.Bed(-dx+v,-dy-u);
                l=Math.Max(l,b.Surface(f,X-v,Y+u,left));
                r=Math.Max(r,b.Surface(f,X+v,Y-u,right));
            }
            var lowFrom=from;lowFrom.y=Math.Min(from.y,(float)l);
            var lowTo=to;lowTo.y=Math.Min(to.y,(float)r);
            if(lowFrom.y<from.y||lowTo.y<to.y)Quad(from,lowFrom,lowTo,to);
        }
        void Footprint(double x,double y,double size){
            int n=f.Column(x,y,ref col);double h=size*.5;
            for(int k=0;k<n;k++){
                var a=col[k];if(!a.holder||a.id<0)continue;
                double z=a.Surface(f,x,y,a.z);
                if(z<=a.z)continue;
                // Keep each measured support independent, even across a tile lip.
                Vector3 Corner(double u,double v){
                    double bed=a.Bed(u,v);return World(x+u,y+v,a.Surface(f,x+u,y+v,bed));
                }
                var sw=Corner(-h,-h);var nw=Corner(-h,h);var ne=Corner(h,h);var se=Corner(h,-h);
                Quad(sw,nw,ne,se);
                Rim(a,x,y,-h,0,sw,nw);Rim(a,x,y,0,h,nw,ne);
                Rim(a,x,y,h,0,ne,se);Rim(a,x,y,0,-h,se,sw);
                view.wetPatches++;
            }
        }
        void Roof(Transform parent){
            for(int j=0;j<f.ny;j++)for(int i=0;i<f.nx;i++){
                double x=f.x0+i*f.dx,y=f.y0+j*f.dx;
                bool ground=f.Divisions(i,j,0,0)==0;
                int sub=ground?1:f.sub;
                for(int v=0;v<sub;v++)for(int u=0;u<sub;u++){
                    int div=ground?6:f.Divisions(i,j,u,v);
                    double step=(ground?f.dx:f.pitch)/div;
                    for(int b=0;b<div;b++)for(int a=0;a<div;a++)
                        Footprint(x+u*f.pitch+(a+.5)*step,y+v*f.pitch+(b+.5)*step,step);
                }
                if(verts.Count>180000)Flush(parent,snow,"Wet stock · 1×");
            }
            Flush(parent,snow,"Wet stock · 1×");
        }
        Mesh currentSlice;
        internal void RefreshSlice()=>Section(view.section,view.slice,true);
        void Section(Transform structure,Transform cover,bool onlyCover=false){
            var g=Groups();
            // Each cross-section is a filled interval, with the source triangle cuts drawn over it.
            double zCut=0;int j=(int)Math.Floor((zCut-f.y0)/f.dx);
            int v=(int)Math.Floor((zCut-(f.y0+j*f.dx))/f.pitch);
            for(int pass=onlyCover?1:0;pass<2;pass++){
                for(int u=0;u<f.nx*f.sub;u++){
                    int div=Math.Max(1,f.Divisions(u/f.sub,j,u%f.sub,v));
                    double w=f.pitch/div;
                    for(int b=0;b<div;b++){
                        double x=f.x0+u*f.pitch+(b+.5)*w,h=w*.5;
                        int n=f.Column(x,zCut,ref col);
                        for(int k=0;k<n;k++){
                            var a=col[k];double l=a.Bed(-h,0),r=a.Bed(h,0);
                            if(pass==0){
                                Quad(World(x-h,0,a.bottom),World(x-h,0,l),World(x+h,0,r),World(x+h,0,a.bottom));
                                g[a.id<0?0:f.donorMat[a.id]].AddRange(tris);tris.Clear();
                            }else{
                                double lt=a.Surface(f,x-h,zCut,l),rt=a.Surface(f,x+h,zCut,r);
                                if(lt>l||rt>r)Quad(World(x-h,-.012,l),World(x-h,-.012,lt),World(x+h,-.012,rt),World(x+h,-.012,r));
                            }
                        }
                    }
                }
                if(pass==0)Multi(structure,g,"Y = 0 · support intervals",false);
                else if(f.live==null)Flush(cover,snow,"Y = 0 · vertical snow depth");
                else{
                    if(!currentSlice){
                        currentSlice=new Mesh{name="v4 live cross section",indexFormat=IndexFormat.UInt32};
                        owned.Add(currentSlice);currentSlice.MarkDynamic();
                        cover.gameObject.AddComponent<MeshFilter>().sharedMesh=currentSlice;
                        cover.gameObject.AddComponent<MeshRenderer>().sharedMaterial=snow;
                    }
                    currentSlice.Clear();currentSlice.SetVertices(verts);currentSlice.SetTriangles(tris,0);currentSlice.RecalculateNormals();
                    verts.Clear();tris.Clear();
                }
            }
            if(onlyCover)return;
            for(int i=0;i<f.lines.Length;i+=4){
                Vector3 p=World(f.lines[i],-.006,f.lines[i+1]),q=World(f.lines[i+2],-.006,f.lines[i+3]);
                Vector3 offset=Vector3.Cross(q-p,Vector3.forward).normalized*.0032f;
                Quad(p-offset,p+offset,q+offset,q-offset);
            }
            Flush(structure,ink,"Original triangle cut");
            Quad(new Vector3(-32,-12,2),new Vector3(-32,32,2),new Vector3(32,32,2),new Vector3(32,-12,2));
            Flush(structure,Make("Section backing",new Color(.12f,.19f,.24f),.03f),"Section backing");
        }
        void Air(Transform group){
            for(int i=0;i<f.parcels.Length;i++){
                var p=f.parcels[i];
                float s=Mathf.Clamp(.014f*Mathf.Pow((float)f.parcelKg[i],1f/3f),.0045f,.025f);
                Vector3 u=Vector3.right*s,v=Vector3.up*s,w=Vector3.forward*s;
                Quad(p-u,p+v,p+u,p-v);Quad(p-w,p+v,p+w,p-v);
            }
            Flush(group,snow,"120 s · parcel centres");
        }
        public Geometry104(Inspection104 owner,List<UnityEngine.Object> objects){
            view=owner;owned=objects;f=view.frame;
            palette=new Material[f.names.Length];
            for(int k=0;k<palette.Length;k++)palette[k]=Make(f.names[k],f.colors[k],k>=24&&k<=27?.52f:.26f);
            snow=Make("Snow · 1×",new Color(.89f,.94f,.98f),.25f);
            ink=Make("Cut",new Color(.66f,.73f,.72f),.06f);
            Building(view.house);
            if(f.live==null){Roof(view.snow);Air(view.air);}
            Section(view.section,view.slice);
        }
    }
}