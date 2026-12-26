using System;

namespace JianXiu.Snow
{
    // Read-only swept contacts for visible precipitation. Receivers account for snow mass.
    // All positions are metres. Heights are clipped before testing the horizontal section.
    internal sealed class ColumnFlight
    {
        internal struct Point {
            internal readonly double x,y,z;
            internal Point(double x,double y,double z){this.x=x;this.y=y;this.z=z;}
            public static Point operator -(Point a,Point b)=>new Point(a.x-b.x,a.y-b.y,a.z-b.z);
            internal Point At(Point d,double t)=>new Point(x+t*d.x,y+t*d.y,z+t*d.z);
            internal static Point Cross(Point a,Point b)=>new Point(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
            internal static double Dot(Point a,Point b)=>a.x*b.x+a.y*b.y+a.z*b.z;
        }

        static bool Clip(double x,double dx,double lo,double hi,ref double first,ref double last){
            if(dx==0)return x>=lo && x<=hi;
            double a=(lo-x)/dx,b=(hi-x)/dx;
            first=Math.Max(first,Math.Min(a,b));last=Math.Min(last,Math.Max(a,b));
            return first<=last;
        }

        sealed class Shaft {
            internal readonly double x,z,bottom,top,r;
            readonly double inner;
            readonly float[] rings,bearings;
            readonly Point[] side;

            internal Shaft(Solid s,ShaftContact profile){
                x=s.Px(s.W*.5,s.D*.5);z=s.Pz(s.W*.5,s.D*.5);
                bottom=s.Bottom;top=s.Top;r=inner=s.W*.5;
                if(profile==null)return;
                profile.FlightSections(out rings,out bearings,out float[] radii);
                int count=bearings.Length;side=new Point[radii.Length];
                r=0;inner=double.PositiveInfinity;
                for(int i=0;i<count;i++){
                    double a=bearings[i],c=Math.Cos(a),sin=Math.Sin(a);
                    double next=i+1<count?bearings[i+1]:2*Math.PI;
                    double cosHalf=Math.Cos((next-a)*.5);
                    for(int row=0;row<rings.Length;row++){
                        int k=row*count+i;double radius=radii[k];
                        side[k]=new Point(c*radius,rings[row],sin*radius);
                        r=Math.Max(r,radius);
                        inner=Math.Min(inner,cosHalf*Math.Min(radius,radii[row*count+(i+1)%count]));
                    }
                }
            }
            static int FloorIndex(float[] axis,double x){
                int lo=0,hi=axis.Length;
                while(lo+1<hi){int mid=lo+(hi-lo)/2;if(axis[mid]<=x)lo=mid;else hi=mid;}
                return lo;
            }
            int Sector(Point p){
                double a=Math.Atan2(p.z,p.x);
                return FloorIndex(bearings,a<0?a+2*Math.PI:a);
            }
            static double PolarCross(Point a,Point b)=>a.x*b.z-a.z*b.x;
            bool Inside(Point p,int row,int i){
                // Intersect the side quad with this height, retaining its mesh diagonal.
                int n=bearings.Length,k=row*n+i,j=row*n+(i+1)%n;
                double t=(p.y-rings[row])/(rings[row+1]-rings[row]);
                Point middle=side[j].At(side[k+n]-side[j],t);
                Point a,b;
                if(PolarCross(p,middle)>=0){a=side[k].At(side[k+n]-side[k],t);b=middle;}
                else{a=middle;b=side[j].At(side[j+n]-side[j],t);}
                // At an endpoint the diagonal collapses onto an angular boundary.
                if(a.x==b.x && a.z==b.z)return p.x*p.x+p.z*p.z<=a.x*a.x+a.z*a.z;
                return PolarCross(b-a,p-a)>=-1e-13;
            }
            static bool Triangle(Point a,Point d,Point v,Point w,Point last){
                Point e=w-v,f=last-v,p=Point.Cross(d,f);
                double det=Point.Dot(e,p);if(Math.Abs(det)<1e-18)return false;
                Point s=a-v,q=Point.Cross(s,e);
                double u=Point.Dot(s,p)/det,b=Point.Dot(d,q)/det,t=Point.Dot(f,q)/det;
                const double eps=1e-10;
                return u>=-eps && b>=-eps && u+b<=1+eps && t>=-eps && t<=1+eps;
            }
            internal bool Hit(Point world,Point d){
                Point p=new Point(world.x-x,world.y-bottom,world.z-z);
                double t0=0,t1=1;
                if(!Clip(p.y,d.y,0,top-bottom,ref t0,ref t1))return false;
                double denom=d.x*d.x+d.z*d.z;
                double near=denom==0?t0:Math.Max(t0,Math.Min(t1,-(p.x*d.x+p.z*d.z)/denom));
                Point closest=p.At(d,near);double dist=closest.x*closest.x+closest.z*closest.z;
                if(dist>r*r)return false;
                if(side==null||dist<=inner*inner)return true;
                Point a=p.At(d,t0),b=p.At(d,t1);
                int i0=Sector(a),i1=Sector(b),n=bearings.Length;
                int row0=Math.Min(rings.Length-2,FloorIndex(rings,a.y)),row1=Math.Min(rings.Length-2,FloorIndex(rings,b.y));
                if(Inside(a,row0,i0)||Inside(b,row1,i1))return true;
                Point segment=b-a;
                int step=PolarCross(a,b)>=0?1:n-1;
                for(int i=i0;;i=(i+step)%n){
                    for(int row=Math.Min(row0,row1);row<=Math.Max(row0,row1);row++){
                        int k=row*n+i,j=row*n+(i+1)%n;
                        if(Triangle(a,segment,side[k],side[k+n],side[j])||Triangle(a,segment,side[j],side[k+n],side[j+n]))return true;
                    }
                    if(i==i1)break;
                }
                return false;
            }
        }
        sealed class Node {
            readonly double minX,maxX,minY,maxY,minZ,maxZ;
            readonly Node left,right;
            readonly Shaft leaf;
            internal Node(Shaft[] shapes,int first,int count){
                minX=minY=minZ=double.PositiveInfinity;maxX=maxY=maxZ=double.NegativeInfinity;
                for(int i=first;i<first+count;i++){
                    Shaft b=shapes[i];minX=Math.Min(minX,b.x-b.r);maxX=Math.Max(maxX,b.x+b.r);
                    minZ=Math.Min(minZ,b.z-b.r);maxZ=Math.Max(maxZ,b.z+b.r);
                    minY=Math.Min(minY,b.bottom);maxY=Math.Max(maxY,b.top);
                }
                if(count==1){leaf=shapes[first];return;}
                bool alongX=maxX-minX>=maxZ-minZ;
                Array.Sort(shapes,first,count,alongX?CompareX:CompareZ);
                int split=count/2;left=new Node(shapes,first,split);right=new Node(shapes,first+split,count-split);
            }
            static readonly System.Collections.Generic.Comparer<Shaft> CompareX=System.Collections.Generic.Comparer<Shaft>.Create((a,b)=>a.x.CompareTo(b.x));
            static readonly System.Collections.Generic.Comparer<Shaft> CompareZ=System.Collections.Generic.Comparer<Shaft>.Create((a,b)=>a.z.CompareTo(b.z));
            internal bool Hit(Point a,Point d){
                double t=0,u=1;
                if(!Clip(a.y,d.y,minY,maxY,ref t,ref u)||!Clip(a.x,d.x,minX,maxX,ref t,ref u)||!Clip(a.z,d.z,minZ,maxZ,ref t,ref u))return false;
                return leaf!=null?leaf.Hit(a,d):left.Hit(a,d)||right.Hit(a,d);
            }
        }
        readonly Node root;
        internal ColumnFlight(Solid[] geometry,int bakedStart,ShaftContact[] profiles){
            var columns=new System.Collections.Generic.List<Shaft>();
            for(int i=0;i<geometry.Length;i++){
                if(!geometry[i].Round)continue;
                var profile=profiles!=null && i>=bakedStart?profiles[i-bakedStart]:null;
                columns.Add(new Shaft(geometry[i],profile));
            }
            if(columns.Count>0)root=new Node(columns.ToArray(),0,columns.Count);
        }
        internal bool Crossed(double ax,double ay,double az,double bx,double by,double bz){
            return root!=null&&root.Hit(new Point(ax,ay,az),new Point(bx-ax,by-ay,bz-az));
        }
    }
}
