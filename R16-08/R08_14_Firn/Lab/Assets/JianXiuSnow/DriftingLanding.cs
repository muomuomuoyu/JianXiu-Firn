using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace JianXiu.Snow
{
    // Version 3 retains detached snow by launch side until its flight completes.
    // A receiving thread gathers disjoint footprint fractions without atomics.
    internal sealed class DriftingLanding : IDisposable
    {
        ComputeShader shader;
        ComputeBuffer packets,ranges,links,airborne,audited,windHistory,tracks;
        int publish;
        readonly float pitch;
        int packetCount,targetCount,maxDelay,windHead,trace,deliver,capture;

        DriftingLanding(float pitch){this.pitch=pitch;}

        internal static DriftingLanding Read(BinaryReader reader,int nodes,Lazy<byte[]> digest,float pitch)
        {
            var self=new DriftingLanding(pitch);
            try{self.Load(reader,nodes,digest);return self;}
            catch{self.Dispose();throw;}
        }

        void Load(BinaryReader r,int nodes,Lazy<byte[]> digest)
        {
            targetCount=r.ReadInt32();packetCount=r.ReadInt32();int n=r.ReadInt32();
            if(targetCount<0 || targetCount>nodes || packetCount<0 || packetCount>4L*nodes ||
               n<packetCount || n>9L*packetCount || (n==0)!=(targetCount==0) ||
               r.BaseStream.Length!=56L+12L*targetCount+12L*packetCount+4L*n ||
               !r.ReadBytes(32).SequenceEqual(digest.Value))
                throw new InvalidDataException("Invalid drifting landing ranges or bed hash");
            if(packetCount==0)return;
            var groups=new int[checked(3*targetCount)];
            int next=0,previous=-1;
            for(int i=0;i<targetCount;i++){
                int dst=r.ReadInt32(),start=r.ReadInt32(),length=r.ReadInt32();
                if(dst<=previous || dst>=nodes || start!=next || length<=0 || length>n-next)
                    throw new InvalidDataException("Invalid landing destination");
                groups[3*i]=dst;groups[3*i+1]=start;groups[3*i+2]=length;
                next+=length;previous=dst;
            }
            if(next!=n)throw new InvalidDataException("Incomplete destination table");
            var launch=new uint[checked(6*packetCount)];int slots=0;
            for(int i=0;i<packetCount;i++){
                uint donor=r.ReadUInt32();float drop=r.ReadSingle();uint clear=r.ReadUInt32();
                if(clear==0 || clear>65535 || donor>=nodes || !(drop>0) || float.IsInfinity(drop))throw new InvalidDataException("Invalid flight");
                double t=Math.Sqrt(2.0*drop/9.81);
                int d=Math.Max(1,checked((int)Math.Ceiling(t/.1)));
                double partial=Math.Max(0,Math.Min(.1,t-(d-1)*.1));
                double a=2.5*(1-Math.Exp(-partial/2.5));
                launch[6*i]=donor;launch[6*i+1]=(uint)slots;launch[6*i+2]=(uint)d;
                launch[6*i+3]=unchecked((uint)BitConverter.SingleToInt32Bits((float)a));
                launch[6*i+4]=unchecked((uint)BitConverter.SingleToInt32Bits((float)(partial-a)));
                launch[6*i+5]=clear;
                slots=checked(slots+d);maxDelay=Math.Max(maxDelay,d);
            }
            var refs=new uint[n];var masks=new ushort[packetCount];
            for(int i=0;i<n;i++){
                uint v=r.ReadUInt32(),src=v>>4,dir=v&15;
                if(src>=packetCount || dir>=9 || (masks[src]&(1<<((int)dir)))!=0)
                    throw new InvalidDataException("Invalid or repeated flight share");
                masks[src]|=(ushort)(1<<(int)dir);refs[i]=v;
            }
            for(int i=0;i<packetCount;i++){
                if((masks[i]&16)==0 || (masks[i]!=16 && launch[6*i+5]!=65535) || launch[6*i+2]>0x7fffffu)throw new InvalidDataException("Invalid flight mask or duration");
                launch[6*i+2]=(launch[6*i+2]<<9)|masks[i];
            }
            shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/DriftingLanding"));
            trace=shader.FindKernel("TraceWind");deliver=shader.FindKernel("Deliver");capture=shader.FindKernel("Capture");
            ranges=new ComputeBuffer(groups.Length,4);ranges.SetData(groups);
            packets=new ComputeBuffer(launch.Length,4);packets.SetData(launch);
            links=new ComputeBuffer(refs.Length,4);links.SetData(refs);
            airborne=new ComputeBuffer(slots,4);audited=new ComputeBuffer(targetCount,4);
            windHistory=new ComputeBuffer(maxDelay,8);tracks=new ComputeBuffer(checked(3*maxDelay),16);
            publish=shader.FindKernel("PublishWind");
            shader.SetBuffer(publish,"NewWind",windHistory);
            shader.SetBuffer(trace,"WindHistory",windHistory);shader.SetBuffer(trace,"Tracks",tracks);
            shader.SetBuffer(deliver,"Ranges",ranges);shader.SetBuffer(deliver,"DestLinks",links);
            shader.SetBuffer(deliver,"AcceptedAudit",audited);
            foreach(int kernel in new[]{deliver,capture}){
                shader.SetBuffer(kernel,"Airborne",airborne);shader.SetBuffer(kernel,"Tracks",tracks);
                shader.SetBuffer(kernel,"Packets",packets);
            }
            shader.SetInt("HistoryCount",maxDelay);shader.SetFloat("Step",pitch);
            Reset();
        }

        internal void Reset(){
            if(packetCount==0)return;
            var zero=new float[Math.Min(65536,Math.Max(airborne.count,audited.count))];
            foreach(var buffer in new[]{airborne,audited})
                for(int i=0;i<buffer.count;i+=zero.Length)
                    buffer.SetData(zero,0,i,Math.Min(zero.Length,buffer.count-i));
            windHead=0;windHistory.SetData(new Vector2[maxDelay]);tracks.SetData(new Vector4[tracks.count]);
        }

        internal void Advance(ComputeBuffer bed,ComputeBuffer prev,ComputeBuffer output,
                              float accumulated,Vector2 wind,bool auditing){
            if(packetCount==0)return;
            shader.SetInt("WindHead",windHead);
            Dispatch(trace,maxDelay,64);
            shader.SetFloat("Auditing",auditing?1:0);shader.SetBuffer(deliver,"Out",output);
            shader.SetInt("ShortBed14",MeshCatchment.SurveyLayout14(bed,prev.count));
            shader.SetBuffer(deliver,"Bed",bed);
            Dispatch(deliver,targetCount,128);
            shader.SetFloat("Accumulated",accumulated);shader.SetBuffer(capture,"Bed",bed);
            shader.SetBuffer(capture,"Prev",prev);
            Dispatch(capture,packetCount,128);
            // This wind acts over the interval just starting. The oldest pending
            // flight consumed its previous sample in TraceWind above.
            // No partial SetData on the SRV still in flight on DX11.
            shader.SetVector("PendingWind",new Vector4(wind.x,wind.y,0,0));
            shader.Dispatch(publish,1,1,1);
            windHead=(windHead+1)%maxDelay;
        }

        void Dispatch(int kernel,int count,int width){
            shader.SetInt("Count",count);
            for(int start=0;start<count;start+=width*65535){
                shader.SetInt("StartNode",start);
                shader.Dispatch(kernel,(Math.Min(count-start,width*65535)+width-1)/width,1,1);
            }
        }
#if UNITY_EDITOR
        internal double InFlightVolume()=>Volume(airborne);
        internal double LandedVolume()=>Volume(audited);
        double Volume(ComputeBuffer buffer){
            if(buffer==null)return 0;
            var data=new float[Math.Min(65536,buffer.count)];double sum=0;
            for(int at=0;at<buffer.count;at+=data.Length){
                int n=Math.Min(data.Length,buffer.count-at);buffer.GetData(data,0,at,n);
                for(int j=0;j<n;j++)sum+=data[j];
            }
            return sum*pitch*pitch;
        }
#endif
        public void Dispose(){
            packets?.Dispose();ranges?.Dispose();links?.Dispose();airborne?.Dispose();audited?.Dispose();
            windHistory?.Dispose();tracks?.Dispose();if(shader!=null)UnityEngine.Object.Destroy(shader);
        }
    }
}
