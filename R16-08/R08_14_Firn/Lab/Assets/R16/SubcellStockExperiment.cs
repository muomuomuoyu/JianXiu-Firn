using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;

namespace JianXiu.Snow.Experimental
{
    // Opt-in standalone GPU replay only. Never instantiated by MeshCatchment.
    // Caller must dispose. All lengths are mm, all stock values are mm^3.
    public sealed class SubcellStockExperiment : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Support { public float area,bed,cap,bond; }
        [StructLayout(LayoutKind.Sequential)] struct Edge { public uint a,b; public float distance,exchange,x,z; }
        readonly ComputeShader shader;
        readonly int n,e,proposal,budget,commit,deposit;
        readonly Support[] supportRows;
        readonly float[][] catchAreas;
        readonly Vector2[] slopes;
        readonly float[] pendingArea;
        readonly Vector3[] boundaries;
        int lastProfile=-1;
        public Vector3 BoundaryAreas(int profile)=>boundaries[profile];
        readonly List<ComputeBuffer> owned=new List<ComputeBuffer>();
        readonly ComputeBuffer supports,edges,offsets,incidences,catchArea,requested,scales,transferred,ledger;
        ComputeBuffer current,next;
        bool disposed;
        public int Rows=>n;
        public int Profiles=>catchAreas.Length;
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        static string Hex(byte[] b)=>BitConverter.ToString(b).Replace("-","").ToLowerInvariant();
        ComputeBuffer Make(int count,int stride){var b=new ComputeBuffer(Math.Max(1,count),stride,ComputeBufferType.Structured);owned.Add(b);return b;}
        public SubcellStockExperiment(ComputeShader source, byte[] graph, string expectedGraphSha256, string expectedGeometrySha256, float capMm, float bondMm)
        {
            if(!SystemInfo.supportsComputeShaders||source==null)throw new NotSupportedException("Compute shaders required");
            if(graph==null||!Finite(capMm)||capMm<=0||!Finite(bondMm)||bondMm<0||bondMm>capMm)throw new ArgumentException("Invalid experiment parameters");
            using(var h=SHA256.Create())if(!string.Equals(Hex(h.ComputeHash(graph)),expectedGraphSha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Graph hash mismatch");
            using var r=new BinaryReader(new MemoryStream(graph,false));
            if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="JXSCSTK1"||r.ReadInt32()!=1)throw new InvalidDataException("Wrong graph schema");
            n=r.ReadInt32();e=r.ReadInt32();int p=r.ReadInt32();
            if(n<1||n>1000000||e<1||e>1000000||p<1||p>64||graph.LongLength!=56L+8L*n+24L*e+4L*p*(n+6))throw new InvalidDataException("Wrong graph lengths");
            if(!string.Equals(Hex(r.ReadBytes(32)),expectedGeometrySha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Geometry digest mismatch");
            supportRows=new Support[n];
            for(int i=0;i<n;i++){
                float a=r.ReadSingle(),bed=r.ReadSingle();if(!(a>0)||!Finite(a)||!Finite(bed)||!Finite(a*capMm))throw new InvalidDataException("Invalid support");
                supportRows[i]=new Support{area=a,bed=bed,cap=capMm,bond=bondMm};
            }
            var es=new Edge[e];var incidence=new List<uint>[n];for(int i=0;i<n;i++)incidence[i]=new List<uint>();
            var pairs=new HashSet<ulong>();
            for(int j=0;j<e;j++){
                uint a=r.ReadUInt32(),b=r.ReadUInt32();float d=r.ReadSingle(),c=r.ReadSingle(),x=r.ReadSingle(),z=r.ReadSingle();
                if(a>=(uint)n||b>=(uint)n||a==b||!(d>0)||!(c>0)||!Finite(d)||!Finite(c)||!Finite(x)||!Finite(z)||Math.Abs(x*x+z*z-1)>1e-4||!pairs.Add(((ulong)Math.Min(a,b)<<32)|Math.Max(a,b)))throw new InvalidDataException("Invalid edge");
                es[j]=new Edge{a=a,b=b,distance=d,exchange=c,x=x,z=z};incidence[(int)a].Add((uint)j);incidence[(int)b].Add((uint)j);
            }
            var off=new uint[n+1];var ids=new uint[2*e];int at=0;
            for(int i=0;i<n;i++){off[i]=(uint)at;foreach(uint j in incidence[i])ids[at++]=j;}off[n]=(uint)at;if(at!=ids.Length)throw new InvalidDataException("CSR count mismatch");
            catchAreas=new float[p][];slopes=new Vector2[p];pendingArea=new float[p];boundaries=new Vector3[p];
            for(int k=0;k<p;k++){
                float x=r.ReadSingle(),z=r.ReadSingle(),total=r.ReadSingle(),facade=r.ReadSingle(),back=r.ReadSingle(),open=r.ReadSingle();
                if(!Finite(x)||!Finite(z)||!Finite(total)||!(total>0)||!Finite(facade)||facade<0||!Finite(back)||back<0||!Finite(open)||open<0)throw new InvalidDataException("Invalid profile");
                boundaries[k]=new Vector3(facade,back,open);
                slopes[k]=new Vector2(x,z);pendingArea[k]=facade+back+open;double sum=pendingArea[k];catchAreas[k]=new float[n];
                for(int i=0;i<n;i++){float a=r.ReadSingle();if(!Finite(a)||a<0)throw new InvalidDataException("Invalid catchment");catchAreas[k][i]=a;sum+=a;}
                if(Math.Abs(sum-total)>Math.Max(.001,total*1e-6))throw new InvalidDataException("Profile ledger does not close");
            }
            if(r.BaseStream.Position!=r.BaseStream.Length||Marshal.SizeOf<Support>()!=16||Marshal.SizeOf<Edge>()!=24)throw new InvalidDataException("Buffer layout mismatch");
            shader=UnityEngine.Object.Instantiate(source);
            try{
                proposal=shader.FindKernel("Proposal");budget=shader.FindKernel("Budget");commit=shader.FindKernel("Commit");deposit=shader.FindKernel("Deposit");
                supports=Make(n,16);edges=Make(e,24);offsets=Make(n+1,4);incidences=Make(2*e,4);catchArea=Make(n,4);requested=Make(e,4);scales=Make(n,8);transferred=Make(n,4);ledger=Make(n,16);current=Make(n,4);next=Make(n,4);
                supports.SetData(supportRows);edges.SetData(es);offsets.SetData(off);incidences.SetData(ids);current.SetData(new float[n]);next.SetData(new float[n]);
                shader.SetInt("N",n);shader.SetInt("E",e);
                foreach(int k in new[]{proposal,budget,deposit})shader.SetBuffer(k,"Supports",supports);
                foreach(int k in new[]{proposal,budget,commit}){shader.SetBuffer(k,"Edges",edges);shader.SetBuffer(k,"Requested",requested);}
                foreach(int k in new[]{budget,commit}){shader.SetBuffer(k,"RowOffsets",offsets);shader.SetBuffer(k,"RowEdges",incidences);shader.SetBuffer(k,"Scales",scales);}
                shader.SetBuffer(commit,"Transferred",transferred);shader.SetBuffer(deposit,"Transferred",transferred);shader.SetBuffer(deposit,"CatchArea",catchArea);shader.SetBuffer(deposit,"Ledger",ledger);
            }catch{Dispose();throw;}
        }
        void Live(){if(disposed)throw new ObjectDisposedException(nameof(SubcellStockExperiment));}
        // Integrated vertical clearance from the exact per-row partition, in cubic mm.
        // This is a volume bound. It is not a pointwise free-surface reconstruction.
        public void LoadVolumes(float[] seed,float[] capacity,float bondMm){
            Live();
            if(seed==null||capacity==null||seed.Length!=n||capacity.Length!=n||!Finite(bondMm)||bondMm<0)
                throw new ArgumentException("Expected one finite volume and capacity per support");
            var data=(Support[])supportRows.Clone();
            for(int i=0;i<n;i++){
                float cap=capacity[i]/data[i].area;
                if(!Finite(cap)||cap<0||!Finite(seed[i])||seed[i]<0||seed[i]>capacity[i])
                    throw new ArgumentException("Invalid volume at row "+i);
                data[i].cap=cap;
                data[i].bond=Math.Min(cap,bondMm);
            }
            Array.Copy(data,supportRows,n);
            supports.SetData(data);
            current.SetData(seed);
        }
        public void SeedDepth(float[] depthMm){Live();if(depthMm==null||depthMm.Length!=n)throw new ArgumentException("Wrong seed count");var v=new float[n];for(int i=0;i<n;i++){if(!Finite(depthMm[i])||depthMm[i]<0||depthMm[i]>supportRows[i].cap)throw new ArgumentException("Invalid seed depth");v[i]=depthMm[i]*supportRows[i].area;}current.SetData(v);}
        // Profile selection affects new flux, not stored volume or row identity.
        public float Tick(int profile,float fluxMm){
            Live();if(profile<0||profile>=Profiles||!Finite(fluxMm)||fluxMm<0)throw new ArgumentException("Invalid step");
            Vector2 w=slopes[profile];shader.SetVector("Wind",new Vector4(w.x,w.y,0,0));shader.SetFloat("Flux",fluxMm);
            if(lastProfile!=profile){catchArea.SetData(catchAreas[profile]);lastProfile=profile;}
            shader.SetBuffer(proposal,"Current",current);shader.SetBuffer(budget,"Current",current);
            shader.SetBuffer(commit,"Current",current);shader.SetBuffer(deposit,"Current",current);
            shader.SetBuffer(deposit,"Next",next);
            shader.Dispatch(proposal,(e+127)/128,1,1);shader.Dispatch(budget,(n+127)/128,1,1);shader.Dispatch(commit,(n+127)/128,1,1);shader.Dispatch(deposit,(n+127)/128,1,1);
            var old=current;current=next;next=old;
            // Caller must book this quantity separately; not delivered to legacy facade.
            return pendingArea[profile]*fluxMm;
        }
        public float[] ReadVolumes(){Live();var v=new float[n];current.GetData(v);return v;}
        public Vector4[] ReadLastLedger(){Live();var v=new Vector4[n];ledger.GetData(v);return v;}
        public void Dispose(){
            if(disposed)return;
            disposed=true;
            foreach(var b in owned)b.Dispose();
            owned.Clear();
            if(shader==null)return;
            if(Application.isPlaying)UnityEngine.Object.Destroy(shader);
            else UnityEngine.Object.DestroyImmediate(shader);
        }
    }
}
