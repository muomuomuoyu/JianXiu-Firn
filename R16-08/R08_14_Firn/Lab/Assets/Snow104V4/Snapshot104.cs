using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace JianXiu.Snow104
{
    // Local metres throughout. The reflected axis order also requires reversed triangle indices.
    public sealed class Snapshot104
    {
        public static Vector3 World(double x,double y,double z) => new Vector3((float)x,(float)z,(float)y);
        public static Vector3 Source(Vector3 p) => new Vector3(p.x,p.z,p.y);
        public string geometry;
        public double time;
        internal float[] live;
        internal void StartLive()=>live=new float[free.Length*12];
        public double[] origin;
        public int nx,ny,sub,edge;
        public double x0,y0,dx,pitch,node;
        int[] coarse,map,refs,edgeMap,local,start;
        short[] solids,low,high;
        ushort[] room;
        byte[] pick;
        sbyte[] gradient;
        float[] bottom,top;
        double[] free;
        double[][] profiles;
        public string[] names;
        public Color[] colors;
        public float[] position,lines;
        public int[] index;
        public byte[] material,lineMat,donorMat;
        public Vector3[] parcels;
        public double[] parcelKg;
        public Vector3[] velocity;

        static T[] ArrayOf<T>(BinaryReader r,int size) {
            int n=r.ReadInt32(),bytes=checked(n*size);
            var v=new T[n];var b=r.ReadBytes(bytes);
            if(b.Length!=bytes)throw new EndOfStreamException();
            Buffer.BlockCopy(b,0,v,0,bytes);return v;
        }
        public Snapshot104(TextAsset file):this(file,false){}
        // Live gallery startup needs only material names and colours from
        // Frame120. Its snow and old parcel geometry are never submitted.
        internal static Snapshot104 LivePalette(TextAsset file)=>new Snapshot104(file,true);
        Snapshot104(TextAsset file,bool paletteOnly) {
            using Stream input=paletteOnly ? (Stream)new Abb104.PackedMeshStream(file) : new MemoryStream(file.bytes,false);
            using var r=new BinaryReader(new GZipStream(input,CompressionMode.Decompress));
            int[] I()=>ArrayOf<int>(r,4);
            float[] F()=>ArrayOf<float>(r,4);
            short[] S()=>ArrayOf<short>(r,2);
            byte[] B()=>ArrayOf<byte>(r,1);
            string Str()=>Encoding.UTF8.GetString(B());
            double D()=>r.ReadDouble();
            if(Str()!="JX104/1"||!BitConverter.IsLittleEndian)throw new InvalidDataException();
            geometry=Str();time=D();origin=new[]{D(),D(),D()};
            nx=r.ReadInt32();ny=r.ReadInt32();sub=r.ReadInt32();edge=r.ReadInt32();
            x0=D();y0=D();dx=D();pitch=D();node=D();
            if(paletteOnly){
                byte[] scratch=new byte[65536];
                void Skip(int bytes){
                    if(bytes<0)throw new InvalidDataException();
                    while(bytes>0){
                        int n=r.Read(scratch,0,Math.Min(bytes,scratch.Length));
                        if(n==0)throw new EndOfStreamException();
                        bytes-=n;
                    }
                }
                foreach(int width in new[]{4,4,4,4,4,4,1,4,4,2,2,2,2,1})
                    Skip(checked(width*r.ReadInt32()));
                for(int n=r.ReadInt32();n>0;n--){
                    Skip(12);
                    if(r.ReadInt32()!=0)Skip(12*8);
                }
                live=Array.Empty<float>();
            }else{
                coarse=I();bottom=F();top=F();map=I();refs=I();edgeMap=I();pick=B();local=I();start=I();
                solids=S();room=ArrayOf<ushort>(r,2);low=S();high=S();gradient=ArrayOf<sbyte>(r,1);
                free=new double[top.Length];profiles=new double[top.Length][];
                for(int n=r.ReadInt32();n>0;n--){
                    int a=r.ReadInt32();free[a]=D();
                    if(r.ReadInt32()==0)continue;
                    var p=profiles[a]=new double[12];for(int j=0;j<p.Length;j++)p[j]=D();
                }
            }
            names=new string[r.ReadInt32()];colors=new Color[names.Length];
            for(int j=0;j<names.Length;j++){
                names[j]=Str();if(!ColorUtility.TryParseHtmlString(Str(),out colors[j]))throw new InvalidDataException();
            }
            if(paletteOnly)return;
            position=F();index=I();material=B();lines=F();lineMat=B();donorMat=B();
            parcels=new Vector3[r.ReadInt32()];parcelKg=new double[parcels.Length];velocity=new Vector3[parcels.Length];
            for(int j=0;j<parcels.Length;j++){
                parcels[j]=World(D(),D(),D());velocity[j]=World(D(),D(),D());parcelKg[j]=D();
            }
            if(r.BaseStream.ReadByte()!=-1)throw new InvalidDataException();
        }

        static double Weight(double t,bool curved){
            double a=Math.Min(1,Math.Abs(t));
            if(curved){double u=a*Math.Sqrt(a);a=u*u*(3-2*u);}
            return t<0?1-a:a;
        }
        public double Depth(int id,double x,double y){
            if(id<0)return 0;
            if(live!=null){
                int offset=12*id;double dx=(x-live[offset])/node,dy=(y-live[offset+1])/node;
                bool curved=live[offset+2]>.5f;
                int t=offset+3+(dx<0?0:1)+(dy<0?0:3);
                double wx=Weight(dx,curved),wy=Weight(dy,curved);
                return (live[t]+(live[t+1]-live[t])*wx)*(1-wy)+(live[t+3]+(live[t+4]-live[t+3])*wx)*wy;
            }
            var p=profiles[id];if(p==null)return free[id];
            double u=(x-p[0])/node,v=(y-p[1])/node;
            int k=3+(u<0?0:1)+(v<0?0:3);
            double a=Weight(u,p[2]!=0),b=Weight(v,p[2]!=0);
            return (p[k]+(p[k+1]-p[k])*a)*(1-b)+(p[k+3]+(p[k+4]-p[k+3])*a)*b;
        }
        public struct Layer {
            public int id;
            public bool holder;
            public double bottom,z,gx,gy,cap,room;
            public double Bed(double rx,double ry)=>Math.Min(cap,Math.Max(bottom+.0001,z+gx*rx+gy*ry));
            public double Surface(Snapshot104 f,double x,double y,double bed)=>
                holder?Math.Min(cap,bed+Math.Min(room,f.Depth(id,x,y))):bed;
        }
        public int Divisions(int i,int j,int u,int v) {
            int m=map[i+j*nx];return m<0?0:edgeMap[m+v*sub+u]>=0?edge:1;
        }
        static int Clamp(double a,int n)=>Math.Min(n-1,Math.Max(0,(int)Math.Floor(a)));
        // fine-contact.js _source / _record. Preserve the complete local stack at borrowed edges.
        public int Column(double x,double y,ref Layer[] dst){
            int i=(int)Math.Floor((x-x0)/dx),j=(int)Math.Floor((y-y0)/dx);
            if(i<0||i>=nx||j<0||j>=ny)return 0;
            int c=i+j*nx;
            if(map[c]<0){
                int a=coarse[c];dst[0]=new Layer{id=a,holder=true,bottom=bottom[a],z=top[a],cap=double.PositiveInfinity,room=double.PositiveInfinity};return 1;
            }
            int u=Clamp((x-(x0+i*dx))/pitch,sub),v=Clamp((y-(y0+j*dx))/pitch,sub);
            int m=map[c]+v*sub+u,h=edgeMap[m],leaf=-1,span=refs[m];
            double left=x0+(i*sub+u)*pitch,front=y0+(j*sub+v)*pitch;
            double cx=left+.5*pitch,cy=front+.5*pitch,lx=0,ly=0;
            if(h>=0){
                double q=pitch/edge;int a=Clamp((x-left)/q,edge),b=Clamp((y-front)/q,edge);
                leaf=(h*edge+b)*edge+a;lx=left+a*q+.5*q;ly=front+b*q+.5*q;
                if(local[leaf]!=0){span=local[leaf];cx=lx;cy=ly;leaf=-1;}
                else {
                    int du=pick[leaf]%5-2,dv=pick[leaf]/5-2;
                    int s=i*sub+u+du,t=j*sub+v+dv;
                    span=refs[map[s/sub+t/sub*nx]+t%sub*sub+s%sub];
                    cx=left+(.5+du)*pitch;cy=front+(.5+dv)*pitch;
                }
            }
            int first=start[span],end=start[span+1];
            if(dst.Length<end-first)Array.Resize(ref dst,end-first);
            bool outer=leaf>=0&&high[leaf]!=32767;
            for(int k=first;k<end;k++){
                int r=k*4,code=solids[r+2]&65535;
                double lo=solids[r]*.001,cap=k+1<end?solids[r+4]*.001-.0001:double.PositiveInfinity;
                double gx=unchecked((sbyte)solids[r+3])/32d,gy=(solids[r+3]>>8)/32d;
                double raw=solids[r+1]*.001+gx*(x-cx)+gy*(y-cy);
                if(outer&&k==end-1){
                    lo=low[leaf]*.001;gx=gradient[2*leaf]/32d;gy=gradient[2*leaf+1]/32d;
                    raw=high[leaf]*.001+gx*(x-lx)+gy*(y-ly);
                }else if(outer&&k==end-2)cap=low[leaf]*.001-.0001;
                dst[k-first]=new Layer{id=code==65535?-1:code&32767,holder=code<32768,bottom=lo,
                    z=Math.Min(cap,Math.Max(lo+.0001,raw)),gx=gx,gy=gy,cap=cap,
                    room=room[k]==65535?double.PositiveInfinity:room[k]*.001};
            }
            return end-first;
        }
    }
}