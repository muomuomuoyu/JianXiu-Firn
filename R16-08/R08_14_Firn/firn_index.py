"""Replay actual 104 streams through the production indexer. Tangents are test fixtures."""
from pathlib import Path
import tempfile,subprocess,json
from full14 import free_mb
D=Path(__file__).resolve().parent
engine=Path('E:/Unity/Editors/6000.3.24f1/Editor/Data')
dotnet=engine/'NetCoreRuntime/dotnet.exe'
def main():
 s=(D/'Lab/Assets/JianXiuSnow/RigidMeshStreams.cs').read_text('utf-8-sig')
 impl=s[s.index('        internal sealed class MappedIndexer'):s.index('            // Called after UV repair')]
 sources=(D/'Lab/Assets/Snow104V4')
 select='\n'.join(line for line in (sources/'WinterFinish.cs').read_text('utf-8-sig').splitlines() if 'static bool Grain(' in line or 'static bool Stone(' in line)
 code="""using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Runtime.InteropServices;
struct Vector3 {public float x,y,z;}
struct Vector2 {public float x,y;}
struct Vector4 {public float x,y,z,w;}
""" + impl + "}\nclass Check {\n" + select + """
    static T[] Read<T>(BinaryReader r,int n) where T:unmanaged {
        var a=new T[n];
        var bytes=MemoryMarshal.AsBytes(a.AsSpan());
        while(!bytes.IsEmpty){
            int k=r.Read(bytes);if(k<=0)throw new EndOfStreamException();
            bytes=bytes.Slice(k);
        }
        return a;
    }
    static bool Equal<T>(T a,T b) where T:unmanaged {
        return MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref a,1)).SequenceEqual(
               MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref b,1)));
    }
    static void Main(string[] args){
        var indexer=new MappedIndexer();
        var nz=BitConverter.Int32BitsToSingle(int.MinValue);
        var nn=BitConverter.Int32BitsToSingle(0x7fc00001);
        var group=new[]{new[]{0,1,2,3,4,5,6,7,8}};
        var normals=new Vector3[9];normals[8].z=1;
        var uv0=new Vector2[9];uv0[7].y=nz;
        var t0=new Vector4[9];t0[1].w=1;t0[2].w=-1;t0[3].w=nz;t0[4].y=nn;t0[5].y=nn;
        if(indexer.Compact(new Vector3[9],normals,uv0,t0,group)!=7||string.Join(",",group[0])!="0,1,2,3,4,4,0,5,6")
            throw new Exception("seam test");
        using var r=new BinaryReader(new GZipStream(File.OpenRead(args[0]),CompressionMode.Decompress));
        int I()=>r.ReadInt32();
        string Str()=>Encoding.UTF8.GetString(r.ReadBytes(I()));
        if(Str()!="JX104ABB/1"||Str().Length!=64)throw new Exception("format");
        int templates=I(),tested=0,reduced=0,total=0,corners=0,duplicates=0,changed=0;
        for(int i=0;i<templates;i++){
            string label=Str();int n=I(),parts=I(),copies=I();
            var p=Read<Vector3>(r,n);var norm=Read<Vector3>(r,n);var uv=Read<Vector2>(r,n);
            var groups=new int[parts][];
            bool mapped=false;
            for(int j=0;j<parts;j++){
                I();int kind=I();string mat=Str();
                mapped|=kind>=0||Grain(mat)||Stone(mat)||mat.Contains("釉")||mat.Contains("金");
                r.ReadBytes(12);groups[j]=Read<int>(r,I());
            }
            if(r.ReadBytes(copies*64).Length!=copies*64)throw new EndOfStreamException();
            if(n<96||!mapped)continue;
            total+=n;tested++;
            var original=(Vector3[])p.Clone();var originalN=(Vector3[])norm.Clone();var originalUV=(Vector2[])uv.Clone();
            var source=Array.ConvertAll(groups,a=>(int[])a.Clone());
            var t=new Vector4[n];
            for(int j=0;j<n;j++)t[j]=new Vector4{x=1,w=(j%11==0)?-1:1};
            var originalT=(Vector4[])t.Clone();
            int u=indexer.Compact(p,norm,uv,t,groups);
            duplicates+=n-u;
            if(u<n)reduced++;
            for(int j=0;j<parts;j++){
                for(int l=0;l<groups[j].Length;l++){
                    int a=source[j][l],b=groups[j][l];
                    if((uint)b>=u||!Equal(original[a],p[b])||!Equal(originalN[a],norm[b])||
                       !Equal(originalUV[a],uv[b])||!Equal(originalT[a],t[b]))throw new Exception(label);
                    corners++;
                    if(a!=b)changed++;
                }
            }
        }
        if(templates!=1720||r.BaseStream.ReadByte()!=-1||changed==0)throw new Exception("source");
        Console.WriteLine($"{templates} {tested} {reduced} {total} {corners} {changed} {duplicates}");
    }
}
"""
 with tempfile.TemporaryDirectory(dir=D/'bench/temp') as tmp:
    w=Path(tmp)
    (w/'verify.cs').write_text(code,'utf8')
    shared=engine/'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    refs=['-r:'+str(p) for p in shared.glob('*.dll') if p.name in ('System.Private.CoreLib.dll','System.Runtime.dll','System.Collections.dll','System.Memory.dll','System.IO.dll','System.IO.Compression.dll','System.Console.dll')]
    subprocess.run([dotnet,engine/'DotNetSdkRoslyn/csc.dll','-nologo','-warn:0','-t:exe','-out:verify.dll','-optimize+',*refs,'verify.cs'],cwd=w,check=True)
    (w/'verify.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net6.0','framework':{'name':'Microsoft.NETCore.App','version':shared.name}}}))
    res=subprocess.check_output([dotnet,'verify.dll',sources/'Abb104.bytes'],cwd=w,text=True)
    data=dict(zip('templates tested compacted sourceVertices triangleCorners remappedCorners duplicates'.split(),map(int,res.split()),strict=True))
    data.update(tangents='synthetic +1/-1 handedness, source UVs without finish',cornerMismatches=0)
    print(data)
    (D/'bench/mesh-replay.json').write_text(json.dumps(data,indent=2))
if __name__=='__main__':main()
