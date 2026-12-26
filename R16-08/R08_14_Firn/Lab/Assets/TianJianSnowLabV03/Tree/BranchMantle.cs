using System;
using System.Collections.Generic;
using UnityEngine;

namespace TianJian.SnowLabV3
{
    // Sample the projected stems and needles into a branch-local snow height field.
    // A clipped iso-contour leaves holes at unsupported gaps between individual fans.
    internal sealed class BranchMantle
    {
        internal readonly Mesh mesh;
        readonly PineMesh geometry = new PineMesh();
        readonly float[] height,support,weightedHeight,capacity,depth,depositRate,emptyField;
        readonly Vector3[] normals;
        readonly int nx,nz;
        readonly float x0,z0,cell,seed;
        internal float Mass {get; private set;}
        internal float Capacity {get; private set;}
        internal float Length {get; private set;}
        internal Vector3 Marker {get; private set;}
        internal Bounds StructuralBounds {get; private set;}
        const float Trace=.0045f;

        internal BranchMantle(List<Catchment> twigs,float detail,int variant)
        {
            seed=variant*.0717f;
            Bounds domain=new Bounds(twigs[0].a, Vector3.zero);
            foreach(var s in twigs){
                Vector3 fringe=new Vector3(s.width*1.5f,0,s.width*1.5f);
                domain.Encapsulate(s.a-fringe);domain.Encapsulate(s.a+fringe);
                domain.Encapsulate(s.b-fringe);domain.Encapsulate(s.b+fringe);
            }
            Length=Mathf.Max(.08f,Mathf.Max(domain.size.z,domain.size.x));
            cell=Mathf.Max(.012f,Length/detail);
            x0=domain.min.x-cell;z0=domain.min.z-cell;
            nx=Mathf.CeilToInt(domain.size.x/cell)+3;
            nz=Mathf.CeilToInt(domain.size.z/cell)+3;
            int n=nx*nz;
            height=new float[n];support=new float[n];weightedHeight=new float[n];capacity=new float[n];depth=new float[n];depositRate=new float[n];emptyField=new float[n];normals=new Vector3[n];
            for(int i=0;i<n;i++)emptyField[i]=-.043f;
            for(int i=0;i<n;i++)height[i]=float.NegativeInfinity;
            foreach(var s in twigs) Raster(s);
            for(int i=0;i<n;i++)if(support[i]>.0001f)
                height[i]=Mathf.Lerp(weightedHeight[i]/support[i],height[i],.41f);
            // A snow bridge follows the median level of a needle fan. A single upturned needle
            // can poke through the top without lifting a triangular spike in the entire bridge.
            var raw=(float[])height.Clone();
            int reach=Mathf.Clamp(Mathf.CeilToInt(.075f/cell),2,5);
            for(int z=0;z<nz;z++)for(int x=0;x<nx;x++){
                int id=z*nx+x;
                if(float.IsNegativeInfinity(raw[id])){height[id]=0;continue;}
                float sum=0,weight=0;
                for(int dz=-reach;dz<=reach;dz++)for(int dx=-reach;dx<=reach;dx++){
                    int xx=x+dx,zz=z+dz;
                    if(xx<0||xx>=nx||zz<0||zz>=nz)continue;
                    int j=zz*nx+xx;float val=raw[j];
                    if(float.IsNegativeInfinity(val)||Mathf.Abs(val-raw[id])>.105f)continue;
                    float spatial=1f-(dx*dx+dz*dz)/(float)((reach+1)*(reach+1));
                    if(spatial<=0)continue;
                    float w=spatial*spatial*Mathf.Clamp(support[j],.08f,2.1f);
                    sum+=val*w;weight+=w;
                }
                if(weight>0)height[id]=raw[id]+Mathf.Clamp(sum/weight-raw[id],-.050f,.021f);
            }
            mesh=new Mesh{name="Snow supported by branch and needle structure"};mesh.MarkDynamic();
        }
        void Raster(Catchment s)
        {
            var d=s.b-s.a;
            float norm=d.x*d.x+d.z*d.z;
            float r=s.width+cell*.31f,rr=r*r;
            int ax=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(s.a.x,s.b.x)-r-x0)/cell));
            int az=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(s.a.z,s.b.z)-r-z0)/cell));
            int bx=Mathf.Min(nx-1,Mathf.CeilToInt((Mathf.Max(s.a.x,s.b.x)+r-x0)/cell));
            int bz=Mathf.Min(nz-1,Mathf.CeilToInt((Mathf.Max(s.a.z,s.b.z)+r-z0)/cell));
            float slope=Mathf.Sqrt(norm)/Mathf.Max(.0001f,d.magnitude);
            for(int z=az;z<=bz;z++)for(int x=ax;x<=bx;x++){
                float px=x0+x*cell-s.a.x,pz=z0+z*cell-s.a.z;
                float t=Mathf.Clamp01((px*d.x+pz*d.z)/Mathf.Max(.000001f,norm));
                px-=t*d.x;pz-=t*d.z;
                float f=1-(px*px+pz*pz)/rr;
                if(f<=0)continue;
                int i=z*nx+x;
                float w=f*f*s.weight*(.27f+.73f*slope);
                float y=s.a.y+t*d.y+.004f*f;
                support[i]+=w;weightedHeight[i]+=w*y;
                height[i]=Mathf.Max(height[i],y);
            }
        }
        Vector3 Pos(int i) => new Vector3(x0+(i%nx)*cell,height[i],z0+(i/nx)*cell);
        internal void MapCanopy(Transform branch,Dictionary<Vector2Int,float> canopy)
        {
            for(int i=0;i<height.Length;i+=2){
                if(support[i]<.32f)continue;
                var world=branch.TransformPoint(Pos(i));
                var key=SkyKey(world);
                if(!canopy.TryGetValue(key,out float old)||world.y>old)canopy[key]=world.y;
            }
        }
        static Vector2Int SkyKey(Vector3 world) => new Vector2Int(Mathf.FloorToInt(world.x*3.4f),Mathf.FloorToInt(world.z*3.4f));
        internal void Fill(Transform branch,Dictionary<Vector2Int,float> canopy,Vector3 wind,bool bush)
        {
            float best=float.MaxValue;
            for(int i=0;i<height.Length;i++){
                if(support[i]<.015f)continue;
                Vector3 p=Pos(i),world=branch.TransformPoint(p);
                float shade=1;
                if(canopy.TryGetValue(SkyKey(world),out float above) && above>world.y+.23f)
                    shade=Mathf.Lerp(.54f,.80f,Mathf.Clamp01((above-world.y)/2.8f));
                float orientation=Vector3.Dot(branch.forward,wind.normalized);
                // Snow bridges close needles but leaves bare bark and open forks between separated sprays.
                // Exposure is fixed to the bough. A change in wind does not repaint its settled footprint.
                float exposurePatch=.70f*Mathf.PerlinNoise(p.x*3.1f+seed*.49f,p.z*2.7f+seed*1.17f)
                    +.30f*Mathf.PerlinNoise(p.x*10.1f+seed,p.z*7.9f);
                float threshold=.32f+1.00f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.24f,.72f,exposurePatch))
                    +.17f*(1-shade)+.095f*(1-orientation);
                float net=support[i]-threshold;
                emptyField[i]=Mathf.Clamp(net*.036f,-.062f,-.007f);
                float retained=Mathf.SmoothStep(0,1,Mathf.Clamp01(net/2.5f));
                float lumps=Mathf.PerlinNoise(p.x*5.2f+seed,p.z*4.1f+seed*.8f);
                float crust=Mathf.PerlinNoise(p.x*17.6f+seed,p.z*15.3f+seed);
                float feather=.52f+.47f*lumps+.13f*crust;
                float lee=.78f+.16f*orientation+.12f*Mathf.Sin(3.2f*p.z+seed);
                float thick=(bush?.043f:.084f)*Mathf.Clamp(Length/(bush?.73f:1.55f),.34f,1.17f);
                capacity[i]=thick*feather*retained*(.40f+.60f*shade)*lee;
                depositRate[i]=retained*shade;
            }
            // Round the thickness gradient over contiguous load-bearing needles only. Open
            // forks stay open. The support surface and the contact coordinates remain fixed.
            var initial=(float[])capacity.Clone();
            int radius=Mathf.Clamp(Mathf.CeilToInt(.048f/cell),1,4);
            for(int z=0;z<nz;z++)for(int x=0;x<nx;x++){
                int i=z*nx+x;if(initial[i]<=0)continue;
                float weight=0,total=0;
                for(int dz=-radius;dz<=radius;dz++)for(int dx=-radius;dx<=radius;dx++){
                    int xx=x+dx,zz=z+dz;if(xx<0||xx>=nx||zz<0||zz>=nz)continue;
                    int j=zz*nx+xx;
                    float w=Mathf.Max(0,1f-(dx*dx+dz*dz)/(float)((radius+1)*(radius+1)));
                    if(w<=0)continue;
                    if(initial[j]>0 && Mathf.Abs(height[j]-height[i])>.072f)continue;
                    weight+=w*w;total+=initial[j]*w*w;
                }
                float filtered=weight>0?total/weight:initial[i];
                depth[i]=capacity[i]=Mathf.Lerp(initial[i],filtered,.72f);
                if(depth[i]<Trace)continue;
                Capacity+=depth[i]*cell*cell;
                Vector3 p=Pos(i);float along=(p.z-z0)/Length;
                float score=Mathf.Abs(along-.70f)+Mathf.Abs(p.x)*.34f
                    +Mathf.Max(0,.040f-depth[i])*5f;
                if(score<best){best=score;Marker=p;}
            }
            Mass=Capacity;
            Refresh();
            StructuralBounds=mesh.bounds;
        }
        internal float Sample(Vector3 p)
        {
            int x=Mathf.RoundToInt((p.x-x0)/cell),z=Mathf.RoundToInt((p.z-z0)/cell);
            if(x<0||x>=nx||z<0||z>=nz)return 0;
            int i=z*nx+x;
            return capacity[i]>Trace?depth[i]/capacity[i]:0;
        }
        internal bool Nearest(Vector3 a,Vector3 b,float maxSq,out Vector3 hit,out float found)
        {
            hit=Vector3.zero;found=maxSq;
            Vector3 segment=b-a;
            float len=Mathf.Max(1e-8f,segment.sqrMagnitude);
            bool got=false;
            // Frozen structural positions also respond after their snow has been removed.
            for(int i=0;i<support.Length;i+=2){
                if(capacity[i]<Trace)continue;
                Vector3 p=Pos(i);
                var d=p-(a+Mathf.Clamp01(Vector3.Dot(p-a,segment)/len)*segment);
                if(d.sqrMagnitude>=found)continue;
                got=true;found=d.sqrMagnitude;hit=p;
            }
            return got;
        }
        internal float Break(Vector3 centre,float radius,float force,out Vector3 centroid)
        {
            float volume=0;centroid=Vector3.zero;
            for(int i=0;i<depth.Length;i++){
                if(depth[i]<=0 || capacity[i]<Trace)continue;
                Vector3 p=Pos(i);Vector3 delta=p-centre;
                float rough=.82f+.36f*Mathf.PerlinNoise(seed+p.x*10f,p.z*9.5f);
                float f=1-Mathf.Sqrt(delta.x*delta.x*1.19f+delta.y*delta.y*.52f+delta.z*delta.z*.75f)/(radius*rough);
                if(f<=0)continue;
                float lost=Mathf.Min(depth[i],capacity[i]*Mathf.Clamp01(f*3.7f)*force);
                depth[i]-=lost;
                float dv=lost*cell*cell;
                volume+=dv;centroid+=p*dv;
            }
            if(volume>1e-8f){centroid/=volume;Mass=Mathf.Max(0,Mass-volume);Refresh();}
            return volume;
        }
        internal void Snowfall(float metres)
        {
            if(metres<=0 || Mass>=Capacity-1e-7f)return;
            float added=0;
            for(int i=0;i<depth.Length;i++){
                if(capacity[i]<Trace)continue;
                float gain=Mathf.Min(capacity[i]-depth[i],metres*depositRate[i]);
                depth[i]+=gain;added+=gain;
            }
            if(added<=0)return;
            Mass=Mathf.Min(Capacity,Mass+added*cell*cell);
            Refresh();
        }

        struct Node {internal Vector3 p,n;internal float value;}
        readonly Node[] clipped=new Node[4];
        Node Top(int i)
        {
            Vector3 p=Pos(i);p.y+=depth[i]-.0025f;
            return new Node{p=p,n=normals[i],value=depth[i]>0?depth[i]-Trace:emptyField[i]-Trace};
        }
        void Face(Node a,Node b,Node c)
        {
            if(a.value<=0 && b.value<=0 && c.value<=0)return;
            int n=0;
            Cut(a,b,ref n);Cut(b,c,ref n);Cut(c,a,ref n);
            int start=geometry.pos.Count;
            for(int j=0;j<n;j++){
                var v=clipped[j];geometry.Vertex(v.p,v.n,new Vector2(v.p.x,v.p.z));
            }
            if(n>=3)geometry.Tri(start,start+1,start+2);
            if(n==4)geometry.Tri(start,start+2,start+3);
            int bottom=geometry.pos.Count;
            for(int j=0;j<n;j++){
                var v=clipped[j];var p=v.p-Vector3.up*(Mathf.Max(0,v.value)+Trace+.002f);
                geometry.Vertex(p,-v.n,new Vector2(p.x,p.z));
            }
            if(n>=3)geometry.Tri(bottom,bottom+2,bottom+1);
            if(n==4)geometry.Tri(bottom,bottom+3,bottom+2);
            for(int j=0;j<n;j++){
                int next=(j+1)%n;
                if(clipped[j].value==0 && clipped[next].value==0)
                    geometry.Quad(start+j,bottom+j,bottom+next,start+next);
            }
        }
        void Cut(Node a,Node b,ref int count)
        {
            if(a.value>0)clipped[count++]=a;
            if((a.value>0)==(b.value>0))return;
            float t=a.value/(a.value-b.value);
            Vector3 p=Vector3.Lerp(a.p,b.p,t);
            // Snow tapers down to the last needles instead of forming a suspended horizontal shelf.
            float y=a.value>0?a.p.y-a.value:b.p.y-b.value;
            p.y=Mathf.Clamp(p.y,y-.007f,y+.007f);
            clipped[count++]=new Node{p=p,n=Vector3.Slerp(a.n,b.n,t)};
        }
        float Neighbour(int i,int origin)
        {
            return support[i]>.12f?height[i]+depth[i]:height[origin]-.013f;
        }
        void Refresh()
        {
            geometry.Clear();
            for(int z=0;z<nz;z++)for(int x=0;x<nx;x++){
                int i=z*nx+x;
                float dx=Neighbour(z*nx+Mathf.Max(0,x-1),i)-Neighbour(z*nx+Mathf.Min(nx-1,x+1),i);
                float dz=Neighbour(Mathf.Max(0,z-1)*nx+x,i)-Neighbour(Mathf.Min(nz-1,z+1)*nx+x,i);
                normals[i]=new Vector3(dx,2*cell,dz).normalized;
            }
            for(int z=0;z<nz-1;z++)for(int x=0;x<nx-1;x++){
                int i=z*nx+x;
                var a=Top(i);var b=Top(i+nx);var c=Top(i+nx+1);var d=Top(i+1);
                Face(a,b,c);Face(a,c,d);
            }
            geometry.Write(mesh);
        }
    }
}
