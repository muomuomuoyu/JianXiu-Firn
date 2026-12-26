using System;
using System.IO;
using UnityEngine;

namespace JianXiu.Snow
{
    // Immutable during flight. Each XZ cell holds all of its supports, high to low.
    sealed class FlightSupports
    {
        readonly int[] offsets;
        readonly ushort[] heights;
        int[] rowIds;
        long nodeStartOffset;
        readonly int nx,nz,wide;
        readonly float[] high;
        readonly float originX,originZ,pitch,bottom,heightScale;
        float highest=float.NegativeInfinity;
        int lastColumn=-1;
        ushort lastHeight;
        bool sorted=true;
        public float Bottom=>bottom;

        public FlightSupports(int nx,int nz,float x,float z,float pitch,float bottom,float top,int count){
            this.nx=nx;this.nz=nz;originX=x;originZ=z;this.pitch=pitch;this.bottom=bottom;
            wide=(nx+31)>>5;
            high=new float[wide*((nz+31)>>5)];
            Array.Fill(high,float.NegativeInfinity);
            heightScale=65535f/Mathf.Max(.001f,top-bottom);
            offsets=new int[checked(nx*nz+1)];heights=new ushort[count];
        }
        int Column(float x,float z){
            int i=Mathf.RoundToInt((x-originX)/pitch),j=Mathf.RoundToInt((z-originZ)/pitch);
            return i>=0&&i<nx&&j>=0&&j<nz?j*nx+i:-1;
        }
        ushort Pack(float y)=>(ushort)Mathf.Clamp(Mathf.RoundToInt((y-bottom)*heightScale),0,65535);
        public void Add(int row,float x,float y,float z){
            int k=Column(x,z);
            if(k<0)throw new InvalidDataException("Flight receiver outside its grid");
            ushort packed=Pack(y);highest=Mathf.Max(highest,y);
            if(k<lastColumn||(k==lastColumn&&packed>lastHeight))sorted=false;
            heights[row]=packed;offsets[k+1]++;lastColumn=k;lastHeight=packed;
        }
        public void Finish(BinaryReader input,long nodeStart){
            nodeStartOffset=nodeStart;
            for(int k=1;k<offsets.Length;k++)offsets[k]+=offsets[k-1];
            // Maxima must include all unsorted and overlapping storeys.
            // Rebuild using sorted first entries at the end of Finish.
            if(sorted){SealBounds();return;}
            // Older or custom bakes may interleave floors or omit columns.
            long restore=input.BaseStream.Position;
            try{
                int[] cursor=(int[])offsets.Clone();
                rowIds=new int[heights.Length];
                input.BaseStream.Position=nodeStart;
                const int chunk=65536;
                var words=new float[11*chunk];
                var raw=new byte[44*chunk];
                for(int at=0;at<heights.Length;at+=chunk){
                    int n=Math.Min(chunk,heights.Length-at),size=n*44;
                    SnowInput.Fill(input,raw,size);
                    Buffer.BlockCopy(raw,0,words,0,size);
                    for(int i=0;i<n;i++){
                        int b=i*11,k=Column(words[b],words[b+2]);
                        int slot=cursor[k]++;
                        heights[slot]=Pack(words[b+1]);rowIds[slot]=at+i;
                    }
                }
                for(int k=0;k<offsets.Length-1;k++){
                    int start=offsets[k],length=offsets[k+1]-start;
                    if(length<2)continue;
                    Array.Sort(heights,rowIds,start,length);
                    Array.Reverse(heights,start,length);Array.Reverse(rowIds,start,length);
                }
            }finally{input.BaseStream.Position=restore;}
            SealBounds();
        }
        void SealBounds(){
            for(int i=0;i<offsets.Length-1;i++){
                if(offsets[i]==offsets[i+1])continue;
                int page=((i%nx)>>5)+wide*((i/nx)>>5);
                high[page]=Mathf.Max(high[page],bottom+heights[offsets[i]]/heightScale+.006f);
            }
        }
        internal Func<int,float> ExactHeights(BinaryReader source){
            var cache=new System.Collections.Generic.Dictionary<int,float>();
            return row=>{
                if(!cache.TryGetValue(row,out float y)){
                    source.BaseStream.Position=nodeStartOffset+row*44L+4;
                    y=source.ReadSingle();cache.Add(row,y);
                }
                return y;
            };
        }
        internal int ReceiverBelow(float x,float z,double releaseY,Func<int,float> exactHeight){
            int k=Column(x,z);
            if(k<0||releaseY<bottom)return -1;
            double top=(releaseY-bottom)*heightScale;
            for(int i=offsets[k];i<offsets[k+1];i++){
                int h=heights[i];
                if(h>top+.51)continue;
                int end=i+1;
                while(end<offsets[k+1]&&heights[end]==h)end++;
                int row=rowIds==null?i:rowIds[i];
                if(end==i+1&&h<top-.51)return row;
                // Resolve nearly coincident ledges against source geometry. Rounding a
                // height on the wrong side of the release can select an entire storey above.
                int best=-1;float bestY=float.NegativeInfinity;
                for(;i<end;i++){
                    row=rowIds==null?i:rowIds[i];float y=exactHeight(row);
                    if(y<=releaseY&&(y>bestY||(y==bestY&&row<best))){best=row;bestY=y;}
                }
                if(best>=0)return best;
                i=end-1;
            }
            return -1;
        }
        bool Hit(int x,int z,float low,float high){
            if(x<0||x>=nx||z<0||z>=nz)return false;
            int k=z*nx+x,start=offsets[k],end=offsets[k+1];
            if(start==end)return false;
            // Height quantisation contributes at most half a step of error.
            low=(low-bottom)*heightScale-.5f;high=(high-bottom)*heightScale+.5f;
            if(heights[start]<low||heights[end-1]>high)return false;
            for(int i=start;i<end;i++){
                int y=heights[i];
                if(y<low)break;
                if(y<=high)return true;
            }
            return false;
        }
        public bool Crossed(Vector3 before,Vector3 after){
            if(after.y>before.y||after.y>highest+.004f||before.y<bottom-.004f)return false;
            // Walk the 2 cm horizontal cells touched by the trajectory, testing
            // only the segment's vertical interval inside each of them.
            float u=(before.x-originX)/pitch+.5f,v=(before.z-originZ)/pitch+.5f;
            int x=Mathf.FloorToInt(u),z=Mathf.FloorToInt(v);
            float du=(after.x-before.x)/pitch,dv=(after.z-before.z)/pitch,dy=after.y-before.y;
            // Conservative swept AABB. Coarse blocks can reject a segment
            // above every roof below it. Survivors still use the exact DDA.
            float endX=u+du,endZ=v+dv;
            if((x<0&&endX<0)||(x>=nx&&endX>=nx)||(z<0&&endZ<0)||(z>=nz&&endZ>=nz))return false;
            if((uint)x<nx&&(uint)z<nz&&after.y>high[(x>>5)+wide*(z>>5)]&&
                (x>>5)==(Mathf.FloorToInt(endX)>>5)&&(z>>5)==(Mathf.FloorToInt(endZ)>>5))return false;
            int sx=du>0?1:-1,sz=dv>0?1:-1;
            float dx=Mathf.Abs(du)>1e-7f?1f/Mathf.Abs(du):float.PositiveInfinity;
            float dz=Mathf.Abs(dv)>1e-7f?1f/Mathf.Abs(dv):float.PositiveInfinity;
            float tx=float.IsInfinity(dx)?dx:((sx>0?x+1:x)-u)/du;
            float tz=float.IsInfinity(dz)?dz:((sz>0?z+1:z)-v)/dv;
            float t=0;
            while(true){
                float next=Mathf.Min(1f,Mathf.Min(tx,tz));
                if(Hit(x,z,before.y+dy*next-.003f,before.y+dy*t+.003f))return true;
                if(next>=1)return false;
                if(tx<=next){tx+=dx;x+=sx;}
                if(tz<=next){tz+=dz;z+=sz;}
                t=next;
            }
        }
    }
}
