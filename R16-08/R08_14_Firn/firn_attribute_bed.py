"""Lossless bed check. Exercise the C# page upload and the DX11 shader.
Rebuild the gallery's wind columns, seam masks and riser edits. Compare
all eleven 32-bit words per site against the patched, unpacked C# records.
Does not start Unity or involve weather time, mesh detail or camera cuts.
"""
from pathlib import Path
import tempfile, hashlib, subprocess, sys, json, os, time
here=Path(__file__).resolve().parent
root=here if (here/'Lab').is_dir() else here.parent/'R08_14_Firn'
source=root/'Lab/Assets/JianXiuSnow'
mesh=here/'MeshCatchment.cs' if (here/'MeshCatchment.cs').is_file() else source/'MeshCatchment.cs'
access=here/'BedAccess14.hlsl' if (here/'BedAccess14.hlsl').is_file() else source/'Resources/ContinuousSnow/BedAccess14.hlsl'
sys.path.insert(0,str(root))
from full14 import free_mb
from relay_gpu import run,np
asset=root.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin'
engine=Path('E:/Unity/Editors/6000.3.24f1/Editor/Data')
dotnet=engine/'NetCoreRuntime/dotnet.exe'
n=7746300
def section(s,a,b):
    start=s.index(a)
    return s[start:s.index(b,start)]
def space():
    for _ in range(25):
        if free_mb()>4500:return
        time.sleep(1)
    raise RuntimeError('No DX11 verification headroom')
def cpu(work,mode=5):
    assert mode in (4,5)
    s=mesh.read_text('utf-8-sig')
    t=(source/'SnowTransport.cs').read_text('utf-8-sig')
    b=(source/'BuildingTransport.cs').read_text('utf-8-sig')
    code="""using System;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using JianXiu.Snow;
""" + section(t,'namespace JianXiu.Snow','        internal int PostCount')+"""
    }
}
enum ComputeBufferType{Raw}
sealed class ComputeBuffer:IDisposable{
    readonly FileStream fs=File.Create("bed.raw");
    internal int count;
    public ComputeBuffer(int size,int stride,ComputeBufferType type){
        count=size;fs.SetLength((long)size*stride);
    }
    public void SetData(int[] a,int i,int p,int n){
        fs.Position=4L*p;
        fs.Write(MemoryMarshal.AsBytes(a.AsSpan(i,n)));
    }
    public void Dispose()=>fs.Dispose();
}
static class SnowInput{
""" + section(s,'        internal static void Fill(','        internal static ComputeBuffer Load(')+"""
}
class Bonds {
    int[] patch;
    int cursor;
    public Bonds(string file,byte[] digest,int nodes){
""" + section(b,'            using var r=new BinaryReader(File.OpenRead(file));\n            if(r.ReadUInt32()!=0x394a584a','            counts=new int[sets]')+"""
    }
""" + section(b,'        public void Patch(int[] words','        public void Bind(')+"""
}
""" + section(b,'    internal sealed class SupportedRisers','        internal static SupportedRisers Open(') + section(b,'        SupportedRisers(string file','        internal void Attach(').replace('        SupportedRisers(string file','        public SupportedRisers(string file') +"""
}
class Verify {
""" + section(s,'        static float[] Read(BinaryReader','        static BinaryReader OpenSupportCover') +section(s,'        const int AxisWords14=','        void Run(int kernel)') +"""
    static void Main(string[] args){
        var path=args[0];
        using var input=new BinaryReader(File.OpenRead(path));
        using var sha=SHA256.Create();
        var digest=sha.ComputeHash(input.BaseStream);input.BaseStream.Position=0;
        int version=input.ReadInt32(),count=input.ReadInt32(),indices=input.ReadInt32(),num=input.ReadInt32();
        var header=Read(input,8);
        float pitch=header[6],x0=header[0],z0=header[1];
        int nx=1+(int)Math.Ceiling((header[2]-x0)/pitch),nz=1+(int)Math.Ceiling((header[3]-z0)/pitch);
        var joints=new Bonds(path+".joints09",digest,count);
        var risers=new SupportedRisers(args[1],digest,count);
        var Bodies=new Solid[num];
""" + section(s,'            for(int i=0;i<num;i++){\n                var b=Read(input,5)','            sky=Read(input,num*8192)') +"""
        input.BaseStream.Seek(4L*num*(8192+32),SeekOrigin.Current);
        var map=new ColumnWind.ReceiverMap(new ColumnWind(Bodies));
        const bool LiveHall=true,ClimateOnly=false;
        using var oracle=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        ComputeBuffer bed;
""" + section(s,'            bool compactLinks=','            // Index order only.')+section(s,'            const int chunk=65536;\n            // Each group stores','                    if(exterior!=null && floats[j+1]<=1.023f)')+section(s,'                    double y=floats[j+1]+.5*pitch;','                if(page!=null)for(int j=0;j<size;j+=11)')+"""
                oracle.AppendData(MemoryMarshal.AsBytes(words.AsSpan(0,size)));
""" + section(s,'                // All CPU readers, including the riser and joint patches, have','            windCount=map.Rows.Count;')+"""
        if(SurveyLayout14(bed,count)!=5)throw new Exception("Wrong layout");
        bed.Dispose();
        Console.WriteLine($"{count} {map.Rows.Count} {keys.Count} {bed.count*4} {Convert.ToHexString(oracle.GetHashAndReset())}");
    }
}
"""
    code=code.replace('if(SurveyLayout14(bed,count)!=5)',f'if(SurveyLayout14(bed,count)!={mode})')
    (work/'test.cs').write_text(code,'utf-8')
    shared=engine/'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    refs=['-r:'+str(p) for p in shared.glob('*.dll') if p.name in ('System.Private.CoreLib.dll','System.Runtime.dll','System.Collections.dll','System.Memory.dll','System.IO.dll','System.Console.dll','System.Security.Cryptography.Algorithms.dll','System.Security.Cryptography.Primitives.dll')]
    subprocess.run([dotnet,engine/'DotNetSdkRoslyn/csc.dll','-nologo','-t:exe','-out:test.dll','-optimize+',*refs,'test.cs'],cwd=work,check=True)
    (work/'test.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net6.0','framework':{'name':'Microsoft.NETCore.App','version':shared.name}}}))
    out=subprocess.check_output([dotnet,'test.dll',asset,root/'Lab/Assets/StreamingAssets/Risers14.bytes',*(['-rankedBed14'] if mode==4 else [])],cwd=work,text=True).strip()
    print('After patches',out,flush=True)
    return out.split()
def gpu(work):
    data=np.memmap(work/'bed.raw',dtype='<u4',mode='r')
    code='ByteAddressBuffer Bed:register(t0);\n'+access.read_text('utf-8-sig')+"""
RWByteAddressBuffer Words:register(u0);
[numthreads(256,1,1)]
void Check(uint j:SV_DispatchThreadID){
    uint i=FIRST+j;
    if(i>=7746300u)return;
    uint offset14=bedOffset14(i);
    Words.Store4(j*44u,asuint(bedSite14(i)));
    Words.Store2(j*44u+16u,uint2(bedSkies14(i),bedFlags14(i)));
    if(bedClearance14(i)!=asuint(bedSite14(i).w))Words.Store(j*44u+12u,0xffffffffu);
    Words.Store(j*44u+24u,asuint(bedColumn14(offset14)));
    Words.Store4(j*44u+28u,asuint(bedLinks14(i)));
}
"""
    oracle=hashlib.sha256()
    page=1<<21
    for start in range(0,n,page):
        space()
        size=min(page,n-start)
        cells=run(code.replace('FIRST',str(start)+'u'),'Check',[(data,0)],[(np.zeros((size,11),'<u4'),0)],(size+255)//256,mode=5)[0]
        oracle.update(cells)
        del cells
    del data
    return oracle.hexdigest().upper()
if __name__=='__main__':
    space()
    with tempfile.TemporaryDirectory(dir=here) as name:
        work=Path(name)
        start=time.perf_counter()
        count,rows,axes,size,expected=cpu(work)
        print("Compile/read/patch/pack/CPU hash (s)",time.perf_counter()-start,flush=True)
        assert int(count)==n and int(axes)<=2048 and expected=="0C05CB817A047521F891FD1A2C65C47D230087F462EBF0C81111E508F56A00D0"
        actual=gpu(work)
        assert actual==expected,(expected,actual)
        report=dict(nodes=n,windRows=int(rows),axisCount=int(axes),dx11DecodedWords=n*11,
                    sha256=actual,layout5Bytes=int(size),savedVsLayout4=24*n+16384+12*((n+31)//32)-int(size),
                    sourceSha256={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in [mesh,access]})
        text=json.dumps(report,indent=2)
        out=here/'bench' if root==here else here
        (out/'attribute-bed14.json').write_text(text,'utf-8')
        print(text)

