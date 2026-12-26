using System;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Globalization;

namespace JianXiu.Snow104
{
    // One outstanding request. Only the reader touches a packet until Ready is published.
    internal sealed class V4Bridge104 : IDisposable
    {
        readonly Process process;
        readonly Thread thread;
        readonly int layers;
        internal const int Extra=4*101*91+8;
        const int MaxAir=16000;
        readonly byte[] bytes;
        internal readonly float[] values;
        internal readonly double[] stats=new double[21];
        internal int generation,count;
        internal volatile bool ready;
        internal volatile string error;
        volatile bool quitting;
        internal bool pending;
        public V4Bridge104(string dir,int n){
            layers=n;
            values=new float[n*24+Extra+MaxAir*7];bytes=new byte[values.Length*4];
            string node=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs","node.exe");
            var start=new ProcessStartInfo(File.Exists(node)?node:"node.exe","dynamic104.cjs"){
                WorkingDirectory=dir,CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            process=new Process{StartInfo=start};
            process.ErrorDataReceived+=(_,line)=>{if(!quitting&&line.Data!=null)error=line.Data;};
            process.Start();process.BeginErrorReadLine();
            thread=new Thread(Read){IsBackground=true,Name="104 v4 transport"};thread.Start();
        }
        void Read(){
            try{
                using(var r=new BinaryReader(process.StandardOutput.BaseStream)){
                    while(!quitting){
                        if(r.ReadInt32()!=0x41343130)throw new IOException("v4 protocol mismatch");
                        generation=r.ReadInt32();
                        if(r.ReadInt32()!=layers)throw new IOException("v4 donor mismatch");
                        count=r.ReadInt32();
                        if(count<0||count>MaxAir)throw new IOException("v4 parcel count");
                        for(int i=0;i<stats.Length;i++)stats[i]=r.ReadDouble();
                        int length=(layers*24+Extra+count*7)*4;
                        for(int read=0;read<length;){
                            int take=r.Read(bytes,read,length-read);
                            if(take==0)throw new EndOfStreamException();
                            read+=take;
                        }
                        Buffer.BlockCopy(bytes,0,values,0,length);ready=true;
                    }
                }
            }catch(Exception e){if(!quitting&&error==null)error=e.Message;}
        }
        public void Send(int epoch,int ticks,float x,float z,float rate,bool demo){
            if(pending)return;
            pending=true;
            string command=string.Format(CultureInfo.InvariantCulture,"{0} {1} {2:R} {3:R} {4:R} {5}\n",epoch,ticks,x,z,rate,demo?120:1);
            byte[] b=System.Text.Encoding.ASCII.GetBytes(command);
            try{
                var input=process.StandardInput.BaseStream;
                input.Write(b,0,b.Length);input.Flush();
            }catch(Exception e){error=e.Message;}
        }
        public void Dispose(){
            quitting=true;
            try{process.StandardInput.Close();if(!process.WaitForExit(350))process.Kill();}
            catch(InvalidOperationException){}
            thread.Join(500);process.Dispose();
        }
    }
}