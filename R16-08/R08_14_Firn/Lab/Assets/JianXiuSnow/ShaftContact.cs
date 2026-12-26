using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace JianXiu.Snow
{
    // Horizontal radial sections of the actual side mesh, in shaft-local metres.
    // Mortise openings and non-star-shaped sections must use the general mesh receiver.
    internal sealed class ShaftContact
    {
        readonly float[] heights, bearings, radii;
        const double Turn=2*Math.PI;

        ShaftContact(float[] heights,float[] bearings,float[] radii){
            this.heights=heights;this.bearings=bearings;this.radii=radii;
        }
        // Coordinates are immutable after loading. Particle contact uses the same mesh sections as the snow skin.
        internal void FlightSections(out float[] y,out float[] theta,out float[] radius){
            y=heights;theta=bearings;radius=radii;
        }
        static void Require(bool valid){
            if(!valid)throw new InvalidDataException("Invalid shaft contact profile");
        }
        static bool Match(byte[] a,byte[] b){
            if(a.Length!=32||b.Length!=32)return false;
            for(int i=0;i<32;i++)if(a[i]!=b[i])return false;
            return true;
        }
        static float[] Axis(BinaryReader reader,int count){
            var values=new float[count];
            for(int i=0;i<count;i++){
                float v=reader.ReadSingle();
                Require(!float.IsNaN(v)&&!float.IsInfinity(v)&&(i==0?v==0:v>values[i-1]));
                values[i]=v;
            }
            return values;
        }
        internal static ShaftContact[] Read(string path,Solid[] bodies,Lazy<byte[]> bedHash){
            if(!File.Exists(path))return null;
            byte[] data=File.ReadAllBytes(path);
            Require(data.Length>=76);
            int bodyEnd=data.Length-32;
            using(var sha=SHA256.Create())
            using(var input=new BinaryReader(new MemoryStream(data,false))){
                input.BaseStream.Position=bodyEnd;
                Require(Match(input.ReadBytes(32),sha.ComputeHash(data,0,bodyEnd)));
                input.BaseStream.Position=0;
                Require(input.ReadUInt32()==0x4353584a && input.ReadUInt32()==1 &&
                        input.ReadUInt32()==bodies.Length && Match(input.ReadBytes(32),bedHash.Value));
                var profiles=new ShaftContact[bodies.Length];
                for(int id=0;id<profiles.Length;id++){
                    int h=checked((int)input.ReadUInt32()),a=checked((int)input.ReadUInt32());
                    if(h==0&&a==0)continue;
                    Require(h>=2 && a>=3 && ((long)h*a+h+a)<=(bodyEnd-input.BaseStream.Position)/4);
                    var heights=Axis(input,h);var bearings=Axis(input,a);
                    Require(Math.Abs(heights[h-1]-(bodies[id].Top-bodies[id].Bottom))<.0005);
                    for(int i=0;i<a;i++){
                        double next=i+1<a?bearings[i+1]:Turn;
                        Require(next-bearings[i]>0 && next-bearings[i]<Math.PI);
                    }
                    var radii=new float[checked(h*a)];
                    for(int i=0;i<radii.Length;i++){
                        radii[i]=input.ReadSingle();
                        Require(radii[i]>0 && !float.IsInfinity(radii[i]));
                    }
                    profiles[id]=new ShaftContact(heights,bearings,radii);
                }
                Require(input.BaseStream.Position==bodyEnd);
                return profiles;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Site {
            internal float x,y,z,w;
            internal Site(double x,double y,double z){
                this.x=(float)x;this.y=(float)y;this.z=(float)z;w=0;
            }
        }
        // Distribute samples between nearby authored creases. A target can move at
        // most half a display cell; multiple creases in one cell favour the sharpest.
        static double[] DisplayAxis(int count,double length,float[] knots,double[] strength){
            var positions=new double[count];var ranks=new double[count];
            positions[count-1]=length;ranks[count-1]=1;
            for(int j=1;j<knots.Length;j++){
                int id=(int)Math.Round(knots[j]*(count-1)/length);
                if(id<=0||id>=count-1||strength[j]<=ranks[id])continue;
                positions[id]=knots[j];ranks[id]=strength[j];
            }
            for(int first=0,last=1;last<count;last++){
                if(ranks[last]==0)continue;
                for(int k=first+1;k<last;k++)
                    positions[k]=positions[first]+(positions[last]-positions[first])*(k-first)/(last-first);
                first=last;
            }
            return positions;
        }
        double[] FacetCorners(){
            int n=bearings.Length;var strength=new double[n];
            for(int j=0;j<n;j++){
                int lo=(j+n-1)%n,hi=(j+1)%n;
                double before=(bearings[j]-bearings[lo]+Turn)%Turn,after=(bearings[hi]-bearings[j]+Turn)%Turn;
                for(int row=0;row<heights.Length;row++){
                    int at=row*n;double m=radii[at+j],l=radii[at+lo],h=radii[at+hi];
                    double left=Math.Atan2(m-l*Math.Cos(before),l*Math.Sin(before));
                    double right=Math.Atan2(h*Math.Cos(after)-m,h*Math.Sin(after));
                    double turn=Math.Abs(left-right);
                    if(turn>.001)strength[j]=Math.Max(strength[j],turn);
                }
            }
            return strength;
        }
        // The small header maps each display row to source sections. Only the original
        // section rows are stored on the GPU. Between bearings we intersect the chord
        // joining two mesh samples, so a polygonal side stays planar.
        internal Site[] BuildGrid(int nx,int nz){
            int h=heights.Length,a=bearings.Length;
            var result=new Site[checked(nz+nx*h)];
            var heightKnots=new double[h];
            for(int i=0;i<h;i++)heightKnots[i]=1;
            var ys=DisplayAxis(nz,heights[h-1],heights,heightKnots);
            var angles=DisplayAxis(nx,Turn,bearings,FacetCorners());
            int ring=0;
            for(int y=0;y<nz;y++){
                double v=ys[y];
                while(ring+2<h && heights[ring+1]<v)ring++;
                double inv=1.0/(heights[ring+1]-heights[ring]);
                result[y]=new Site(ring,(v-heights[ring])*inv,inv);
                result[y].w=(float)(v/heights[h-1]);
            }
            int j=0;
            for(int x=0;x<nx;x++){
                if(x==nx-1){
                    for(int r=0;r<h;r++){
                        result[nz+r*nx+x]=result[nz+r*nx];result[nz+r*nx+x].z=1;
                    }
                    break;
                }
                double theta=angles[x];
                while(j+1<a && bearings[j+1]<=theta)j++;
                int k=(j+1)%a;
                double t0=bearings[j],t1=k==0?Turn:bearings[k];
                double span=Math.Sin(t1-t0);
                double s0=Math.Sin(t1-theta),s1=Math.Sin(theta-t0);
                double c0=Math.Cos(t1-theta),c1=Math.Cos(theta-t0);
                for(int r=0;r<h;r++){
                    double l=radii[r*a+j],u=radii[r*a+k],den=s0/l+s1/u;
                    double radius=span/den;
                    result[nz+r*nx+x]=new Site(radius,radius*(c0/l-c1/u)/den,theta/Turn);
                }
            }
            return result;
        }
    }
}
