"""Execute the current C# roof paging and seam patcher with in-memory buffer
stand-ins. Compare the donor of every indexed corner to the 32-bit survey."""
from firn_replay import D, B, cells, flight
import json,tempfile,subprocess
from pathlib import Path
src=(D/'Lab/Assets/JianXiuSnow/SnowSolid.cs').read_text('utf-8-sig')
body=src[src.index('        static void BuildRoofPages14'):src.index('        // Only full roof charts')]
code="""
using System;
using System.IO;
using System.Collections.Generic;
namespace Unity.Collections {
enum Allocator {Persistent}
sealed class NativeArray<T>:IDisposable {
 public T[] a; public NativeArray(int n,Allocator _) {a=new T[n];}
 public T this[int i]{get=>a[i];set=>a[i]=value;}
 public void Dispose(){}
}}
class Check {
 static class Application {public static string streamingAssetsPath; public static bool isBatchMode=true;}
 static class Debug {public static void Log(string s){}}
 static class SnowInput {public static void Fill(BinaryReader f,byte[] buf,int count){
    for(int i=0;i<count;){int n=f.Read(buf,i,count-i);if(n==0)throw new EndOfStreamException();i+=n;}
 }}
 struct Bounds {public int id;}
 const int Samples=7,Flags=0;
 enum VertexAttribute {Position,Normal,Color}
 enum VertexAttributeFormat {Float32}
 enum IndexFormat {UInt16}
 struct VertexAttributeDescriptor {public VertexAttributeDescriptor(VertexAttribute attr,VertexAttributeFormat f=VertexAttributeFormat.Float32,int dim=3){}}
 struct SubMeshDescriptor {
  public int first,len,baseVertex,firstVertex,vertexCount;public Bounds bounds;
  public SubMeshDescriptor(int f,int n):this(){first=f;len=n;}
 }
 class ComputeBuffer {
  public int[] ids;
  public ComputeBuffer(int n,int stride){ids=new int[n];Array.Fill(ids,-1);}
  public void SetData(int[] a,int i,int j,int n)=>Array.Copy(a,i,ids,j,n);
 }
 class Mesh {
  public ushort[] ix;
  public List<SubMeshDescriptor> parts=new List<SubMeshDescriptor>();
  public int subMeshCount;
  public void SetVertexBufferParams(int n,params VertexAttributeDescriptor[] v){}
  public void SetIndexBufferParams(int n,IndexFormat fmt){ix=new ushort[n];Array.Fill(ix,ushort.MaxValue);}
  public void SetIndexBufferData(ushort[] a,int i,int j,int n,int flags)=>Array.Copy(a,i,ix,j,n);
  public void SetSubMesh(int i,SubMeshDescriptor s,int flags){if(i!=parts.Count)throw new Exception();parts.Add(s);}
 }
 class Chart {public int level,n,m,faces; public bool flight,terrace; public Bounds[] regions;public Mesh mesh=new Mesh();public ComputeBuffer source14;}
""" + body + """
 static void Main(string[] args) {
  Application.streamingAssetsPath=args[1];
  using var f=new BinaryReader(File.OpenRead(args[0]));
  if(f.ReadInt32()!=0x56343153||f.ReadInt32()!=4)throw new IOException();
  int blocks=f.ReadInt32();f.ReadInt32();int w=f.ReadInt32(),h=f.ReadInt32();
  var digest=f.ReadBytes(32);f.BaseStream.Position+=w*h*10;
  for(int j=0;j<blocks;j++){
   var c=new Chart{level=f.ReadInt32(),n=f.ReadInt32(),m=f.ReadInt32(),faces=f.ReadInt32()};
   f.BaseStream.Position+=24;
   int batches=f.ReadInt32();
   var offsets=new int[batches+1];c.regions=new Bounds[batches];
   for(int b=0;b<batches;b++){
    offsets[b+1]=offsets[b]+3*f.ReadInt32();f.BaseStream.Position+=24;c.regions[b].id=b;
   }
   f.BaseStream.Position+=52L*c.n+24L*c.m;
   if(c.level<=0){f.BaseStream.Position+=12L*c.faces;continue;}
   var edits=SeamEdits(c,digest);
   long start=f.BaseStream.Position;
   BuildRoofPages14(c,f,c.n+Samples*c.m,offsets,edits,new int[262144],new byte[1048576]);
   if(f.BaseStream.Position!=start+12L*c.faces)throw new IOException("cursor");
   f.BaseStream.Position=start;
   int pos=0,edit=0,baseV=0;
   foreach(var part in c.mesh.parts){
    if(part.first!=pos||part.len%3!=0||part.baseVertex!=baseV||pos<offsets[part.bounds.id]||pos+part.len>offsets[part.bounds.id+1])throw new IOException("part");
    for(int a=0;a<part.len;a++,pos++){
     int id=f.ReadInt32();
     if(edits!=null&&edit<edits.Length&&pos==edits[edit]){
      if(edits[edit+1]!=id)throw new IOException("bad edit");
      id=edits[edit+2];edit+=3;
     }
     int ix=c.mesh.ix[pos];
     if(ix>=part.vertexCount||c.source14.ids[part.baseVertex+ix]!=id)throw new IOException("donor");
    }
    baseV+=part.vertexCount;
   }
   if(pos!=3*c.faces||edit!=(edits?.Length??0)||baseV!=c.source14.ids.Length)throw new IOException("count");
   Console.WriteLine($"{c.level} {c.faces} {pos} {edit/3} {batches} {c.mesh.parts.Count}");
  }
 }
}
"""
engine=Path('E:/Unity/Editors/6000.3.24f1/Editor/Data')
dotnet=engine/'NetCoreRuntime/dotnet.exe'
with tempfile.TemporaryDirectory(dir=B/'temp') as tmp:
    w=Path(tmp)
    (w/'verify.cs').write_text(code,'utf8')
    shared=engine/'NetCoreRuntime/shared/Microsoft.NETCore.App/6.0.21'
    refs=['-r:'+str(p) for p in shared.glob('*.dll') if p.name in ('System.Private.CoreLib.dll','System.Runtime.dll','System.Collections.dll','System.Memory.dll','System.IO.dll','System.Console.dll')]
    subprocess.run([dotnet,engine/'DotNetSdkRoslyn/csc.dll','-nologo','-warn:0','-t:exe','-out:verify.dll','-optimize+',*refs,'verify.cs'],cwd=w,check=True)
    (w/'verify.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net6.0','framework':{'name':'Microsoft.NETCore.App','version':shared.name}}}))
    res=subprocess.check_output([dotnet,'verify.dll',cells.with_suffix('.volume14'),flight.parent],cwd=w,text=True)
    rows=[dict(zip('level faces corners seamEdits originalDraws pages'.split(),map(int,line.split()),strict=True)) for line in res.splitlines()]
    assert sorted(row['level'] for row in rows)==[1,2,3,4]
    sums={k:sum(item[k] for item in rows) for k in rows[0] if k!='level'}
    print(sums)
    (B/'roof-reindex.json').write_text(json.dumps(dict(rows=rows,totals=sums,donorMismatches=0),indent=2))