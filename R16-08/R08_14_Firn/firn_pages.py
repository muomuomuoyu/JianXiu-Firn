"""Compile the production C# uploader with a byte-saving ComputeBuffer stand-in.
Run its exact storage on the discrete DX11 adapter. Check all receiver words."""
from verify_sky_pages import Source,verify,aperture_bits
from relay_gpu import run, D, np
from full14 import free_mb
from pathlib import Path
import tempfile,hashlib,subprocess,json,time
src=D/'Lab/Assets/JianXiuSnow'
asset=D.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin'
engine=Path('E:/Unity/Editors/6000.3.24f1/Editor/Data')
dotnet=engine/'NetCoreRuntime/dotnet.exe'
n=7746300
def check_memory():
    for _ in range(28):
        if free_mb()>1700:return
        time.sleep(1)
    raise RuntimeError('No check headroom')
def pack(work):
    text=(src/'StormSkyProfiles.cs').read_text('utf-8-sig')
    proc=text[text.index('    internal static class SkyPages14'):text.index('    // Incoming straight-ray')]
    text=(src/'MeshCatchment.cs').read_text('utf-8-sig')
    fill=text[text.index('        internal static void Fill('):text.index('        internal static ComputeBuffer Load(')]
    code="""using System;
using System.IO;
enum ComputeBufferType {Raw,Default}
sealed class ComputeBuffer:IDisposable {
    public readonly int count;
    readonly uint[] words;
    public ComputeBuffer(int size,int stride,ComputeBufferType type){
        count=size;words=new uint[size];
    }
    public void SetData(uint[] data,int first,int offset,int size)=>Array.Copy(data,first,words,offset,size);
    public void Save(string file){
        using var output=File.Create(file);
        output.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()));
    }
    public void Dispose(){}
}
static class SnowInput {
""" + fill + "}\n" + proc + """
class Check {
    static T[] Read<T>(string file) where T:unmanaged{
        var buf=new T[new FileInfo(file).Length/4];
        Buffer.BlockCopy(File.ReadAllBytes(file),0,buf,0,buf.Length*4);
        return buf;
    }
    static void Main(){
        foreach(string name in new[]{"breeze","cone","storm","raw"}){
            using var input=new BinaryReader(File.OpenRead(name+".bin"));
            int sites=(int)input.BaseStream.Length/4;
            int[] owners=name=="breeze"?Read<int>("aperture.bin"):null;
            uint[] tail=name=="storm"?Read<uint>("storm-tail.bin"):null;
            using var table=SkyPages14.Upload(input,sites,name=="cone",null,tail,owners);
            table.Save(name+".pages");
        }
    }
}
"""
    (work/'test.cs').write_text(code,'utf-8')
    shared=engine/'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    refs=['-r:'+str(p) for p in shared.glob('*.dll') if p.name in ('System.Private.CoreLib.dll','System.Runtime.dll','System.Collections.dll','System.Memory.dll','System.IO.dll')]
    subprocess.run([dotnet,engine/'DotNetSdkRoslyn/csc.dll','-nologo','-t:exe','-out:test.dll','-optimize+',*refs,'test.cs'],cwd=work,check=True)
    (work/'test.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net6.0','framework':{'name':'Microsoft.NETCore.App','version':shared.name}}}))
    subprocess.run([dotnet,'test.dll'],cwd=work,check=True)
def gpu(work,tables):
    mesh=(src/'Resources/ContinuousSnow/MeshClimate.compute').read_text('utf-8-sig')
    page=mesh[mesh.index('uint skyPage14('):mesh.index('\n}',mesh.index('uint skySlot14('))+2]
    aperture=mesh[mesh.index('StructuredBuffer<uint4> FootprintRows;'):mesh.index('float precipitationVisibility(')]
    for name in ['breeze','cone','storm','raw']:
        check_memory()
        items=tables[name]
        data=np.fromfile(work/(name+'.pages'),'<u4')
        expected=np.fromfile(work/(name+'.bin'),'<u4')
        if name!='raw':assert hashlib.sha256(data).hexdigest()==items['packed_sha256'],name
        else:assert data[(expected.size+3)//4]>>31==1
        size=expected.size
        header=f'static const uint Count={size}u;\n'+page
        body=header+"""
StructuredBuffer<uint> Input:register(t0);
RWByteAddressBuffer Test:register(u0);
[numthreads(256,1,1)]
void Check(uint i:SV_DispatchThreadID){
    if(i>=Count)return;
    uint h=skySlot14(i,Input[skyPage14(i)],Input[i>>2]);
    Test.Store(4*i,Input[h]);
}"""
        def compare(packed,ref):
            out=run(body,'Check',[(packed,4)],[(np.zeros_like(ref),0)],(size+255)//256)[0]
            assert np.array_equal(ref,out),name
            return int(out.size)
        items['gpuMatched']=compare(data,expected)
        if name=='breeze':
            source=Source(asset,n,name)
            rows=np.array(source.aperture)
            for sector in (0.,3.375,11.5,23.875):
                code=header+f"""
static const float BreezeSector={sector}/3.;
static const uint BreezePages14=1u;
RWStructuredBuffer<uint> Baked:register(u0);
"""+aperture.replace('FootprintRows;', 'FootprintRows:register(t0);').replace('uint FootprintCount,FootprintStart;',f'static const uint FootprintCount={len(rows)}u,FootprintStart=0u;')
                data=run(code,'ApplyFootprintSky',[(rows,16)],[(data,4)],(len(rows)+255)//256)[0]
                expected[source.sites]=aperture_bits(rows,sector)
                compare(data,expected)
            items['gpuWrites']=4*len(rows)
        print(name,size,'C# / DX11 words match',len(data)*4,flush=True)
def main():
    check_memory()
    with tempfile.TemporaryDirectory(dir=D/'bench/temp') as tmp:
        work=Path(tmp)
        tables={}
        for name in ['breeze','cone','storm']:
            check_memory()
            tables[name]=verify(Source(asset,n,name),512,work)
        a=np.arange(1027,dtype='<u4')
        a[512:1024]%=256
        a.tofile(work/'raw.bin')
        tables['raw']={}
        check_memory()
        pack(work)
        gpu(work,tables)
        total=sum(v.get('saved_bytes',0) for v in tables.values())
        print('Saved',total,'bytes',flush=True)
        (D/'bench/sky-pages.json').write_text(json.dumps(dict(tables=tables,savedBytes=total),indent=2))
if __name__=='__main__':main()