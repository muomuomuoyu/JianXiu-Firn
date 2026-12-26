using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    [DisallowMultipleComponent,RequireComponent(typeof(MeshFilter),typeof(MeshRenderer))]
    public sealed class SnowPatch : MonoBehaviour
    {
        [StructLayout(LayoutKind.Sequential)] struct Vertex { public Vector3 p,n; public Vector4 tan; public Color32 state; }
        static readonly VertexAttributeDescriptor[] layout={
            new VertexAttributeDescriptor(VertexAttribute.Position,VertexAttributeFormat.Float32,3),
            new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.Float32,3),
            new VertexAttributeDescriptor(VertexAttribute.Tangent,VertexAttributeFormat.Float32,4),
            new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.UNorm8,4)};
        const MeshUpdateFlags Fast=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices|MeshUpdateFlags.DontNotifyMeshUsers;
        int nx,nz,x0,x1,z0,z1;
        float width,length,depth,sx,sz;
        Vertex[] vertices;
        float[] natural,h,compactionDepth,packing,fracture,crust,rimWeight;
        Mesh mesh;
        public float Width=>width;
        public float Length=>length;
        public float Depth=>depth;
        public int Writes {get;private set;}
        public float DisplacedVolume {get;private set;}
        public float RimVolume {get;private set;}
        public float DepositedMass {get;private set;}
        public bool BatchUploads {get;set;}=true;
        public System.Func<float,float,float> DepthScale;
        public int Uploads {get;private set;}
        public void Configure(float width,float length,float depth,int resolution)
        {
            this.width=Mathf.Max(.08f,width);this.length=Mathf.Max(.08f,length);this.depth=Mathf.Max(.004f,depth);
            int cells=Mathf.Clamp(resolution,12,513)-1;
            float longest=Mathf.Max(this.width,this.length);
            nx=Mathf.Max(6,Mathf.RoundToInt(cells*this.width/longest))+1;
            nz=Mathf.Max(6,Mathf.RoundToInt(cells*this.length/longest))+1;
            sx=this.width/(nx-1);sz=this.length/(nz-1);
            int count=nx*nz;
            vertices=new Vertex[count];natural=new float[count];h=new float[count];packing=new float[count];compactionDepth=new float[count];
            fracture=new float[count];crust=new float[count];rimWeight=new float[count];
            if(mesh) Destroy(mesh);
            mesh=new Mesh{name="Local snow mass field "+nx+"×"+nz,indexFormat=count>65534?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.MarkDynamic();mesh.SetVertexBufferParams(count,layout);
            var triangles=new int[(nx-1)*(nz-1)*6];
            for(int z=0,k=0;z<nz-1;z++)for(int x=0;x<nx-1;x++)
            {
                int a=z*nx+x;triangles[k++]=a;triangles[k++]=a+nx;triangles[k++]=a+1;
                triangles[k++]=a+1;triangles[k++]=a+nx;triangles[k++]=a+nx+1;
            }
            mesh.SetIndices(triangles,MeshTopology.Triangles,0,false);
            mesh.bounds=new Bounds(Vector3.up*this.depth,new Vector3(this.width,Mathf.Max(1f,this.depth*8),this.length));
            var filter=GetComponent<MeshFilter>();filter.sharedMesh=mesh;
            GetComponent<MeshRenderer>().sharedMaterial=SnowLook.Material("patch");
            ResetSurface();
        }
        static float N(float x,float z)=>Mathf.PerlinNoise(x,z);
        static float Smooth(float lo,float hi,float t)
        {
            float u=Mathf.Clamp01((t-lo)/(hi-lo));return u*u*(3-2*u);
        }
        public void ResetSurface()
        {
            if(!mesh)return;
            for(int z=0;z<nz;z++)for(int x=0;x<nx;x++)
            {
                int k=z*nx+x;float px=x*sx-width*.5f,pz=z*sz-length*.5f;
                Vector3 world=transform.TransformPoint(new Vector3(px,0,pz));
                float a=world.x*.913f+world.z*.408f,b=world.z*.913f-world.x*.408f;
                float low=N(a*.46f+83.1f,b*.76f+5.2f),strata=N(a*1.1f+43.12f,b*3.4f+5.19f);
                float ripple=Smooth(.45f,.79f,N(a*2.7f+67f,b*13f+3.1f))*(.2f+.8f*strata);
                float grains=N(a*20.8f+13f,b*25.3f+14f);
                float edge=Mathf.Min(width*.5f-Mathf.Abs(px),length*.5f-Mathf.Abs(pz));
                float taper=Smooth(0,Mathf.Min(.145f,length*.35f)*(.27f+.93f*strata),edge);
                float d=depth*(.51f+.70f*low+.13f*strata+.18f*ripple)+(grains-.5f)*Mathf.Min(.009f,depth*.11f);
                float localRetention=DepthScale==null?1:Mathf.Clamp(DepthScale(px,pz),0,1.8f);
                natural[k]=h[k]=Mathf.Max(.0003f,d*taper*localRetention);
                packing[k]=0;compactionDepth[k]=0;fracture[k]=0;crust[k]=.06f+.47f*ripple;
                vertices[k].p=new Vector3(px,h[k],pz);
            }
            Writes=0;DisplacedVolume=0;RimVolume=0;DepositedMass=0;
            Mark(0,nx-1,0,nz-1);Flush();
        }
        void Mark(int left,int right,int near,int far){
            if(x1<x0){x0=left;x1=right;z0=near;z1=far;return;}
            x0=Mathf.Min(x0,left);x1=Mathf.Max(x1,right);z0=Mathf.Min(z0,near);z1=Mathf.Max(z1,far);
        }
        static byte Byte(float f)=>(byte)Mathf.RoundToInt(Mathf.Clamp01(f)*255);
        public void Flush()
        {
            if(!mesh||x1<x0)return;
            using var upload=SnowProfiling.Upload.Auto();
            int minX=Mathf.Max(0,x0-1),maxX=Mathf.Min(nx-1,x1+1),minZ=Mathf.Max(0,z0-1),maxZ=Mathf.Min(nz-1,z1+1);
            for(int z=minZ;z<=maxZ;z++)for(int x=minX;x<=maxX;x++)
            {
                int k=z*nx+x;
                float dx=(h[z*nx+Mathf.Min(nx-1,x+1)]-h[z*nx+Mathf.Max(0,x-1)])/(sx*(x==0||x==nx-1?1:2));
                float dz=(h[Mathf.Min(nz-1,z+1)*nx+x]-h[Mathf.Max(0,z-1)*nx+x])/(sz*(z==0||z==nz-1?1:2));
                vertices[k].p.y=h[k];vertices[k].n=new Vector3(-dx,1,-dz).normalized;
                var tangent=new Vector3(1,dx,0).normalized;
                vertices[k].tan=new Vector4(tangent.x,tangent.y,tangent.z,-1);
                vertices[k].state=new Color32(Byte(packing[k]),Byte(fracture[k]),Byte(crust[k]),Byte(h[k]/.012f));
            }
            int start=minZ*nx+minX,end=maxZ*nx+maxX;
            mesh.SetVertexBufferData(vertices,start,start,end-start+1,0,Fast);Uploads++;
            x0=1;x1=0;
        }
        void LateUpdate()=>Flush();
        void OnDestroy(){if(mesh)Destroy(mesh);}
        public bool Contains(Vector3 world)
        {
            var p=transform.InverseTransformPoint(world);
            return h!=null && Mathf.Abs(p.x)<=width*.5f && Mathf.Abs(p.z)<=length*.5f;
        }
        float Sample(float[] field,Vector3 local)
        {
            float gx=Mathf.Clamp((local.x+width*.5f)/sx,0,nx-1),gz=Mathf.Clamp((local.z+length*.5f)/sz,0,nz-1);
            int x=Mathf.Min(nx-2,(int)gx),z=Mathf.Min(nz-2,(int)gz),k=z*nx+x;
            float a=gx-x,b=gz-z;
            if(a+b<=1)return field[k]+(field[k+1]-field[k])*a+(field[k+nx]-field[k])*b;
            return field[k+nx+1]+(field[k+nx]-field[k+nx+1])*(1-a)+(field[k+1]-field[k+nx+1])*(1-b);
        }
        public float Height(Vector3 world)
        {
            if(h==null)return transform.position.y;
            var p=transform.InverseTransformPoint(world);p.y=Sample(h,p);return transform.TransformPoint(p).y;
        }
        public float Compactness(Vector3 world)=>h==null?0:Sample(packing,transform.InverseTransformPoint(world));
        public void Stamp(Vector3 sole,Vector3 forward,bool left,float pressure,float slide)
            =>Impress(sole,forward,left,pressure,slide,0);
        // A rigid loaded sole bridging a previously tracked surface presses high spots towards its support plane.
        // Low areas retain their original height. Excess volume uses the same compaction and rim accounting as a step.
        public void SeatSole(Vector3 planeOrigin,Quaternion rotation,bool left,float pressure)
            =>Impress(planeOrigin,rotation*Vector3.forward,left,pressure,0,0,rotation*Vector3.up);
        // kind 1 uses the true contact breadth of the coat/shoulder, kind 2 a narrow steel edge.
        public void BodyStamp(Vector3 point,Vector3 forward,float pressure,bool steel)=>Impress(point,forward,false,pressure,.65f,steel?2:1);
        void Impress(Vector3 world,Vector3 facing,bool left,float pressure,float slide,int kind,Vector3 planeNormal=default)
        {
            using var stamp=SnowProfiling.Stamp.Auto();
            if(h==null || pressure<=0 || !Contains(world))return;
            var p=transform.InverseTransformPoint(world);
            float surface=Sample(h,p);
            if(p.y<-.03f||p.y>surface+.08f||surface<.004f)return;
            var axis=transform.InverseTransformDirection(facing);axis.y=0;if(axis.sqrMagnitude<.001f)axis=Vector3.forward;axis.Normalize();
            var across=new Vector3(axis.z,0,-axis.x);
            bool seating=planeNormal.sqrMagnitude>.5f;
            Vector3 localNormal=seating?transform.InverseTransformDirection(planeNormal):Vector3.up;
            float range=kind==1?.40f:.28f,q=Mathf.Clamp01(pressure),slip=Mathf.Clamp01(slide);
            int l=Mathf.Clamp(Mathf.FloorToInt((p.x+width*.5f-range)/sx),0,nx-1),r=Mathf.Clamp(Mathf.CeilToInt((p.x+width*.5f+range)/sx),0,nx-1);
            int n=Mathf.Clamp(Mathf.FloorToInt((p.z+length*.5f-range)/sz),0,nz-1),f=Mathf.Clamp(Mathf.CeilToInt((p.z+length*.5f+range)/sz),0,nz-1);
            float removed=0,sum=0;
            for(int z=n;z<=f;z++)for(int x=l;x<=r;x++)
            {
                int k=z*nx+x;var v=vertices[k].p;
                float dx=v.x-p.x,dz=v.z-p.z,u=dx*across.x+dz*across.z,t=dx*axis.x+dz*axis.z;
                float d=kind==0?BootSole.Distance(u,t,left):kind==1?(Mathf.Sqrt(u*u/.0196f+t*t/.0576f)-1)*.14f:Mathf.Sqrt(u*u+Mathf.Pow(Mathf.Max(0,Mathf.Abs(t)-.082f),2))-.011f;
                float grain=N(v.x*106.1f+19f,v.z*92.7f+31f);
                float crack=N(v.x*21.5f+71f,v.z*29.7f+48f);
                float breakUp=(grain-.5f)*.0028f+(crack-.5f)*.011f;
                d+=breakUp;
                float split=Smooth(.16f,.86f,crack), band=.034f+.013f*crack;
                float outside=Mathf.Exp(-Mathf.Pow((d-band)/(.034f+.014f*crack),2))*Smooth(-.009f,.018f,d);
                float slipDirection=1+slip*(.55f*t/.19f+.20f*u/.09f);
                float edge=outside*(.50f+.50f*split)*Mathf.Clamp(slipDirection,.45f,1.58f);
                rimWeight[k]=edge;sum+=edge;
                float wall=1-Smooth(-.043f,.025f+.010f*crack,d);
                if(wall<.001f)continue;
                float arch=kind==0?Mathf.Exp(-Mathf.Pow((t+.018f)/.060f,2))*Smooth(-.006f,.049f,left?u:-u):0;
                float lug=kind==0?Smooth(.38f,.76f,.5f+.5f*Mathf.Cos((t+.44f*Mathf.Abs(u))*176f)):0;
                float load=(.12f+.47f*q)*(1-.41f*arch)*(1-.042f*lug);
                float desired=Mathf.Clamp((natural[k]*load+(crack-.5f)*.0028f)*wall,0,Mathf.Max(0,natural[k]-.002f));
                if(seating){
                    float planeY=p.y-(dx*localNormal.x+dz*localNormal.z)/Mathf.Max(.25f,localNormal.y);
                    float contact=1-Smooth(-.025f,.012f,d);
                    desired=Mathf.Min(natural[k]*.90f,Mathf.Max(0,natural[k]-Mathf.Max(.001f,planeY))*contact);
                }
                float gain=Mathf.Max(0,desired-compactionDepth[k]);
                // A stationary load cannot recut its own displaced rim at every animation sample.
                // Only newly compressed volume and a fraction of any previously accumulated ridge move.
                float previousRim=Mathf.Max(0,h[k]+compactionDepth[k]-natural[k]);
                float loss=gain+previousRim*Mathf.Clamp01(gain/Mathf.Max(.003f,.3f*natural[k]))*wall;
                compactionDepth[k]+=gain;
                h[k]-=loss;removed+=loss;
                packing[k]=Mathf.Max(packing[k],wall*q*(.72f+.24f*lug)*(1-.40f*arch));
                fracture[k]=Mathf.Max(fracture[k],4*wall*(1-wall)*(.32f+.68f*split));
            }
            if(removed<=.000001f)return;
            float displaced=removed*(.080f+.055f*slip+.039f*q);
            if(sum>.001f){
                float actuallyHeaped=0;
                for(int z=n;z<=f;z++)for(int x=l;x<=r;x++){
                    int k=z*nx+x;
                    float present=Mathf.Max(0,h[k]+compactionDepth[k]-natural[k]);
                    float limit=Mathf.Min(.027f,natural[k]*.14f);
                    float add=Mathf.Min(displaced*rimWeight[k]/sum,Mathf.Max(0,limit-present));
                    h[k]+=add;fracture[k]=Mathf.Max(fracture[k],Mathf.Clamp01(add/.037f));
                    actuallyHeaped+=add;
                }
                RimVolume+=actuallyHeaped*sx*sz;
            }
            DisplacedVolume+=removed*sx*sz;Writes++;
            Mark(l,r,n,f);if(!BatchUploads)Flush();
        }
        // mass in kilograms; split falling fragments make small localized additions at fresh powder density.
        public void Deposit(Vector3 world,float mass)
        {
            if(h==null||mass<=0||!Contains(world))return;
            var p=transform.InverseTransformPoint(world);
            float volume=mass/125f,rad=Mathf.Clamp(Mathf.Pow(volume,.333333f)*1.6f,.027f,.24f);
            int cx=Mathf.RoundToInt((width*.5f+p.x)/sx),cz=Mathf.RoundToInt((length*.5f+p.z)/sz);
            int l=Mathf.Max(0,cx-Mathf.CeilToInt(rad/sx)),r=Mathf.Min(nx-1,cx+Mathf.CeilToInt(rad/sx));
            int n=Mathf.Max(0,cz-Mathf.CeilToInt(rad/sz)),f=Mathf.Min(nz-1,cz+Mathf.CeilToInt(rad/sz));
            float sum=0;
            for(int z=n;z<=f;z++)for(int x=l;x<=r;x++){
                int k=z*nx+x;var a=vertices[k].p;float dx=a.x-p.x,dz=a.z-p.z;
                float weight=Mathf.Max(0,1-(dx*dx+dz*dz)/(rad*rad))*(.76f+.48f*N(a.x*47+7,a.z*31+22));
                rimWeight[k]=weight*weight;sum+=rimWeight[k];
            }
            if(sum<=0)return;
            for(int z=n;z<=f;z++)for(int x=l;x<=r;x++){
                int k=z*nx+x;float dh=volume*rimWeight[k]/(sum*sx*sz);
                h[k]+=dh;natural[k]+=dh;packing[k]*=1-Mathf.Clamp01(dh/.03f);fracture[k]=Mathf.Max(fracture[k],Mathf.Clamp01(dh/.035f));
            }
            DepositedMass+=mass;Mark(l,r,n,f);if(!BatchUploads)Flush();
        }
    }
}
