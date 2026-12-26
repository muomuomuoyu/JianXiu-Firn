using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace JianXiu.Snow
{
    // One work item owns one destination and a ring sized to its longest incoming fall.
    internal sealed class LipLanding : IDisposable
    {
        DriftingLanding drifting;
        ComputeShader shader;
        ComputeBuffer ranges, links, pending, audited;
        int kernel, count, slots;
        uint step;
        readonly float pitch;
        LipLanding(float pitch) { this.pitch = pitch; }

        internal static LipLanding TryLoad(string bedPath,int nodeCount,Lazy<byte[]> digest,float pitch)
        {
            try{return Load(bedPath,nodeCount,digest,pitch);}
            catch(Exception ex){
                Debug.LogWarning("Snow lip landing disabled: "+ex.Message);
                return null;
            }
        }

        static LipLanding Load(string bedPath,int nodeCount,Lazy<byte[]> digest,float pitch)
        {
            string path=bedPath+".landing";
            if(!File.Exists(path))return null;
            using var file=File.OpenRead(path);
            using var r=new BinaryReader(file);
            uint magic=r.ReadUInt32();int version=r.ReadInt32(),nodes=r.ReadInt32();
            if(magic==0x444c584a && version==3 && nodes==nodeCount)
                return new LipLanding(pitch){drifting=DriftingLanding.Read(r,nodeCount,digest,pitch)};
            if(magic!=0x444c584a || version!=1 || nodes!=nodeCount)
                throw new InvalidDataException("Invalid lip landing header");
            int count=r.ReadInt32(), n=r.ReadInt32();
            if(count<0 || count>nodeCount || n<count || n>4L*nodeCount ||
               file.Length!=52L+12L*count+8L*n || !r.ReadBytes(32).SequenceEqual(digest.Value))
                throw new InvalidDataException("Lip landing file does not match receiver bed");
            if(count==0)return null;
            var result=new LipLanding(pitch);
            try{
                var targets=new int[checked(count*5)];var routes=new uint[checked(3*n)];
                int next=0,previous=-1;
                for(int i=0;i<count;i++){
                    int target=r.ReadInt32(),first=r.ReadInt32(),length=r.ReadInt32();
                    if(target<=previous || target>=nodeCount || first!=next || length<=0 || length>n-next)
                        throw new InvalidDataException("Invalid landing range");
                    targets[5*i]=target;targets[5*i+1]=first;targets[5*i+2]=length;
                    previous=target;next+=length;
                }
                if(next!=n)throw new InvalidDataException("Incomplete landing ranges");
                int slots=0;
                for(int group=0;group<count;group++){
                    int start=targets[5*group+1],end=start+targets[5*group+2],longest=1;
                    for(int i=start;i<end;i++){
                        uint donor=r.ReadUInt32();float drop=r.ReadSingle();
                        if(donor>=nodeCount || !(drop>0) || float.IsInfinity(drop))
                            throw new InvalidDataException("Invalid landing route");
                        double t=Math.Sqrt(2.0*drop/9.81);
                        int delay=Math.Max(1,checked((int)Math.Ceiling(t/.1)));
                        float drag=(float)(t-2.5*(1-Math.Exp(-t/2.5)));
                        routes[3*i]=donor;routes[3*i+1]=(uint)delay;
                        routes[3*i+2]=unchecked((uint)BitConverter.SingleToInt32Bits(drag));
                        longest=Math.Max(longest,delay);
                    }
                    targets[5*group+3]=slots;targets[5*group+4]=checked(longest+1);
                    slots=checked(slots+longest+1);
                }
                result.slots=slots;
                result.count=count;
                result.shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/LipLanding"));
                result.kernel=result.shader.FindKernel("Land");
                result.ranges=new ComputeBuffer(targets.Length,4);result.ranges.SetData(targets);
                result.links=new ComputeBuffer(routes.Length,4);result.links.SetData(routes);
                result.pending=new ComputeBuffer(slots,4);result.audited=new ComputeBuffer(count,4);
                result.Reset();return result;
            }catch {result.Dispose();throw;}
        }
        internal void Reset(){
            if(drifting!=null){drifting.Reset();return;}
            step=0;pending.SetData(new float[slots]);audited.SetData(new float[count]);
        }
        internal void Advance(ComputeBuffer bed,ComputeBuffer prev,
                              ComputeBuffer output,float accumulated,Vector2 wind,bool auditing){
            if(drifting!=null){drifting.Advance(bed,prev,output,accumulated,wind,auditing);return;}
            shader.SetBuffer(kernel,"Ranges",ranges);shader.SetBuffer(kernel,"Links",links);
            shader.SetBuffer(kernel,"Pending",pending);shader.SetBuffer(kernel,"AcceptedAudit",audited);
            shader.SetInt("ShortBed14",MeshCatchment.SurveyLayout14(bed,prev.count));
            shader.SetBuffer(kernel,"Bed",bed);
            shader.SetBuffer(kernel,"Prev",prev);shader.SetBuffer(kernel,"Out",output);
            shader.SetInt("Count",count);shader.SetInt("LandingTick",unchecked((int)step));
            shader.SetFloat("Auditing",auditing?1:0);shader.SetFloat("Step",pitch);
            shader.SetFloat("Accumulated",accumulated);shader.SetVector("WindMetres",new Vector4(wind.x,wind.y,0,0));
            // A dispatch never exceeds the group limit even on very large selections.
            for(int start=0; start<count; start+=128*65535){
                shader.SetInt("StartNode",start);
                shader.Dispatch(kernel,(Math.Min(count-start,128*65535)+127)/128,1,1);
            }
            step++;
        }
#if UNITY_EDITOR
        internal double LandedVolume()=>drifting?.LandedVolume()??Volume(audited);
        internal double InFlightVolume()=>drifting?.InFlightVolume()??Volume(pending);
        double Volume(ComputeBuffer buffer){
            var depths=new float[Math.Min(65536,buffer.count)];
            double total=0;
            for(int start=0;start<buffer.count;start+=depths.Length){
                int used=Math.Min(depths.Length,buffer.count-start);buffer.GetData(depths,0,start,used);
                for(int i=0;i<used;i++)total+=depths[i];
            }
            return total*pitch*pitch;
        }
#endif
        public void Dispose(){
            drifting?.Dispose();ranges?.Dispose();links?.Dispose();pending?.Dispose();audited?.Dispose();
            if(shader!=null)UnityEngine.Object.Destroy(shader);
        }
    }
}
