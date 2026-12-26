using System;
using System.Collections.Generic;

namespace JianXiu.Snow
{
    // Metres. A local horizontal basis and a solid vertical interval. No asset IDs.
    public struct Solid
    {
        public double X,Z,W,D,Bottom,Top,C,S;
        public double SeatU,SeatV;
        public bool Round;
        public Solid(double x,double z,double w,double d,double bottom,double top,double yaw,bool round=false){
            if(w<=0||d<=0||top<=bottom)throw new ArgumentOutOfRangeException();
            SeatU=SeatV=0;X=x;Z=z;W=w;D=d;Bottom=bottom;Top=top;C=Math.Cos(yaw);S=Math.Sin(yaw);Round=round;
        }
        public double U(double x,double z){return (x-X)*C+(z-Z)*S;}
        public double V(double x,double z){return (z-Z)*C-(x-X)*S;}
        public double Px(double u,double v){return X+C*u-S*v;}
        public double Pz(double u,double v){return Z+S*u+C*v;}
        public bool Inside(double x,double z){
            double u=U(x,z)/W-.5,v=V(x,z)/D-.5;
            return Round?u*u+v*v<=.250000001:Math.Max(Math.Abs(u),Math.Abs(v))<=.500000001;
        }
        static bool Slab(double a,double b,double len,ref double lo,ref double hi){
            if(Math.Abs(b)<1e-10)return a>=-1e-8&&a<=len+1e-8;
            double l=-a/b,h=(len-a)/b;
            lo=Math.Max(lo,Math.Min(l,h));hi=Math.Min(hi,Math.Max(l,h));return hi>lo;
        }
        // P(t) = origin + t * direction. Clip the segment in its own basis.
        public bool Span(double x,double z,double dx,double dz,ref double lo,ref double hi){
            double a=U(x,z),b=V(x,z),p=dx*C+dz*S,q=dz*C-dx*S;
            if(!Round)return Slab(a,p,W,ref lo,ref hi)&&Slab(b,q,D,ref lo,ref hi);
            a=a/W-.5;b=b/D-.5;p/=W;q/=D;
            double k=p*p+q*q,m=a*p+b*q,n=a*a+b*b-.25,disc=m*m-k*n;
            if(k<1e-18)return n<=0;
            if(disc<=0)return false;
            double t=Math.Sqrt(disc);
            lo=Math.Max(lo,(-m-t)/k);hi=Math.Min(hi,(-m+t)/k);return hi>lo;
        }
    }
    public static class Flux
    {
        // Measure the complement of the UNION of solid intersections, including overlapping pieces.
        public static double Open(Solid[] solids,double x,double z,double x1,double z1,double y){
            double pos=0,open=0;
            while(pos<1){
                double next=1,end=pos;
                foreach(var b in solids){
                    if(b.Top<=y||b.Bottom>y)continue;
                    double lo=0,hi=1;
                    if(!b.Span(x,z,x1-x,z1-z,ref lo,ref hi)||hi<=pos)continue;
                    if(lo<=pos)end=Math.Max(hi,end);else next=Math.Min(lo,next);
                }
                if(end>pos)pos=end;
                else{open+=next-pos;pos=next;}
            }
            return open;
        }
    }
    // Reduced-order cylinder flow. Distances in radii, wind in horizontal travel per metre fallen.
    // A dipole enforces tangency; a convected pair of opposite finite-core vortices
    // is released every cycle in the separated wake. No state is tied to a scene.
    public sealed class ColumnWind
    {
        sealed class Body {
            public double x,z,lo,hi,r,phase;
            public int index;
            public readonly double[] cx=new double[4],cz=new double[4],spin=new double[4];
        }
        const double Bin=2;
        readonly Dictionary<long,List<Body>> bins=new Dictionary<long,List<Body>>();
        readonly List<Body> bodies=new List<Body>();
        static long Key(int a,int b){return ((long)a<<32) | (uint)b;}
        public double X{get;private set;}
        public double Z{get;private set;}
        public const double DefaultSettlingSpeed=3.5;
        public double SettlingSpeed{get;private set;}=DefaultSettlingSpeed;
        double speed,c,s;
        public ColumnWind(Solid[] geometry){
            foreach(var b in geometry){
                if(!b.Round)continue;
                var body=new Body{x=b.Px(b.W*.5,b.D*.5),z=b.Pz(b.W*.5,b.D*.5),r=b.W*.5,lo=b.Bottom,hi=b.Top};
                body.index=bodies.Count;bodies.Add(body);double range=8*body.r;
                for(int i=(int)Math.Floor((body.x-range)/Bin);i<=Math.Floor((body.x+range)/Bin);i++)
                for(int j=(int)Math.Floor((body.z-range)/Bin);j<=Math.Floor((body.z+range)/Bin);j++){
                    long key=Key(i,j);
                    if(!bins.TryGetValue(key,out var list))bins.Add(key,list=new List<Body>());
                    list.Add(body);
                }
            }
        }
        // Row and candidate tables are built once from the actual position, allowable
        // stock range and the same eight-radius bins as Sample. Sign is reserved for
        // the original archive's precipitation profile; zero magnitude means free wind.
        internal struct Receiver { public int row,span; }
        internal struct GpuVector {
            public float x,y,z,w;
            internal GpuVector(double a,double b,double c,double d){
                x=(float)a;y=(float)b;z=(float)c;w=(float)d;
            }
        }
        internal sealed class ReceiverMap {
            readonly ColumnWind wind;
            readonly Dictionary<long,int> spans=new Dictionary<long,int>();
            internal readonly List<int> Words=new List<int>();
            internal readonly List<Receiver> Rows=new List<Receiver>();
            internal ReceiverMap(ColumnWind wind){
                this.wind=wind;
                foreach(var bin in wind.bins){
                    spans.Add(bin.Key,Words.Count);Words.Add(bin.Value.Count);
                    foreach(var b in bin.Value)Words.Add(b.index);
                }
            }
            internal int Encode(int row,int archivedColumn,double x,double low,double z,double high){
                int slot=0;
                long bin=Key((int)Math.Floor(x/Bin),(int)Math.Floor(z/Bin));
                if(wind.bins.TryGetValue(bin,out var list)){
                    bool active=false,boundary=false;
                    foreach(var b in list){
                        if(high<b.lo-b.r||low>b.hi+b.r)continue;
                        double dx=(x-b.x)/b.r,dz=(z-b.z)/b.r,rr=dx*dx+dz*dz;
                        if(rr>=64)continue;
                        active=true;
                        // The velocity jumps from still solid to a tangential fluid limit.
                        // Resolve this static classification once at full precision.
                        if(Math.Abs(rr-1)<.00002)boundary=true;
                    }
                    if(active){
                        int span=spans[bin];
                        if(boundary){
                            span=Words.Count;Words.Add(list.Count);
                            foreach(var b in list){
                                double dx=(x-b.x)/b.r,dz=(z-b.z)/b.r;
                                Words.Add(b.index|(dx*dx+dz*dz<=1?int.MinValue:0x40000000));
                            }
                        }
                        Rows.Add(new Receiver{row=row,span=span});slot=Rows.Count;
                    }
                }
                return archivedColumn<0?~slot:slot;
            }
        }
        internal int PostCount=>bodies.Count;
        // Two static float4s per column: the second also carries the residual
        // centre coordinates for authored transforms between adjacent float values.
        internal GpuVector[] PackGeometry(){
            var v=new GpuVector[2*bodies.Count];
            foreach(var b in bodies){
                v[2*b.index]=new GpuVector(b.x,b.z,b.lo,b.r);
                v[2*b.index+1]=new GpuVector(b.hi,b.x-(float)b.x,b.z-(float)b.z,0);
            }
            return v;
        }
        internal void PackWake(GpuVector[] v){
            if(v.Length!=4*bodies.Count)throw new ArgumentException("Column wind layout mismatch");
            foreach(var b in bodies)for(int k=0;k<4;k++)v[b.index*4+k]=new GpuVector(b.cx[k],b.cz[k],b.spin[k],0);
        }
        public void Reset(){foreach(var b in bodies)b.phase=0;Advance(0,0,0);}
        public void Advance(double wx,double wz,double dt)=>Advance(wx,wz,dt,DefaultSettlingSpeed);
        public void Advance(double wx,double wz,double dt,double settlingSpeed){
            if(!(settlingSpeed>0)||double.IsInfinity(settlingSpeed))throw new ArgumentOutOfRangeException(nameof(settlingSpeed));
            SettlingSpeed=settlingSpeed;
            X=wx;Z=wz;speed=Math.Sqrt(wx*wx+wz*wz);
            if(speed<1e-8)return;
            c=wx/speed;s=wz/speed;
            foreach(var b in bodies){
                b.phase=(b.phase+dt*Math.Min(3,.20*speed*settlingSpeed/(2*b.r)))%1;
                for(int k=0;k<4;k++){
                    // Alternate sides half a period apart. Fade entering and leaving vortices.
                    double age=(b.phase+(k%2)*.5)%1+(k/2);
                    b.cx[k]=1.18+3.1*age;b.cz[k]=(k%2==0?1:-1)*(.69+.08*age);
                    b.spin[k]=(k%2==0?-1:1)*.88*Math.Min(1,age*5)*Math.Min(1,(2-age)*2.6)/(1+.39*age);
                }
            }
        }
        public bool Near(double x,double z){
            if(!bins.TryGetValue(Key((int)Math.Floor(x/Bin),(int)Math.Floor(z/Bin)),out var list))return false;
            foreach(var b in list)if((x-b.x)*(x-b.x)+(z-b.z)*(z-b.z)<64*b.r*b.r)return true;
            return false;
        }
        public void Sample(double x,double y,double z,out double u,out double v){
            u=X;v=Z;
            if(speed<1e-8||!bins.TryGetValue(Key((int)Math.Floor(x/Bin),(int)Math.Floor(z/Bin)),out var list))return;
            // First combine all perturbations, then apply solid occupancy to the result.
            // In a colonnade, adding a later wake must never reopen the inside of a post.
            double occupancy=0,xx=1,xz=0,zz=1,rhsX=0,rhsZ=0;
            int activeBodies=0;
            foreach(var b in list){
                if(y<b.lo-b.r||y>b.hi+b.r)continue;
                double dx=(x-b.x)/b.r,dz=(z-b.z)/b.r,r2=dx*dx+dz*dz;
                if(r2>=64)continue;
                double mask=Math.Max(0,Math.Min(1,Math.Min((y-b.lo)/b.r+1,(b.hi-y)/b.r+1)));
                if(r2<=1){
                    if(mask>=1){u=0;v=0;return;}
                    occupancy=Math.Max(occupancy,mask);
                    continue;
                }
                if(mask<=0)continue;
                activeBodies++;
                double a=dx*c+dz*s,t=dz*c-dx*s;
                double inv=1/r2;
                double ax=(t*t-a*a)*inv*inv,az=-2*a*t*inv*inv;
                if(a>.75){
                    double gate=Math.Min(1,(r2-1)*1.15)*Math.Min(1,(a-.75)*1.6);
                    double deficit=-1.12/(1+.22*(a-1.55)*(a-1.55)+1.95*t*t),cross=0;
                    for(int n=0;n<4;n++){
                        double p=a-b.cx[n],q=t-b.cz[n],d=p*p+q*q;
                        double omega=b.spin[n]/((.31+d)*(1+.34*d));
                        deficit-=q*omega;cross+=p*omega;
                    }
                    ax+=deficit*gate;az+=cross*gate;
                }
                double gain=mask*speed*Math.Min(1,(64-r2)/28);
                double du=gain*(c*ax-s*az),dv=gain*(s*ax+c*az);
                u+=du;v+=dv;
                if(r2<2.25){
                    // Transition over one 0.5-radius flow-grid interval. An isolated cylinder
                    // is already tangent. Constrain neighbours' wall-normal velocity while
                    // keeping their tangential air, including in gaps between two posts.
                    double radius=Math.Sqrt(r2),twall=2*(radius-1);
                    double strength=mask*(1-twall*twall*(3-2*twall));
                    double weight=strength/Math.Max(1e-6,1-strength);
                    double nx=dx/radius,nz=dz/radius;
                    double target=(X+du)*nx+(Z+dv)*nz;
                    xx+=weight*nx*nx;xz+=weight*nx*nz;zz+=weight*nz*nz;
                    rhsX+=weight*nx*target;rhsZ+=weight*nz*target;
                }
            }
            if(activeBodies>1&&(xx>1||zz>1)){
                // Solve the two normal equations together so enumeration order does not
                // select which nearby boundary is enforced first.
                double a=u+rhsX,b=v+rhsZ,det=xx*zz-xz*xz;
                u=(zz*a-xz*b)/det;v=(xx*b-xz*a)/det;
            }
            u*=1-occupancy;v*=1-occupancy;
        }
    }
    public sealed class SnowDomain
    {
        public readonly ColumnWind Wind;
        public readonly Solid[] Geometry;
        public readonly SnowSheet[] Sheets;
        public double IncidentDepth{get;private set;}
        internal ulong ResetVersion{get;private set;}
        public double Input{get;private set;}
        public double Exported{get;private set;}
        public double Volume{get{double v=0;foreach(var f in Sheets)v+=f.Volume;return v;}}
        double lastX=999,lastZ=999;
        // Join aligned, level bearing faces within the capillary/bridging length.
        // Keep original separate solids for rays and face apertures.
        static bool Join(ref Solid a,Solid b,double grain){
            if(a.Round||b.Round||Math.Abs(a.Bottom-b.Bottom)>.0001||Math.Abs(a.C-b.C)+Math.Abs(a.S-b.S)>1e-6||Math.Abs(a.Top-b.Top)>.0001)return false;
            double u=a.U(b.X,b.Z),v=a.V(b.X,b.Z);
            if(Math.Abs(v)<.0001&&Math.Abs(a.D-b.D)<.0001&&u<=a.W+grain&&u+b.W>=-grain){
                a.SeatU=Math.Max(a.SeatU,b.SeatU);a.SeatV=Math.Max(a.SeatV,b.SeatV);
                double m=Math.Min(u,0);a.W=Math.Max(a.W,u+b.W)-m;a.X+=a.C*m;a.Z+=a.S*m;return true;
            }
            if(Math.Abs(u)<.0001&&Math.Abs(a.W-b.W)<.0001&&v<=a.D+grain&&v+b.D>=-grain){
                a.SeatU=Math.Max(a.SeatU,b.SeatU);a.SeatV=Math.Max(a.SeatV,b.SeatV);
                double m=Math.Min(v,0);a.D=Math.Max(a.D,v+b.D)-m;a.X-=a.S*m;a.Z+=a.C*m;return true;
            }
            return false;
        }
        static bool Seated(Solid upper,Solid support){
            if(upper.Round||support.Round||upper.Bottom>support.Top+.0001||upper.Top<=support.Top+.0001)return false;
            for(int k=0;k<4;k++){
                double u=(k&1)*upper.W,v=(k>>1)*upper.D;
                double x=upper.Px(u,v),z=upper.Pz(u,v);
                if(Math.Abs(support.U(x,z)-support.W*.5)>support.W*.5+.0001||
                   Math.Abs(support.V(x,z)-support.D*.5)>support.D*.5+.0001)return false;
            }
            return true;
        }
        public SnowDomain(Solid[] geometry,double spacing=.045,double bridging=.006)
            :this(geometry,spacing,bridging,0){}
        public SnowDomain(Solid[] geometry,double spacing,double bridging,int shaftSurfaceSeed){
            if(spacing<=0||bridging<0)throw new ArgumentOutOfRangeException();
            Geometry=(Solid[])geometry.Clone();
            var joined=new List<Solid>();
            foreach(var b in geometry){
                Solid entry=b;
                for(int i=0;i<joined.Count;){
                    if(!Join(ref entry,joined[i],bridging)){i++;continue;}
                    joined.RemoveAt(i);i=0;
                }
                joined.Add(entry);
            }
            // Lower surfaces first, independent of input enumeration for drainage.
            joined.Sort((a,b)=>a.Top.CompareTo(b.Top));
            // Flood vertically connected supports into a common sheet. Never connect through air.
            var groups=new List<List<Solid>>();
            foreach(var b in joined){
                List<Solid> group=null;
                for(int i=groups.Count-1;i>=0&&group==null;i--)
                    foreach(var lower in groups[i])if(Seated(b,lower)){group=groups[i];break;}
                if(group==null){group=new List<Solid>();groups.Add(group);}
                group.Add(b);
            }
            // Abutting blocks with a shared base can also tile a complete rectangle.
            // Extend the lowest carrier only. Original collision geometry stays intact.
            for(int i=0;i<groups.Count;i++){
                for(int j=i+1;j<groups.Count;){
                    Solid root=groups[i][0],other=groups[j][0];
                    double area=root.W*root.D+other.W*other.D;
                    other.Top=root.Top;
                    if(!Join(ref root,other,.0001)||Math.Abs(root.W*root.D-area)>.0001*Math.Max(root.W,root.D)){j++;continue;}
                    groups[i][0]=root;
                    groups[i].AddRange(groups[j]);
                    groups.RemoveAt(j);
                    j=i+1;
                }
                groups[i].Sort(1,groups[i].Count-1,Comparer<Solid>.Create((a,b)=>a.Top.CompareTo(b.Top)));
            }
            var list=new List<SnowSheet>();
            foreach(var group in groups){
                var b=group[0];
                list.Add(new SnowSheet(b,spacing,false,joined.ToArray(),group.ToArray()));
                if(b.Round)list.Add(new SnowSheet(b,spacing,true,joined.ToArray(),group.ToArray(),shaftSurfaceSeed));
            }
            Sheets=list.ToArray();
            // Binding closes only joints narrower than bridging, through the common solid interval.
            var barrier=joined.ToArray();
            Wind=new ColumnWind(Geometry);
            foreach(var f in Sheets){f.Connect(Sheets,barrier);f.BindWind(Wind);}
        }
        public void Reset(){
            unchecked{ResetVersion++;}
            Wind.Reset();
            foreach(var f in Sheets)f.Clear();
            IncidentDepth=Input=Exported=0;
        }
        // Input is new-snow equivalent depth, direction is horizontal travel per metre fallen.
        // Only called at a tick boundary. The worker owns all intermediate flux arrays.
        internal void PublishFrom(SnowDomain src,double dt){
            IncidentDepth=src.IncidentDepth;Input=src.Input;Exported=src.Exported;
            Wind.Advance(src.Wind.X,src.Wind.Z,dt,src.Wind.SettlingSpeed);
            for(int k=0;k<Sheets.Length;k++){
                var f=Sheets[k];var from=src.Sheets[k];
                Array.Copy(from.H,f.H,f.H.Length);Array.Copy(from.Scour,f.Scour,f.Scour.Length);
                f.CopyRunoff(from);
            }
        }
        public void Step(double snowfall,double wx,double wz,double dt)=>Step(snowfall,wx,wz,dt,ColumnWind.DefaultSettlingSpeed);
        public void Step(double snowfall,double wx,double wz,double dt,double settlingSpeed){
            if(!(settlingSpeed>0)||double.IsInfinity(settlingSpeed))throw new ArgumentOutOfRangeException(nameof(settlingSpeed));
            if(dt<=0||snowfall<0)throw new ArgumentOutOfRangeException();
            if(Math.Abs(wx-lastX)+Math.Abs(wz-lastZ)>.025){
                foreach(var f in Sheets)f.Exposure(wx,wz);
                lastX=wx;lastZ=wz;
            }
            IncidentDepth+=snowfall;
            foreach(var f in Sheets)Input+=f.Deposit(snowfall);
            Wind.Advance(wx,wz,dt,settlingSpeed);
            double escaped=0;
            foreach(var f in Sheets)Input+=f.Catch(snowfall,dt,Wind,ref escaped);
            Exported+=escaped;
            foreach(var f in Sheets){f.Bend(Wind);Exported+=f.Transfer(dt,wx,wz);}
            foreach(var f in Sheets)f.Commit();
        }
    }

    internal interface ILayeredColumnCatchment : ILayerCatchment {
        void ShedCell(int column,int cell,double volume,double crossSpeed);
    }
    public interface ILayerCatchment {
        double Sky(int column,int u,int v,int width,int height,double wx,double wz);
        void Shed(int column,int u,int width,double volume);
    }
    public sealed class SnowSheet
    {
        public readonly Solid Bed;
        public readonly int Nx,Nz;
        public readonly bool Mantle;
        public readonly double Width,Length,Du,Dv,Area;
        public readonly double[] H,WallU,WallV,Floor,Scour;
        public readonly Solid[] Supports;
        public bool Unified=>Supports.Length>1;
        public double SupportAt(double x,double z){
            for(int i=Supports.Length-1;i>0;i--)if(Supports[i].Inside(x,z))return Supports[i].Top;
            return Bed.Top;
        }
        readonly double[] next,source,room;
        // All cells on one vertical strip have identical horizontal contact geometry.
        struct ShaftPoint {public double x,z,nx,nz;}
        readonly ShaftPoint[] shaftRing;
        
        readonly List<Port> outlets=new List<Port>();
        struct Port {public int i,j;public double x,z,ax,az,bx,bz,lip,dx,dz,grain;public SnowSheet target;}
        public double Volume{get{double sum=0;foreach(double v in H)sum+=v;return sum*Area;}}
        public readonly double SurfacePhase;
        public SnowSheet(Solid b,double spacing,bool mantle,Solid[] geometry,Solid[] members)
            :this(b,spacing,mantle,geometry,members,0){}
        internal SnowSheet(Solid b,double spacing,bool mantle,Solid[] geometry,Solid[] members,int shaftSurfaceSeed){
            // Shape and an authored material seed survive translation and instancing.
            uint seedBits=unchecked((uint)shaftSurfaceSeed*2654435761u);
            SurfacePhase=(b.W*3.17+(b.Top-b.Bottom)*1.7+(seedBits>>8)*(2*Math.PI/16777216.0))%(2*Math.PI);
            Supports=members;
            Bed=b;Mantle=mantle;
            Width=mantle?Math.PI*b.W:b.W;Length=mantle?b.Top-b.Bottom:b.D;
            Nx=Math.Max(3,(int)Math.Ceiling(Width/spacing-1e-6));Nz=Math.Max(3,(int)Math.Ceiling(Length/spacing-1e-6));
            Du=Width/Nx;Dv=Length/Nz;Area=Du*Dv;
            if(mantle){
                shaftRing=new ShaftPoint[Nx];
                for(int u=0;u<Nx;u++){
                    double angle=((u+.5)*Du)*2*Math.PI/Width;
                    double cosine=Math.Cos(angle),sine=Math.Sin(angle);
                    double nx=cosine*b.C-sine*b.S,nz=cosine*b.S+sine*b.C;
                    shaftRing[u]=new ShaftPoint{
                        x=b.Px(.5*b.W,.5*b.D)+nx*(.5*b.W+.0002),
                        z=b.Pz(.5*b.W,.5*b.D)+nz*(.5*b.D+.0002),nx=nx,nz=nz
                    };
                }
            }
            windU=new double[mantle?0:Nx*Nz];windV=new double[windU.Length];
            impact=new double[mantle?Nx*Nz:0];
            Scour=new double[Nx*Nz];H=new double[Nx*Nz];Floor=new double[H.Length];WallU=new double[H.Length];WallV=new double[H.Length];next=new double[H.Length];source=new double[H.Length];room=new double[H.Length];
            for(int i=0;i<H.Length;i++){
                Location(i,out double x,out double z,out double y,out _,out _);
                if(!mantle)y=SupportAt(x,z);
                Floor[i]=y;
                // Cohesion varies over the receiving material. Evaluate once in local metres
                // and use a periodic angular coordinate, also across the cylinder seam.
                room[i]=double.PositiveInfinity;
                if(mantle){
                    double angle=(i%Nx+.5)*2*Math.PI/Nx,t=y-b.Bottom;
                    // A periodic retention field in shaft coordinates. Vary both the
                    // available contact area and the height of the adhesive layer.
                    double phase=SurfacePhase;
                    double pocket=.52*Math.Sin(3*angle+4.3*t+phase+1.2*Math.Sin(8.2*t+phase))+
                                  .32*Math.Cos(5*angle-10.2*t+.73*phase)+.16*Math.Sin(9*angle+19*t+phase);
                    double seat=Math.Max(0,Math.Min(1,.52+1.06*pocket));
                    room[i]=.0062+.0155*seat*seat*(3-2*seat);
                }
                foreach(var s in geometry)if(s.Top>y+.00001&&s.Inside(x,z))
                    // Use the same 0.1 mm contact tolerance as Seated. An almost-zero
                    // positive gap would otherwise dilute the reconstruction at a solid wall.
                    room[i]=Math.Min(room[i],s.Bottom-y<=.0001?0:s.Bottom-y);
            }
        }
        void Location(int i,out double x,out double z,out double y,out double nx,out double nz){
            int azimuth=i%Nx;
            double v=(i/Nx+.5)*Dv;
            if(!Mantle){
                double u=(azimuth+.5)*Du;
                x=Bed.Px(u,v);z=Bed.Pz(u,v);y=Bed.Top;nx=nz=0;return;
            }
            var p=shaftRing[azimuth];
            x=p.x;z=p.z;nx=p.nx;nz=p.nz;y=Bed.Bottom+v;
        }
        public bool Active(int i){return room[i]>0;}
        public double Read(double u,double v){
            int a=(int)Math.Floor(u/Du),b=Math.Min(Nz-1,Math.Max(0,(int)Math.Floor(v/Dv)));
            return H[b*Nx+(Mantle?(a%Nx+Nx)%Nx:Math.Min(Nx-1,Math.Max(0,a)))];
        }
        readonly List<int> nearWind=new List<int>();
        readonly double[] windU,windV,impact;
        public ILayerCatchment Catchment;
        public int Column;
        internal const int SlideSamples=4;
        struct Recipient { public SnowSheet layer; public int cell; }
        SnowSheet[] columnSupports;
        Recipient[] landing;

        // Integrate the cell's azimuthal footprint. Offset just far enough that
        // the nearest square-grid sample cannot round into the shaft interior.
        internal void SlidePoint(int u,int sample,double spacing,out double x,out double z){
            double a=(u+(sample+.5)/SlideSamples)*2*Math.PI/Nx;
            double r=spacing*Math.Sqrt(.5);
            x=Bed.Px(Bed.W*.5+(Bed.W*.5+r)*Math.Cos(a),Bed.D*.5+(Bed.D*.5+r)*Math.Sin(a));
            z=Bed.Pz(Bed.W*.5+(Bed.W*.5+r)*Math.Cos(a),Bed.D*.5+(Bed.D*.5+r)*Math.Sin(a));
        }
        void LocateSlideLandings(){
            landing=new Recipient[checked(H.Length*SlideSamples)];
            var stack=new List<Recipient>();
            for(int u=0;u<Nx;u++)for(int k=0;k<SlideSamples;k++){
                stack.Clear();
                SlidePoint(u,k,Du,out double x,out double z);
                foreach(var t in columnSupports){
                    if(t.Mantle||!t.Bed.Inside(x,z))continue;
                    int a=Math.Min(t.Nx-1,Math.Max(0,(int)(t.Bed.U(x,z)/t.Du)));
                    int b=Math.Min(t.Nz-1,Math.Max(0,(int)(t.Bed.V(x,z)/t.Dv)));
                    int j=b*t.Nx+a;
                    if(t.Active(j))stack.Add(new Recipient{layer=t,cell=j});
                }
                stack.Sort((a,b)=>a.layer.Floor[a.cell].CompareTo(b.layer.Floor[b.cell]));
                int n=0;
                for(int cell=u;cell<H.Length;cell+=Nx){
                    while(n<stack.Count && stack[n].layer.Floor[stack[n].cell]<=Floor[cell])n++;
                    if(n>0)landing[cell*SlideSamples+k]=stack[n-1];
                }
            }
        }
        int OpenSlideSamples(int cell){
            int mask=0;
            for(int k=0;k<SlideSamples;k++){
                var hit=landing[cell*SlideSamples+k];var t=hit.layer;
                if(t==null||t.Floor[hit.cell]+t.H[hit.cell]<Floor[cell])mask|=1<<k;
            }
            return mask;
        }
        internal void CopyRunoff(SnowSheet from){Footfall=from.Footfall;}
        public double Footfall{get;private set;}
        public void BindWind(ColumnWind wind){
            if(Mantle)return;
            for(int i=0;i<H.Length;i++){
                if(!Active(i))continue;
                Location(i,out double x,out double z,out _,out _,out _);
                if(wind.Near(x,z))nearWind.Add(i);
            }
        }
        public void Clear(){Array.Clear(H,0,H.Length);Array.Clear(Scour,0,Scour.Length);Footfall=0;}
        public void Bend(ColumnWind wind){
            if(Mantle)return;
            foreach(int i in nearWind){
                Location(i,out double x,out double z,out _,out _,out _);
                wind.Sample(x,Floor[i]+H[i]+Du*.5,z,out double u,out double v);
                u-=wind.X;v-=wind.Z;
                windU[i]=u*Bed.C+v*Bed.S;windV[i]=v*Bed.C-u*Bed.S;
            }
        }
        // During a tick, drag removes stock at a linear rate; the existing gravity
        // term removes it at a rate proportional to the fourth power of depth.
        static double Retain(double depth,double sticking,double seconds,double rate,double capacity){
            if(depth==0&&sticking==0)return 0;
            double t=rate*seconds,decay=Math.Exp(-t),load=depth/capacity;
            if(sticking==0){
                // Closed-form dry solution with shear held at the sampled wind.
                double loss=t<1e-5?3*t*(1-1.5*t+1.5*t*t):(1-decay)*(1+decay+decay*decay);
                double gravity=.21*load*load*load/rate*loss;
                return depth*decay/Math.Pow(1+gravity,1.0/3);
            }
            // Symmetric half gravity steps around continuous sticking and drag.
            double halfGravity=1.5*.21*seconds;
            double middle=depth/Math.Pow(1+halfGravity*load*load*load,1.0/3);
            double meanSurvival=t<1e-5?1-t*.5+t*t/6:(1-decay)/t;
            middle=middle*decay+sticking*meanSurvival;
            load=middle/capacity;
            return middle/Math.Pow(1+halfGravity*load*load*load,1.0/3);
        }
        // Incident snow is split into retained snow and sliding fallout. The latter
        // follows gravity from the donor height to the first exposed support.
        public double Catch(double depth,double dt,ColumnWind wind,ref double escaped){
            if(!Mantle)return 0;
            if(Catchment==null&&landing==null)LocateSlideLandings();
            double incoming=0;
            for(int i=0;i<H.Length;i++){
                if(!Active(i)||(impact[i]<=0&&H[i]<=0)||(depth==0&&H[i]==0))continue;
                int mask=Catchment==null?OpenSlideSamples(i):15;
                if(mask==0)continue;
                int open=(mask&1)+((mask>>1)&1)+((mask>>2)&1)+((mask>>3)&1);
                double exposed=(double)open/SlideSamples,y=Floor[i];
                var point=shaftRing[i%Nx];
                double nx=point.nx,nz=point.nz;
                wind.Sample(point.x+nx*Du,y,point.z+nz*Du,out double u,out double v);
                double shear=Math.Abs(u*nz-v*nx);
                double flux=depth*impact[i]*exposed;
                double contact=Math.Min(1,room[i]/.017);
                double grip=(.54+.46*contact)/(1+1.9*shear*shear);
                double stick=Math.Min(Math.Max(0,room[i]-H[i]),Math.Min(flux,depth*source[i]*grip*exposed));
                // Unsupported crust sloughs under its own weight. Return this to the
                // same angular receiver as the intercepted snow.
                double rate=.013+.19*shear*shear+.18*Math.Max(0,wind.X*nx+wind.Z*nz);
                double retained=Retain(H[i],stick,dt*exposed,rate,Math.Max(.001,room[i]));
                double wash=H[i]+stick-retained;
                H[i]=retained;
                double slide=(flux-stick+wash)*Area;
                incoming+=flux*Area;
                if(slide<=0)continue;
                if(Catchment!=null){
                    if(Catchment is ILayeredColumnCatchment layered)layered.ShedCell(Column,i,slide,(v*nx-u*nz)*wind.SettlingSpeed);
                    else Catchment.Shed(Column,i%Nx,Nx,slide);
                    Footfall+=slide;
                    escaped+=slide; // crossing the CPU domain boundary into the mesh solver
                    continue;
                }
                double delivered=0,share=slide/open;
                for(int k=0;k<SlideSamples;k++){
                    if((mask&(1<<k))==0)continue;
                    var hit=landing[i*SlideSamples+k];var dst=hit.layer;
                    if(dst==null)continue;
                    int a=hit.cell;
                    double vol=Math.Min(share,Math.Max(0,dst.room[a]-dst.H[a])*dst.Area);
                    dst.H[a]+=vol/dst.Area;delivered+=vol;
                }
                Footfall+=delivered;escaped+=Math.Max(0,slide-delivered);
            }
            return incoming;
        }
        public void Exposure(double wx,double wz){
            for(int i=0;i<H.Length;i++){
                source[i]=0;if(Mantle)impact[i]=0;
                if(room[i]<=0)continue;
                Location(i,out double x,out double z,out double y,out double nx,out double nz);
                if(!Mantle)y=Floor[i];
                if(Bed.Round&&!Mantle&&!Bed.Inside(x,z))continue;
                double flux=1,intercept=0;
                if(Mantle){
                    // Grazing impacts rebound more readily than direct impacts. Slow,
                    // spatially correlated flow deflection around a cylinder changes the contact angle.
                    double speed=Math.Sqrt(wx*wx+wz*wz);
                    if(speed<1e-8)continue;
                    double v=y-Bed.Bottom;
                    double phase=SurfacePhase;
                    double deflect=.098*Math.Sin(3.8*v+phase)+.043*Math.Sin(9.3*v+1.25+phase);
                    double cosine=Math.Max(0,Math.Min(1,(-wx*nx-wz*nz+deflect*(wx*nz-wz*nx))/speed));
                    intercept=.91*speed*cosine*cosine*cosine;
                    flux=.19*speed*cosine*cosine;
                    if(Catchment!=null){
                        double visible=Catchment.Sky(Column,i%Nx,i/Nx,Nx,Nz,wx,wz);
                        source[i]=flux*visible;impact[i]=intercept*visible;continue;
                    }
                }
                if(flux<=0)continue;
                // Finite spread of trajectories avoids binary edges in the lee.
                int rays=(wx==0&&wz==0)?1:13;
                for(int k=0;k<rays;k++){
                    // Integrate a cone of incident velocities, including slower eddies in the lee.
                    double r=k==0?0:(k-6)*.062, scale=k==0&&!Mantle?0:1+((k*5)%13-6)*.077;
                    if(!Mantle&&k==1){r=.105;scale=.17;}
                    if(!Mantle&&k==2){r=-.16;scale=.31;}
                    bool blocked=false;
                    foreach(var b in bridged){
                        if(b.Top<=y+.00001)continue;
                        double lo=Math.Max(.00001,b.Bottom-y),hi=b.Top-y;
                        if(b.Span(x,z,-wx*scale+wz*r,-wz*scale-wx*r,ref lo,ref hi)){blocked=true;break;}
                    }
                    if(!blocked){source[i]+=flux/rays;if(Mantle)impact[i]+=intercept/rays;}
                }
            }
        }
        Solid[] bridged;
        public void Connect(SnowSheet[] all,Solid[] supports){
            bridged=supports;
            if(Mantle){columnSupports=all;landing=null;return;}
            for(int i=0;i<H.Length;i++){
                if(room[i]<=0)continue;
                if(Bed.Round&&!CapCell(i)){room[i]=0;continue;}
                // The edge of a circular cap is its circumference, not the four
                // tangent points of its bounding square.
                if(i%Nx==0||Bed.Round&&!CapCell(i-1))PortAt(all,i,-1,0);
                if(i%Nx==Nx-1||Bed.Round&&!CapCell(i+1))PortAt(all,i,1,0);
                if(i<Nx||Bed.Round&&!CapCell(i-Nx))PortAt(all,i,0,-1);
                if(i>=Nx*(Nz-1)||Bed.Round&&!CapCell(i+Nx))PortAt(all,i,0,1);
            }
        }
        bool CapCell(int i){
            double u=(i%Nx+.5)/Nx-.5,v=(i/Nx+.5)/Nz-.5;
            return u*u+v*v<=.250000001;
        }
        void PortAt(SnowSheet[] all,int i,int a,int b){
            Location(i,out double x,out double z,out _,out _,out _);
            double dx=Bed.C*a-Bed.S*b,dz=Bed.S*a+Bed.C*b;
            double reach=(a==0?Dv:Du)*.5,w=(a==0?Du:Dv)*.5;
            x+=dx*(reach+.0001);z+=dz*(reach+.0001);
            if(Bed.Round&&!Mantle){
                double cx=Bed.Px(Bed.W*.5,Bed.D*.5),cz=Bed.Pz(Bed.W*.5,Bed.D*.5);
                double length=Math.Sqrt((x-cx)*(x-cx)+(z-cz)*(z-cz));
                dx=(x-cx)/length;dz=(z-cz)/length;
                // Land on the first exterior ring instead of inside the solid column.
                x=cx+dx*(.5*Bed.W+.72*Du);z=cz+dz*(.5*Bed.W+.72*Dv);
            }
            var p=new Port{i=i,x=x,z=z,ax=x-dz*w,az=z+dx*w,bx=x+dz*w,bz=z-dx*w};
            double run=a==0?Bed.U(x,z):Bed.V(x,z);
            // Edge retention is a length, independent of renderer subdivision.
            p.dx=dx;p.dz=dz;
            double phase=3.1*a-1.2*b+Bed.W*.83+Bed.D*3.7;
            p.grain=.5+.27*Math.Sin(12*run+phase+1.6*Math.Sin(5*run))+.15*Math.Sin(22*run+phase)+.08*Math.Cos(41*run+phase*.7);
            p.lip=Mantle?.012:reach*(.84+.26*Math.Sin(11*run+2*Math.Cos(4*run))+.16*Math.Sin(26*run+1.2));
            double y=Mantle?Bed.Bottom:Floor[i];
            // The reconstruction follows the same physical contact as the transport.
            if(!Mantle){
                foreach(var wall in bridged)if(wall.Bottom<=y+.0001&&wall.Top>y+.0001&&wall.Inside(x,z)){
                    var side=a!=0?WallU:WallV;
                    side[i]=Math.Max(side[i],wall.Top-y);
                }
            }
            for(int k=all.Length-1;k>=0;k--){
                var t=all[k];
                if(t.Mantle||t==this||t.Bed.Top>y+.00001||!t.Bed.Inside(x,z))continue;
                int j=Math.Min(t.Nz-1,Math.Max(0,(int)(t.Bed.V(x,z)/t.Dv)))*t.Nx+Math.Min(t.Nx-1,Math.Max(0,(int)(t.Bed.U(x,z)/t.Du)));
                if(t.room[j]<=0||t.Floor[j]>y+.0001)continue;
                p.target=t;p.j=j;break;
            }
            outlets.Add(p);
        }
        public double Deposit(double depth){
            if(Mantle){Array.Clear(next,0,next.Length);return 0;}
            double added=0;
            for(int i=0;i<H.Length;i++){
                double dh=Math.Min(Math.Max(0,room[i]-H[i]),source[i]*depth);
                H[i]+=dh;added+=dh;next[i]=0;
            }
            return added*Area;
        }
        void Exchange(int i,int j,double slope,double rate,double drag){
            if(room[j]<=0||room[i]<=0||(H[i]==0&&H[j]==0))return;
            // One antisymmetric face flux. The movable head starts above the higher solid.
            double a=H[i],b=H[j],rise=Mantle?0:Floor[j]-Floor[i];
            double mobileA=Math.Max(0,a-Math.Max(0,rise));
            double mobileB=Math.Max(0,b-Math.Max(0,-rise));
            double diff=mobileA-mobileB;
            double q=rate*(Math.Max(0,diff-slope)-Math.Max(0,-diff-slope));
            double loose=.018;
            q+=drag*Math.Min(loose,drag>0?mobileA:mobileB);
            q+=Math.Min(.022,Math.Abs(drag)*2)*Math.Max(-loose,Math.Min(loose,diff));
            // A free ledge retains a cohesive lip. Once buried, transport is bidirectional.
            double lip=.53*slope;
            if(rise<0)q=Math.Min(q,Math.Max(0,a-Math.Max(0,lip-Math.Max(0,b+rise))));
            if(rise>0)q=Math.Max(q,-Math.Max(0,b-Math.Max(0,lip-Math.Max(0,a-rise))));
            if(q>0)q=Math.Min(q,Math.Min(mobileA,Math.Max(0,room[j]-b))*.22);
            else q=-Math.Min(-q,Math.Min(mobileB,Math.Max(0,room[i]-a))*.22);
            next[i]-=q;next[j]+=q;
        }
        public double Transfer(double dt,double wx,double wz){
            double rate=Math.Min(.21,dt*2.2),export=0;
            double u=Math.Max(-.035,Math.Min(.035,(wx*Bed.C+wz*Bed.S)*.15*dt));
            double v=Math.Max(-.035,Math.Min(.035,(wz*Bed.C-wx*Bed.S)*.15*dt));
            for(int i=0;i<H.Length;i++){
                if(i%Nx!=Nx-1)Exchange(i,i+1,.54*Du,rate,Mantle?0:u+.075*dt*(windU[i]+windU[i+1]));
                else if(Mantle)Exchange(i,i-Nx+1,.54*Du,rate,0);
                if(i+Nx<H.Length)Exchange(i,i+Nx,.54*Dv,rate,Mantle?-.022*rate:v+.075*dt*(windV[i]+windV[i+Nx]));
            }
            foreach(var p in outlets){
                int i=p.i;
                double floor=Mantle?Bed.Bottom:Floor[i];
                double lip=p.lip;
                if(!Bed.Round&&!Unified){
                    // Hysteresis on exposed edges: wind scours the upwind lip; a rough
                    // leeward lip retains more snow before releasing it to the lower sheet.
                    double normal=wx*p.dx+wz*p.dz,along=Math.Abs(wx*p.dz-wz*p.dx);
                    double stress=Math.Min(1,Math.Max(0,-normal+.46*along)*(.37+1.32*p.grain));
                    Scour[i]+=(stress-Scour[i])*Math.Min(1,dt*(stress>Scour[i]?.68:.19));
                    lip*=Math.Max(.15,.53+1.12*p.grain+.55*Math.Max(-1,Math.Min(1,normal))-.46*Scour[i]);
                }
                double head=H[i]-lip;
                if(p.target!=null)head-=Math.Max(0,p.target.H[p.j]+p.target.Floor[p.j]-floor);
                if(head<=0)continue;
                double aperture=0;
                // Integrate free width up the mobile part of the snow column (overtopping).
                for(int k=0;k<4;k++)aperture+=.25*Flux.Open(bridged,p.ax,p.az,p.bx,p.bz,floor+H[i]-head*((k+.5)*.25));
                double vol=rate*head*aperture*Area;
                if(p.target!=null){
                    var t=p.target;int j=p.j;
                    vol=Math.Min(vol,Math.Max(0,t.room[j]-t.H[j]-t.next[j])*t.Area);
                    t.next[j]+=vol/t.Area;
                }else export+=vol;
                next[i]-=vol/Area;
            }
            return export;
        }
        // The ordinary diffusion pass advances one weather tick. A separate bounded
        // avalanche pass releases excess slope at fast-growing fronts within that tick.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        void Settle(int i,int j,double allowed){
            if(room[i]<=0||room[j]<=0)return;
            double d=H[i]+Floor[i]-H[j]-Floor[j];
            if(Math.Abs(d)<=allowed)return;
            if(d<0){int tmp=i;i=j;j=tmp;d=-d;}
            double free=H[i]-Math.Max(0,Floor[j]-Floor[i]);
            if(free<=allowed)return;
            double transfer=Math.Min(room[j]-H[j],.39*Math.Min(d-allowed,free-allowed));
            if(transfer<=0)return;
            H[i]-=transfer;H[j]+=transfer;
        }
        // Adding diagonal exchanges reduces axial ridges at point sources. The two
        // orthogonal passages must both be open at the lower free surface.
        void Diagonal(int a,int m,int n,int b,double allowed){
            if(room[m]<=0||room[n]<=0)return;
            double level=Math.Min(H[a]+Floor[a],H[b]+Floor[b]);
            if(Math.Max(Floor[m],Floor[n])>level||Math.Min(Floor[m]+room[m],Floor[n]+room[n])<level)return;
            Settle(a,b,allowed);
        }
        public void Commit(){
            for(int i=0;i<H.Length;i++)H[i]+=next[i];
            if(!Unified)return;
            // Symmetric ordering limits directional bias. Never tunnel through a blocked cell.
            for(int j=0;j<Nz;j++)for(int i=0;i<Nx;i++){
                int n=i+Nx*j;
                if(i+1<Nx)Settle(n,n+1,.56*Du);
                if(j+1<Nz)Settle(n,n+Nx,.56*Dv);
            }
            double limit=.56*Math.Sqrt(Du*Du+Dv*Dv);
            foreach(int n in nearWind){
                if(n%Nx==Nx-1||n+Nx+1>=H.Length)continue;
                Diagonal(n,n+1,n+Nx,n+Nx+1,limit);
                Diagonal(n+1,n,n+Nx+1,n+Nx,limit);
            }
            for(int j=Nz-1;j>=0;j--)for(int i=Nx-1;i>=0;i--){
                int n=i+Nx*j;
                if(j>0)Settle(n,n-Nx,.56*Dv);
                if(i>0)Settle(n,n-1,.56*Du);
            }
        }
    }
}