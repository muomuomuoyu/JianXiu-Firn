#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace JianXiu.Snow {
    // Execute the fixed-step contact stage in isolation without importing
    // the whole valley. Compare GPU results to the independent WARP replay.
    public static class ContactTrial14 {
        // Replay the real contact graph on the device, with no imported
        // weather or off-graph flux. The comparison file is read AFTER
        // all eight GPU sweeps and cannot feed the preview.
        internal static void SolveHall(string basis,ComputeBuffer stock,Vector2[] initial,string comparison,string stage){
            using var f=new BinaryReader(File.OpenRead(basis));
            int version=f.ReadInt32();int n=f.ReadInt32();f.ReadInt32();int cols=f.ReadInt32();
            if(n!=stock.count||initial.Length!=n)throw new InvalidDataException("Stale contact inventory");
            f.BaseStream.Position=48L+cols*(20L+4L*(8192+32));
            using var charts=new BinaryReader(File.OpenRead(basis+".volume14"));
            charts.BaseStream.Position=24;
            var digest=new Lazy<byte[]>(()=>charts.ReadBytes(32));
            var risers=SupportedRisers.Open(digest,n)??throw new InvalidDataException("Missing surveyed chutes");
            using var bed=new ComputeBuffer(checked(n*11),4,ComputeBufferType.Raw);
            using var joints=new SheetBonds(basis+".joints09",digest.Value,n);
            var ints=new int[32768*11];var bytes=new byte[ints.Length*4];
            for(int i=0;i<n;i+=32768){
                int size=Math.Min(n-i,32768),at=0;
                while(at<size*44){
                    int len=f.Read(bytes,at,size*44-at);
                    if(len<=0)throw new EndOfStreamException();
                    at+=len;
                }
                Buffer.BlockCopy(bytes,0,ints,0,at);
                if(version==0x4a585303)for(int j=5;j<size*11;j+=11)ints[j]=126|(ints[j]!=0?1:0);
                joints.Patch(ints,i,size);
                risers.Close(ints,i,size);
                bed.SetData(ints,0,i*11,size*11);
            }
            var shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/MeshClimate"));
            try{
                shader.SetInt("Count",n);shader.SetFloat("Step",.02f);
                bool packed=Array.IndexOf(Environment.GetCommandLineArgs(),"-arcPacked14")>=0;
                using var trace=packed?new ComputeBuffer(1,16):null;
                if(packed){
                    var weather=JsonUtility.FromJson<InventoryWeather14>(File.ReadAllText(Path.Combine(Source(stage),"weather.json")));
                    if(!(weather.incident>0))throw new InvalidDataException(stage);
                    shader.SetFloat("Accumulated",weather.incident);
                    joints.Bind(shader,bed);
                }
                using var air=new ComputeBuffer(1,8);
                using var age=new ComputeBuffer(n,4);
                using var prev=new ComputeBuffer(n,8);
                using var engine=BuildingTransport.Open("",digest,n,.02f,shader,bed,air,
                    shader.FindKernel("Advance"),shader.FindKernel("AdvanceAudit"),risers);
                if(comparison==null){
                    byte[] ages=File.ReadAllBytes(Path.Combine(Source(stage),"ageClasses.bin"));
                    if(ages.Length!=4*n)throw new IOException(stage);
                    age.SetData(ages);
                }else age.SetData(new uint[n]);
                stock.SetData(initial);
                var actual=new Vector2[n];
                double total=0,worst=0;
                for(int i=0;i<n;i++)total+=initial[i].x;
                for(int step=0;step<8;step++){
                    prev.SetData(step==0?initial:actual);
                    engine.StepClosed(prev,stock,age);
                    if(packed){
                        if(step==0)stock.GetData(actual);
                        joints.Settle(stock,trace);
                        if(step==0){
                            double exchange=0,drift=0,sumBefore=0;
                            var page=new Vector2[32768];
                            for(int first=0;first<n;first+=page.Length){
                                int count=Math.Min(page.Length,n-first);
                                stock.GetData(page,0,first,count);
                                for(int j=0;j<count;j++){
                                    double before=actual[first+j].x;
                                    double change=page[j].x-before;
                                    exchange+=Math.Abs(change);drift+=change;sumBefore+=before;
                                }
                            }
                            double error=Math.Abs(drift)/Math.Max(1e-12,sumBefore);
                            Debug.Log(FormattableString.Invariant($"ARC_PACK {stage} movedNetM3={.0002*exchange:E7} relative={error:E7}"));
                            if(!(exchange>0 && error<=.001))throw new InvalidDataException("Packed pair exchange");
                        }
                    }
                    if(!packed && WetAudit && (step<2||step==7))engine.SaveWetAudit(Path.GetFullPath($"../bench/wet-{stage}-{step}.bin"));
                    stock.GetData(actual);
                    double sum=0;
                    for(int i=0;i<n;i++){
                        if(!(actual[i].x>=0f&&actual[i].x<10f)||actual[i].y!=initial[i].y)
                            throw new InvalidOperationException("Invalid published stock at "+i);
                        sum+=actual[i].x;
                    }
                    sum+=engine.Airborne();
                    worst=Math.Max(worst,Math.Abs(sum-total)/Math.Max(total,1e-12));
                    if(!packed && WetAudit && step==7){
                        string label=Array.IndexOf(Environment.GetCommandLineArgs(),"-wetControl14")>=0?"off":"on";
                        using var save=new BinaryWriter(File.Create(Path.GetFullPath($"../bench/wet-{label}-{stage}.delta")));
                        for(int i=0;i<n;i++)if(actual[i].x!=initial[i].x){save.Write(i);save.Write(actual[i].x);}
                    }
                }
                if(comparison==null){
                    int changed=0;double moved=0;float peakChange=0;
                    for(int i=0;i<n;i++){
                        float delta=Mathf.Abs(actual[i].x-initial[i].x);
                        if(delta>1e-7f)changed++;
                        moved+=delta;
                        peakChange=Mathf.Max(delta,peakChange);
                    }
                    Debug.Log(FormattableString.Invariant($"MPM_CLOSED {stage} sites={n} ticks=8 maxRelative={worst:E7} peakMetres={peakChange:E7} movedNetM3={.0002*moved:E7} changed={changed}"));
                    if(!(worst<=.001)||changed==0)throw new InvalidOperationException("MPM closed inventory");
                    if(Array.IndexOf(Environment.GetCommandLineArgs(),"-compareLayers14")>=0)
                        CompareLayers14(stage,actual);
                    return;
                }
                using(var r=new BinaryReader(File.OpenRead(comparison))){
                    if(r.ReadInt32()!=n||r.BaseStream.Length%8!=4)throw new InvalidDataException("Audit length");
                    int last=-1;
                    while(r.BaseStream.Position<r.BaseStream.Length){
                        int k=r.ReadInt32();float d=r.ReadSingle();
                        if(k<=last||k>=n||!(d>=0&&d<10))throw new InvalidDataException("Audit record");
                        initial[k].x=d;last=k;
                    }
                }
                float peak=0;int different=0;
                for(int k=0;k<n;k++){
                    float d=Mathf.Abs(actual[k].x-initial[k].x);
                    if(d!=0)different++;
                    peak=Mathf.Max(peak,d);
                }
                Debug.Log(FormattableString.Invariant($"HALL14 GPU {stage} sites={n} ticks=8 maxRelative={worst:E7} peakMetres={peak:E7} different={different}"));
                if(worst>.001||peak>.00002)throw new InvalidOperationException("Device transport diverged");
            }finally{UnityEngine.Object.Destroy(shader);}
        }
        [Serializable] sealed class InventoryWeather14 { public float incident=0; }
        static bool WetAudit=>Array.IndexOf(Environment.GetCommandLineArgs(),"-wetAudit14")>=0;
        static string Source(string stage){
            var argv=Environment.GetCommandLineArgs();
            if(Array.IndexOf(argv,"-mpmClosed")>=0 && Array.IndexOf(argv,"-firCrest14")>=0)
                return Path.GetFullPath("../firCrest/"+stage);
            return Path.GetFullPath("../"+(WetAudit?"jxLive":"mpmControl")+"/"+stage);
        }
        // Compare both layouts after eight contact sweeps, including wet
        // joints, flight and deposition. The file never enters the solver.
        static void CompareLayers14(string stage,Vector2[] stock){
            if(stage!="first" && stage!="deep" && stage!="settled")throw new InvalidDataException(stage);
            string file=Path.GetFullPath("../bench/temp/curve-compare-"+stage+".f32");
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-jxDenseMPM14")>=0){
                using var output=new BinaryWriter(new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.None,262144));
                foreach(var cell in stock)output.Write(cell.x);
                return;
            }
            using var input=new BinaryReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read,262144));
            if(input.BaseStream.Length!=stock.Length*4L)throw new InvalidDataException(stage);
            double diff=0,total=0;
            float peak=0;int over=0;
            foreach(var cell in stock){
                float old=input.ReadSingle(),d=Mathf.Abs(old-cell.x);
                diff+=d;total+=old;peak=Mathf.Max(d,peak);
                if(d>.0001f)over++;
            }
            double relative=diff/Math.Max(1e-12,total);
            Debug.Log(FormattableString.Invariant($"SNOW_LAYOUT_DIFF {stage} peakMetres={peak:E7} relativeL1={relative:E7} abovePointOneMm={over}"));
            if(!(relative<.001))throw new InvalidDataException("MPM spatial divergence");
        }
        public static void Pack(){
            if(!Application.isBatchMode||Array.IndexOf(Environment.GetCommandLineArgs(),"-mpmClosed")<0)
                throw new InvalidOperationException("MPM audit mode required");
            var basis=Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin");
            using var f=new BinaryReader(File.OpenRead(basis));
            f.ReadInt32();int n=f.ReadInt32();
            using var stock=new ComputeBuffer(n,8);
            var initial=new Vector2[n];
            foreach(string stage in new[]{"first","deep","settled"}){
                string dir=Source(stage);
                var input=File.ReadAllBytes(Path.Combine(dir,"current.bin"));
                if(input.Length!=8*n)throw new IOException(dir);
                input.AsSpan().CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(initial.AsSpan()));
                SolveHall(basis,stock,initial,null,stage);
                GC.Collect();GC.WaitForPendingFinalizers();
            }
            Debug.Log("MPM_CLOSED_OK "+SystemInfo.graphicsDeviceName);
        }
        public static void Start(){
            string basis=Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin");
            string captured=Path.GetFullPath("../../R08_14_SurfaceProbe/contactB/catchment14.stock2");
            string outDir=Path.GetFullPath("../bench/gpu");
            Directory.CreateDirectory(outDir);
            using var f=new BinaryReader(File.OpenRead(basis));
            f.ReadInt32();
            int count=f.ReadInt32();
            f.ReadInt32();int cols=f.ReadInt32();
            f.BaseStream.Position=48L+cols*(20L+4L*(8192+32));
            using var bed=SnowInput.Load(f,count*11);
            using var template=File.OpenRead(basis+".volume14");
            template.Position=24;byte[] digest=new byte[32];
            if(template.Read(digest,0,32)!=32)throw new IOException("Short digest");
            var shader=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/MeshClimate"));
            shader.SetInt("Count",count);shader.SetFloat("Step",.02f);
            using var air=new ComputeBuffer(1,8);
            using var age=new ComputeBuffer(count,4);
            using var a=new ComputeBuffer(count,8);
            using var trace=new ComputeBuffer(1,16);
            using var engine=BuildingTransport.Open("",new Lazy<byte[]>(()=>digest),count,.02f,shader,bed,air,
                shader.FindKernel("Advance"),shader.FindKernel("AdvanceAudit"));
            if(!engine.Connected)throw new InvalidOperationException("No contact graph");
            age.SetData(new uint[count]);
            a.SetData(File.ReadAllBytes(captured));
            using var frozen=new ComputeBuffer(count,8);
            var history=new Vector2[count];
            for(int i=0;i<18;i++){
                a.GetData(history);frozen.SetData(history);engine.StepClosed(frozen,a,age,trace);
            }
            engine.Audit(Path.Combine(outDir,"catchment14"));
            var data=AsyncGPUReadback.Request(a);data.WaitForCompletion();
            if(data.hasError)throw new IOException("Stock readback failed");
            File.WriteAllBytes(Path.Combine(outDir,"catchment14.stock2"),data.GetData<byte>().ToArray());
            Debug.Log($"SNOW_CONTACT_TEST_DONE {count} {SystemInfo.graphicsDeviceName}");
        }
    }
}

#endif
