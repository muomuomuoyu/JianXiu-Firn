using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace JianXiu.Snow
{
    // Each group of 512 receiver words owns a local palette. 4 indices
    // per word, then absolute page bases, then the original 32-bit words.
    // Fine patterns follow the last page. Never quantize the visibility.
    internal static class SkyPages14 {
        const int Page=512,Block=65536;
        internal static ComputeBuffer Upload(BinaryReader input,int count,bool raw,
                Action<uint[],int,int> convert,uint[] tail=null,int[] writable=null){
            if(count<=0 || !BitConverter.IsLittleEndian)throw new InvalidDataException("Invalid visibility platform or count");
            int indices=(count+3)/4,pages=(count+Page-1)/Page;
            long origin=input.BaseStream.Position;
            var bytes=new byte[4*Block];
            var source=new uint[Block];
            var codes=new uint[Block/4];
            var starts=new uint[pages];
            var entries=new uint[Block];
            var seen=new System.Collections.Generic.Dictionary<uint,int>(256);
            ComputeBuffer buffer=null;
            int total=0;
            try{
                // Count, then upload bounded chunks directly into final storage.
                // No complete uncompressed table on the CPU or GPU at any time.
                for(int pass=0;pass<2;pass++){
                    input.BaseStream.Position=origin;
                    int mutable=0,baseWord=checked(indices+pages);
                    for(int first=0;first<count;first+=Block){
                        int n=Math.Min(Block,count-first);
                        SnowInput.Fill(input,bytes,n*4);
                        Buffer.BlockCopy(bytes,0,source,0,n*4);
                        convert?.Invoke(source,first,n);
                        Array.Clear(codes,0,(n+3)/4);
                        int used=0;
                        for(int p=0;p<n;p+=Page){
                            seen.Clear();
                            int begin=used,length=Math.Min(Page,n-p);
                            bool plain=false;
                            for(int i=p;i<p+length;i++){
                                bool own=writable!=null && mutable<writable.Length && writable[mutable]==first+i;
                                if(own)mutable++;
                                if(plain)continue;
                                uint v=source[i];
                                if(own || !seen.TryGetValue(v,out int slot)){
                                    slot=used-begin;
                                    if(slot>=256){plain=true;continue;}
                                    if(!own)seen.Add(v,slot);
                                    entries[used++]=v;
                                }
                                codes[i>>2]|=(uint)slot<<((i&3)*8);
                            }
                            if(plain){
                                Array.Copy(source,p,entries,begin,length);
                                used=begin+length;
                            }
                            int page=(first+p)/Page;
                            uint descriptor=(uint)checked(baseWord+begin)|(plain?0x80000000u:0u);
                            if(pass==1 && starts[page]!=descriptor)throw new InvalidDataException("Visibility changed while loading");
                            starts[page]=descriptor;
                        }
                        if(pass==1){
                            buffer.SetData(codes,0,first/4,(n+3)/4);
                            buffer.SetData(entries,0,baseWord,used);
                        }
                        baseWord=checked(baseWord+used);
                    }
                    if(mutable!=(writable?.Length??0))throw new InvalidDataException("Unsorted visibility aperture");
                    if(pass==0){
                        total=baseWord;
                        buffer=new ComputeBuffer(checked(total+(tail?.Length??0)),4,raw?ComputeBufferType.Raw:ComputeBufferType.Default);
                    }else if(total!=baseWord)throw new InvalidDataException("Visibility length changed");
                }
                buffer.SetData(starts,0,indices,pages);
                if(tail!=null && tail.Length>0)buffer.SetData(tail,0,total,tail.Length);
                return buffer;
            }catch{buffer?.Dispose();throw;}
        }
    }

    // Incoming straight-ray visibility for configured wind/fall ratios.
    // Existing weak-wind footprints and unsupported winds stay unchanged.
    internal sealed class StormSkyProfiles : IDisposable
    {
        const uint Valid=0x80000000u;
        const float Inner=.001f,Outer=.05f;
        Vector2[] directions=Array.Empty<Vector2>();
        internal ComputeBuffer Words { get; private set; }
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        Grid grid;
        int fineUniformPlusOne,tailStart;
        static float Support(float distance){
            float t=Mathf.Clamp01((distance-Inner)/(Outer-Inner));
            return 1f-t*t*(3f-2f*t);
        }
        StormSkyProfiles(){}
        static StormSkyProfiles Disabled(){
            var p=new StormSkyProfiles();
            p.Words=new ComputeBuffer(1,4);
            p.Words.SetData(new uint[1]);
            return p;
        }
        internal static StormSkyProfiles Load(string bedPath,int count,Lazy<byte[]> bedDigest){
            string path=bedPath+".storm";
            if(!File.Exists(path))return Disabled();
            var profile=new StormSkyProfiles();
            try{
                using var input=new BinaryReader(File.OpenRead(path));
                uint magic=input.ReadUInt32(),version=input.ReadUInt32();
                if(magic!=0x5453584au||(version!=1&&version!=2)||input.ReadUInt32()!=count)
                    throw new InvalidDataException("Invalid storm visibility header");
                uint n=input.ReadUInt32();
                if(n<1||n>31)
                    throw new InvalidDataException("Invalid storm visibility length");
                var hash=input.ReadBytes(32);var original=bedDigest.Value;
                if(hash.Length!=32||original.Length!=32)throw new InvalidDataException("Invalid receiver digest");
                for(int i=0;i<32;i++)if(hash[i]!=original[i])throw new InvalidDataException("Storm visibility receiver changed; rebake");
                // The second digest is source-geometry provenance; the installer
                // checks it against the archive. Runtime binds the receiver hash.
                if(input.ReadBytes(32).Length!=32)throw new EndOfStreamException();
                profile.directions=new Vector2[(int)n];
                for(int i=0;i<(int)n;i++){
                    var d=new Vector2(input.ReadSingle(),input.ReadSingle());
                    if(!Finite(d.x)||!Finite(d.y)||d.magnitude<1.08f-1e-6f||d.magnitude>32.00001f)
                        throw new InvalidDataException("Invalid storm wind ratio");
                    profile.directions[i]=d;
                }
                if(version==2)profile.grid=new Grid(input,profile.directions);
                for(int i=0;i<(int)n;i++)for(int j=0;j<i;j++){
                    var d=profile.directions[i];var e=profile.directions[j];
                    if(profile.grid!=null&&profile.grid.Contains(i)&&profile.grid.Contains(j)){
                        if(d.Equals(e))throw new InvalidDataException("Duplicate storm grid vector");
                    }else if((d-e).magnitude<=Outer*(d.magnitude+e.magnitude)+1e-6f)
                        throw new InvalidDataException("Overlapping isolated storm profiles");
                }
                if(input.BaseStream.Length-input.BaseStream.Position!=4L*count)
                    throw new InvalidDataException("Invalid storm visibility length");
                long wordOffset=input.BaseStream.Position;
                FineStore fine=FineStore.TryRead(path,count,(int)n,profile.grid,input.BaseStream,wordOffset);
                int covered;
                try{
                    covered=profile.Upload(input,count,(int)n,fine);
                }catch(Exception e) when(fine!=null){
                    profile.Dispose();
                    Debug.LogWarning("Fine storm upload unavailable; retrying the primary grid: "+e.Message);
                    input.BaseStream.Position=wordOffset;
                    fine=null;
                    covered=profile.Upload(input,count,(int)n,null);
                }
                if(fine!=null){
                    profile.fineUniformPlusOne=profile.grid.BaseBit+1;
                    profile.grid=profile.grid.Refined();
                }
                Debug.Log($"Snow storm visibility: {covered}/{count} receivers, {n} directional profiles");
                return profile;
            }catch(Exception e){
                profile.Dispose();
                Debug.LogWarning("Storm visibility unavailable; using legacy incidence: "+e.Message);
                return Disabled();
            }
        }
        int Upload(BinaryReader input,int count,int directionsCount,FineStore fine){
            uint allowed=Valid|((1u<<directionsCount)-1u);
            int range=0,covered=0;
            Words=SkyPages14.Upload(input,count,false,(words,first,length)=>{
                if(first==0){covered=0;range=0;}
                for(int i=0;i<length;i++){
                    uint w=words[i];
                    if((w&~allowed)!=0||(w!=0&&(w&Valid)==0))
                        throw new InvalidDataException("Invalid storm visibility flags");
                    if((w&Valid)!=0)covered++;
                }
                fine?.Encode(words,first,length,ref range);
            },fine?.Patterns);
            tailStart=Words.count-(fine?.Patterns.Length??0);
            Debug.Log($"SNOW_SKY_PAGES storm={tailStart*4L} sites={count}");
            if(covered==0)throw new InvalidDataException("Empty storm visibility cache");
            return covered;
        }
        internal void Select(ComputeShader shader,Vector2 flow){
            // Retain the previous compact support for isolated measurements.
            float best=float.PositiveInfinity;int index=0;
            for(int i=0;i<directions.Length;i++){
                float d=(flow-directions[i]).magnitude/directions[i].magnitude;
                if(d<best){best=d;index=i;}
            }
            float blend=Finite(best)?Support(best):0f;
            Vector4 otherBits=Vector4.zero,mix=Vector4.zero;
            if(grid!=null&&Finite(best))
                grid.Select(flow,best,ref index,ref blend,out otherBits,out mix);
            shader.SetVector("StormOtherBits",otherBits);
            shader.SetVector("StormMix",mix);
            shader.SetInt("StormTail14",tailStart);
            shader.SetInt("StormBit",index);
            shader.SetInt("StormFineUniformPlusOne",fineUniformPlusOne);
            shader.SetFloat("StormBlend",blend);
        }
        // Mixed receivers point to three words in a shared dictionary at the
        // end of the existing GPU buffer. Plain receivers infer the two added
        // words by repeating one measured bit from the original word.
        sealed class FineStore
        {
            internal readonly uint[] Patterns;
            readonly int[] ranges;
            readonly int receivers;

            FineStore(int n,int patterns,int spans){
                receivers=n;Patterns=new uint[checked(3*patterns)];ranges=new int[checked(3*spans)];
            }
            static void Require(bool valid){
                if(!valid)throw new InvalidDataException("Invalid fine storm archive");
            }
            static bool SameHash(byte[] a,byte[] b){
                if(a.Length!=32||b.Length!=32)return false;
                for(int i=0;i<32;i++)if(a[i]!=b[i])return false;
                return true;
            }
            internal static FineStore TryRead(string primary,int count,int coarse,Grid grid,Stream baseFile,long dataOffset){
                string path=primary+".fine";
                if(!File.Exists(path))return null;
                try{
                    using var f=new BinaryReader(File.OpenRead(path));
                    Require(grid!=null&&coarse<=30);
                    Require(f.ReadUInt32()==0x5253584au&&f.ReadUInt32()==1&&f.ReadUInt32()==count);
                    int extra=checked((int)f.ReadUInt32());
                    Require(extra==grid.ExtraCount&&extra>=1&&extra<=64&&f.ReadUInt32()==grid.BaseBit);
                    int nd=checked((int)f.ReadUInt32()),nr=checked((int)f.ReadUInt32());
                    Require(nd<=nr&&nr<=count&&count+3L*nd<=1L<<30);
                    byte[] primaryHash=f.ReadBytes(32),bodyHash=f.ReadBytes(32);
                    long offset=f.BaseStream.Position;
                    Require(f.BaseStream.Length-offset==12L*(nd+(long)nr));
                    using var sha=SHA256.Create();
                    baseFile.Position=0;
                    Require(SameHash(sha.ComputeHash(baseFile),primaryHash));
                    Require(SameHash(sha.ComputeHash(f.BaseStream),bodyHash));
                    f.BaseStream.Position=offset;
                    var result=new FineStore(count,nd,nr);
                    for(int i=0;i<nd;i++){
                        uint main=f.ReadUInt32(),lo=f.ReadUInt32(),hi=f.ReadUInt32();
                        Require((main>>coarse)==0);
                        if(extra<32)Require((lo>>extra)==0);
                        if(extra<=32)Require(hi==0);
                        else if(extra<64)Require((hi>>(extra-32))==0);
                        result.Patterns[3*i]=main;result.Patterns[3*i+1]=lo;result.Patterns[3*i+2]=hi;
                    }
                    int previousEnd=0;
                    for(int i=0;i<nr;i++){
                        int start=checked((int)f.ReadUInt32()),length=checked((int)f.ReadUInt32());
                        int tag=checked((int)f.ReadUInt32());
                        Require(start>=previousEnd&&length>0&&(long)start+length<=count&&tag<nd);
                        previousEnd=start+length;
                        result.ranges[3*i]=start;result.ranges[3*i+1]=previousEnd;result.ranges[3*i+2]=tag;
                    }
                    // Stream the primary cache in blocks. Even a crafted overlap or
                    // valid-hash span pointing at a different original word falls back.
                    var block=new byte[65536*4];
                    int cached=-1;
                    for(int r=0;r<result.ranges.Length;r+=3){
                        uint expected=Valid|result.Patterns[3*result.ranges[r+2]];
                        for(int j=result.ranges[r];j<result.ranges[r+1];j++){
                            int b=j/65536;
                            if(cached!=b){
                                int bytes=Math.Min(65536,count-b*65536)*4;
                                baseFile.Position=dataOffset+4L*b*65536;
                                int stored=0;
                                while(stored<bytes){
                                    int got=baseFile.Read(block,stored,bytes-stored);
                                    if(got<=0)throw new EndOfStreamException();
                                    stored+=got;
                                }
                                cached=b;
                            }
                            int k=(j%65536)*4;
                            uint raw=(uint)(block[k]|(block[k+1]<<8)|(block[k+2]<<16)|(block[k+3]<<24));
                            Require(raw==expected);
                        }
                    }
                    return result;
                }catch(Exception e){
                    Debug.LogWarning("Fine storm visibility unavailable; using the primary grid: "+e.Message);
                    return null;
                }finally{
                    baseFile.Position=dataOffset;
                }
            }
            internal void Encode(uint[] words,int first,int length,ref int r){
                int upper=first+length;
                while(r<ranges.Length&&ranges[r]<upper){
                    int start=Math.Max(first,ranges[r]),end=Math.Min(upper,ranges[r+1]);
                    uint pointer=Valid|0x40000000u|(uint)(receivers+3*ranges[r+2]);
                    for(int i=start;i<end;i++)words[i-first]=pointer;
                    if(ranges[r+1]>upper)break;
                    r+=3;
                }
            }
        }
        // Rows of the calibrated patch follow increasing meteorological bearing;
        // columns follow increasing horizontal / settling-speed ratio. Other bits
        // in the same cache retain single-profile support.
        sealed class Grid
        {
            readonly int[,] bits;
            readonly bool[] members;
            readonly float[] angles,ratios;
            readonly float start;

            static float Bearing(Vector2 v)=>Mathf.Atan2(-v.x,-v.y)*Mathf.Rad2Deg;

            internal Grid(BinaryReader reader,Vector2[] directions)
            {
                int h=checked((int)reader.ReadUInt32()),r=checked((int)reader.ReadUInt32());
                if(h<2||r<2||(long)h*r>directions.Length)
                    throw new InvalidDataException("Invalid storm grid dimensions");
                bits=new int[h,r];members=new bool[directions.Length];
                angles=new float[h];ratios=new float[r];
                for(int i=0;i<h;i++)for(int j=0;j<r;j++){
                    int bit=reader.ReadByte();
                    if(bit>=members.Length||members[bit])
                        throw new InvalidDataException("Invalid storm grid index");
                    bits[i,j]=bit;members[bit]=true;
                }
                start=Bearing(directions[bits[0,0]]);
                for(int i=0;i<h;i++){
                    angles[i]=Mathf.DeltaAngle(start,Bearing(directions[bits[i,0]]));
                    if(i>0&&(angles[i]<=angles[i-1]||angles[i]-angles[i-1]>30f||angles[i]>150f))
                        throw new InvalidDataException("Invalid storm heading interval");
                    for(int j=0;j<r;j++){
                        Vector2 v=directions[bits[i,j]];
                        if(i==0){
                            ratios[j]=v.magnitude;
                            if(j>0&&(ratios[j]<=ratios[j-1]||ratios[j]>2f*ratios[j-1]))
                                throw new InvalidDataException("Invalid storm speed interval");
                        }
                        if(Mathf.Abs(Mathf.DeltaAngle(start,Bearing(v))-angles[i])>.001f
                           ||Mathf.Abs(v.magnitude-ratios[j])>1e-5f*ratios[j])
                            throw new InvalidDataException("Storm grid coordinates do not align");
                    }
                }
                for(int i=0;i<directions.Length;i++){
                    if(!members[i]&&Distance(directions[i],out _,out _) < .12f)
                        throw new InvalidDataException("Isolated storm profile overlaps the grid");
                }
            }
            internal int BaseBit=>bits[0,0];
            internal int ExtraCount=>(2*angles.Length-1)*(2*ratios.Length-1)-bits.Length;
            internal Grid Refined()=>new Grid(this);
            static float[] Subdivide(float[] axis){
                var refined=new float[2*axis.Length-1];
                for(int i=0;i<axis.Length;i++){
                    refined[2*i]=axis[i];
                    if(i+1<axis.Length)refined[2*i+1]=.5f*(axis[i]+axis[i+1]);
                }
                return refined;
            }
            Grid(Grid coarse){
                start=coarse.start;members=coarse.members;
                angles=Subdivide(coarse.angles);ratios=Subdivide(coarse.ratios);
                bits=new int[angles.Length,ratios.Length];
                int extra=32;
                for(int i=0;i<angles.Length;i++)for(int j=0;j<ratios.Length;j++)
                    bits[i,j]=((i|j)&1)==0?coarse.bits[i/2,j/2]:extra++;
            }
            internal bool Contains(int bit)=>members[bit];
            float Distance(Vector2 flow,out float angle,out float ratio)
            {
                angle=Mathf.Clamp(Mathf.DeltaAngle(start,Bearing(flow)),0f,angles[angles.Length-1]);
                ratio=Mathf.Clamp(flow.magnitude,ratios[0],ratios[ratios.Length-1]);
                float bearing=(start+angle)*Mathf.Deg2Rad;
                Vector2 onGrid=-ratio*new Vector2(Mathf.Sin(bearing),Mathf.Cos(bearing));
                return (flow-onGrid).magnitude/ratio;
            }
            static int Bracket(float[] axis,float value,out float t)
            {
                int i=0;
                while(i+2<axis.Length&&value>axis[i+1])i++;
                t=Mathf.Clamp01((value-axis[i])/(axis[i+1]-axis[i]));
                if(t<1e-5f)t=0f;
                if(t>1f-1e-5f)t=1f;
                return i;
            }
            internal void Select(Vector2 flow,float pointDistance,ref int bit,ref float blend,
                                 out Vector4 otherBits,out Vector4 mix)
            {
                otherBits=Vector4.zero;mix=Vector4.zero;
                if(!members[bit]&&pointDistance<Outer)return;
                blend=Support(Distance(flow,out float angle,out float ratio));
                if(blend<=0f){bit=0;return;}
                int i=Bracket(angles,angle,out float u),j=Bracket(ratios,ratio,out float t);
                Vector4 weights=new Vector4((1f-u)*(1f-t),(1f-u)*t,u*(1f-t),u*t);
                int primary=0;
                for(int k=1;k<4;k++)if(weights[k]>weights[primary])primary=k;
                bit=bits[i+primary/2,j+primary%2];
                if(weights[primary]==1f)return;
                int dest=0;
                for(int k=0;k<4;k++)if(k!=primary){
                    otherBits[dest]=bits[i+k/2,j+k%2];
                    mix[dest]=weights[k];dest++;
                }
            }
        }
        public void Dispose(){Words?.Dispose();Words=null;}
    }
}
