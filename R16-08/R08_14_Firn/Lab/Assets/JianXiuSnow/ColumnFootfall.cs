using System;
using System.Collections.Generic;
using UnityEngine;

namespace JianXiu.Snow
{
    // Start each release at the first receiving shelf outside the shaft.
    // Freeze the supported run once and keep the ordinary bed solver authoritative.
    internal sealed class ColumnFootfall : IDisposable
    {
        const int Samples=SnowSheet.SlideSamples;
        struct Packet { public uint row; public float depth; public uint slot,pad; }
#if UNITY_EDITOR
        double[] expected;
#endif
        readonly int[][] routes;
        readonly int[] widths;
        readonly Dictionary<int,int> slots=new Dictionary<int,int>();
        readonly List<int> rows=new List<int>();
        readonly float pitch;
        double[] volumes;
        int[] touched;
        Packet[] packets;
        ComputeBuffer deposits,ledger;
        int used,staged;
        double pendingVolume,pendingMiss,stagedVolume,stagedMiss,auditedVolume,auditedMiss;

        internal ColumnFootfall(int columns,float spacing){
            arcs=new Arc[columns][];routes=new int[columns][];widths=new int[columns];pitch=spacing;
        }
        internal bool Ready=>volumes!=null;
        // Survey a contiguous downhill run once, at the same spacing as
        // the ground solver. Do not scatter through a wall or an opening.
        int[] TraceRun(int origin,double x,double z,double cx,double cz,FlightSupports supports,Func<int,float> exactHeight){
            const double range=.58;
            int n=1+(int)Math.Ceiling(range/pitch);
            var path=new int[n];path[0]=origin;
            double vx=x-cx,vz=z-cz,inv=pitch/Math.Max(1e-8,Math.Sqrt(vx*vx+vz*vz));
            float first=exactHeight(origin),previous=first;
            int used=1;
            for(int j=1;j<n;j++){
                double wx=x+vx*inv*j,wz=z+vz*inv*j;
                int next=supports.ReceiverBelow((float)wx,(float)wz,first+.34,exactHeight);
                if(next<0)break;
                float y=exactHeight(next);
                if(y>first+.009f||y>previous+.014f||previous-y>.185f||first-y>.36f)break;
                path[used++]=next;previous=y;
            }
            if(used<n)Array.Resize(ref path,used);
            return path;
        }

        // A fraction adheres to the wet shaft. The remainder rebounds
        // and spreads with time of fall. Stratify by vertical source cell
        // as well as azimuth so a whole shaft never feeds a one-cell ring.
        static int Landing(float pitch,int[] run,int v,int u,int lane,double drop,double shaftRadius){
            if(drop<=0||run.Length==1)return run[0];
            double t=Math.Sqrt(2.0*Math.Min(drop,8.0)/9.81);
            double distance=.67*(1.0-Math.Exp(-1.75*t));
            double phase=(v+.5)*.61803398875+(u+.5)*.41421356237;
            double quantile=(lane+(phase-Math.Floor(phase)))/Samples;
            // Integrate over the supported annular sector, not equal bins
            // along a radius. A given angular packet covers a larger area
            // farther from the post. Density tapers to zero at the end of
            // the measured run; short falls retain more contact adhesion.
            double spread=Math.Min((run.Length-1)*pitch,distance);
            double retained=.015+.050*Math.Exp(-drop/.21);
            if(quantile<=retained||spread<.5*pitch)return run[0];
            double q=(quantile-retained)/(1.0-retained);
            // Integral of (R + spread*t)*(1-t^2) at the outer boundary
            // of each control cell. Search cell indices, once at loading.
            double target=q*(shaftRadius*(2.0/3.0)+spread*.25);
            int lo=0,hi=Math.Min(run.Length-1,(int)Math.Ceiling(spread/pitch));
            while(lo<hi){
                int mid=(lo+hi)>>1;
                double x=Math.Min(1.0,(mid+.5)*pitch/spread);
                double x2=x*x;
                double area=shaftRadius*x*(1.0-x2/3.0)+spread*x2*(.5-.25*x2);
                if(area<target)lo=mid+1;else hi=mid;
            }
            return run[lo];
        }
        internal void Register(int column,SnowSheet sheet,FlightSupports supports,Func<int,float> exactHeight){
            if(routes[column]!=null)return; // The staging domain uses the same geometry.
            var map=new int[checked(sheet.Nx*sheet.Nz*Samples)];
            var floorBand=new float[map.Length/Samples];
            widths[column]=sheet.Nx;
            bool vertical=Array.IndexOf(Environment.GetCommandLineArgs(),"-straightFall14")>=0;
            double cx=sheet.Bed.Px(.5*sheet.Bed.W,.5*sheet.Bed.D);
            double cz=sheet.Bed.Pz(.5*sheet.Bed.W,.5*sheet.Bed.D);
            for(int u=0;u<sheet.Nx;u++)for(int k=0;k<Samples;k++){
                sheet.SlidePoint(u,k,pitch,out double x,out double z);
                double shaftRadius=Math.Sqrt((x-cx)*(x-cx)+(z-cz)*(z-cz));
                int start=-1;
                float floor=0;
                int[] run=null;
                for(int v=0;v<sheet.Nz;v++){
                    int cell=v*sheet.Nx+u;
                    int row=supports.ReceiverBelow((float)x,(float)z,sheet.Floor[cell],exactHeight);
                    if(!vertical&&row>=0){
                        if(row!=start){
                            start=row;floor=exactHeight(row);
                            run=TraceRun(row,x,z,cx,cz,supports,exactHeight);
                        }
                        row=Landing(pitch,run,v,u,k,sheet.Floor[cell]-floor,shaftRadius);
                    }
                    if(row<0||vertical)floorBand[cell]=float.NaN;
                    else if(k==0)floorBand[cell]=floor;
                    else if(Math.Abs(floorBand[cell]-floor)>.034)floorBand[cell]=float.NaN;
                    int slot=-1;
                    if(row>=0&&!slots.TryGetValue(row,out slot)){
                        slot=rows.Count;slots.Add(row,slot);rows.Add(row);
                    }
                    map[cell*Samples+k]=slot;
                }
            }
            routes[column]=map;
            arcs[column]=SurveyArcs(sheet,floorBand);
        }
        internal void Seal(){
            if(volumes!=null)return;
            volumes=new double[rows.Count];touched=new int[rows.Count];packets=new Packet[rows.Count];
            slots.Clear();
            if(rows.Count==0)return;
            deposits=new ComputeBuffer(rows.Count,16,ComputeBufferType.Default,ComputeBufferMode.Dynamic);
            ledger=new ComputeBuffer(rows.Count,8);ledger.SetData(new Vector2[rows.Count]);
        }
        // The slip follows a supported arc while the snow is still aloft.
        // Store the two signed horizons once, cutting the arc at walls, open
        // slots or a change of receiving shelf. No per-tick geometry queries.
        struct Arc { public float response; public ushort left,right; }
        readonly Arc[][] arcs;
        static Arc[] SurveyArcs(SnowSheet sheet,float[] floor){
            int n=sheet.Nx,limit=Math.Min(65535,(int)Math.Floor(n*.18));
            var a=new Arc[floor.Length];
            double step=Math.PI*sheet.Bed.W/n;
            for(int i=0;i<a.Length;i++){
                double height=sheet.Floor[i]-floor[i];
                if(!(height>.001)||!sheet.Active(i))continue;
                double t=Math.Sqrt(2*Math.Min(8.0,height)/9.81);
                // Horizontal drag integral for a falling aggregate, bounded
                // by the measured angular aperture below. Units: cells/(m/s).
                const double relaxation=2.15;
                a[i].response=(float)((t-relaxation*(1-Math.Exp(-t/relaxation)))/step);
                int start=i-i%n;
                for(int sign=-1;sign<=1;sign+=2){
                    int j=i;
                    ushort count=0;
                    while(count<limit){
                        int q=j+sign;
                        if(q<start)q+=n;
                        if(q>=start+n)q-=n;
                        if(!sheet.Active(q)||!(Math.Abs(floor[q]-floor[j])<.034))break;
                        count++;j=q;
                    }
                    if(sign<0)a[i].left=count;else a[i].right=count;
                }
            }
            return a;
        }
        void Deposit(int[] map,int cell,double volume){
            if(volume<=0)return;
            double share=volume/Samples;
            for(int k=0;k<Samples;k++){
                int slot=map[cell*Samples+k];
                if(slot<0){pendingMiss+=share;continue;}
                if(volumes[slot]==0)touched[used++]=slot;
                volumes[slot]+=share;
            }
        }
        internal void Shed(int column,int cell,double volume,double crossSpeed=0){
            pendingVolume+=volume;
            var map=routes[column];
            var arc=arcs[column][cell];
            double free=Math.Abs(crossSpeed)*arc.response;
            int sign=crossSpeed<0?-1:1,span=sign<0?arc.left:arc.right;
            if(span==0||free<=.00001){Deposit(map,cell,volume);return;}
            // Heavy fragments keep their direct fall, mobile grains split
            // linearly over adjacent azimuths. Avoid focusing at a hard clamp.
            double shift=span*free/Math.Sqrt(span*span+free*free);
            int whole=(int)shift;
            int n=widths[column],u=cell%n,start=cell-u;
            int near=start+(u+n+sign*whole)%n;
            int far=start+(u+n+sign*Math.Min(span,whole+1))%n;
            double advected=.78*volume,fine=advected*(shift-whole);
            Deposit(map,cell,volume-advected);
            Deposit(map,near,advected-fine);
            Deposit(map,far,fine);
        }
        internal void ShedAtBase(int column,int u,int width,double volume){
            int nx=widths[column];
            int cell=Math.Min(nx-1,(int)((u+.5)*nx/width));
            Shed(column,cell,volume);
        }
        internal void Stage(){
            staged=used;stagedVolume=pendingVolume;stagedMiss=pendingMiss;
            for(int j=0;j<used;j++){
                int slot=touched[j];
                packets[j]=new Packet{slot=(uint)slot,row=(uint)rows[slot],depth=(float)(volumes[slot]/(pitch*pitch))};
                volumes[slot]=0;
            }
            if(staged>0)deposits.SetData(packets,0,0,staged);
            used=0;pendingVolume=pendingMiss=0;
        }
        internal void Land(ComputeShader shader,int kernel,ComputeBuffer bed,ComputeBuffer stock,bool audit){
            if(audit){auditedVolume+=stagedVolume;auditedMiss+=stagedMiss;}
            if(staged==0)return;
#if UNITY_EDITOR
            if(audit){
                expected??=new double[rows.Count];
                for(int j=0;j<staged;j++){
                    var packet=packets[j];
                    expected[packet.slot]+=(double)packet.depth*pitch*pitch;
                }
            }
#endif
            shader.SetInt("ColumnPackets",staged);shader.SetFloat("ColumnAuditEnabled",audit?1:0);
            shader.SetBuffer(kernel,"ColumnDeposits",deposits);shader.SetBuffer(kernel,"ColumnLedger",ledger);
            shader.SetBuffer(kernel,"Bed",bed);shader.SetBuffer(kernel,"Out",stock);
            shader.Dispatch(kernel,(staged+255)/256,1,1);
        }
        internal void Audit(out double supplied,out double accepted,out double missing,out double overflow){
            supplied=auditedVolume;missing=auditedMiss;accepted=overflow=0;
            if(ledger==null)return;
            var data=new Vector2[rows.Count];ledger.GetData(data);
            foreach(var entry in data){accepted+=entry.x;overflow+=entry.y;}
        }
        internal void Reset(){
            used=staged=0;pendingVolume=pendingMiss=stagedVolume=stagedMiss=auditedVolume=auditedMiss=0;
            if(volumes!=null)Array.Clear(volumes,0,volumes.Length);
#if UNITY_EDITOR
            if(expected!=null)Array.Clear(expected,0,expected.Length);
#endif
            if(ledger!=null)ledger.SetData(new Vector2[rows.Count]);
        }
#if UNITY_EDITOR
        internal void Trace(string path){
            if(ledger==null)return;
            var data=new Vector2[rows.Count];ledger.GetData(data);
            using var f=new System.IO.BinaryWriter(System.IO.File.Create(path+".foot"));
            double peak=0;
            for(int j=0;j<data.Length;j++){
                double input=expected?[j]??0;
                double err=Math.Abs(input-data[j].x-data[j].y);
                peak=Math.Max(peak,err);
                if(err>2e-10+1e-4*input)throw new System.IO.InvalidDataException($"Column receiver {rows[j]} was assigned the wrong ledger entry");
                f.Write(rows[j]);f.Write(data[j].x);f.Write(data[j].y);
            }
            Debug.Log($"SNOW_FOOT_AUDIT {data.Length} receivers peak absolute error {peak:R} m3");
        }
#endif
        public void Dispose(){deposits?.Dispose();ledger?.Dispose();}
    }
}