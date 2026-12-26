using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104
{
    // Immutable indexed meshes, shared by every occurrence. Positions are author-local.
    internal sealed class Abb104
    {
        // The paint return and the backing panel have coincident end
        // faces in the source kit. Keep all bevel rings together and
        // project the coping 0.7 mm past the flush boards at both ends.
        // This is a fit correction for the measured 104 fascia only.
        const float EndGrainStep14=.0007f;
        internal static float CopingEnd14(float x){
            float a=Mathf.Abs(x);
            return a>=7.5364f&&a<=7.5401f ? x+Mathf.Sign(x)*EndGrainStep14 : x;
        }
        internal static int FitSurveyCoping14(string label,Span<float> vertices){
            if(!label.Contains("退朱顺纹"))return 0;
            // Local snapshots have been flattened by material. Recover
            // the two 15.08 x 0.17 x 0.134 m extrusions in building space.
            int changed=0;
            for(int j=0;j<vertices.Length;j+=8){
                float x=vertices[j],y=vertices[j+1],z=vertices[j+2];
                if(y<8.4499f||y>8.6201f)continue;
                if(Mathf.Min(Mathf.Abs(z+3.7388115f),Mathf.Abs(z-6.3011665f))>.0671f)continue;
                float corrected=CopingEnd14(x);
                if(corrected==x)continue;
                vertices[j]=corrected;changed++;
            }
            return changed;
        }
        // Keep the TextAsset alive for the lifetime of the borrowed native view.
        // GZipStream pulls only the bytes it needs instead of a second full asset.
        internal sealed class PackedMeshStream : Stream {
            TextAsset owner;
            readonly Unity.Collections.NativeArray<byte> bytes;
            int pos;
            public PackedMeshStream(TextAsset asset){
                owner=asset;
                bytes=asset.GetData<byte>();
            }
            public override bool CanRead=>owner!=null;
            public override bool CanSeek=>false;
            public override bool CanWrite=>false;
            public override long Length=>bytes.Length;
            public override long Position{get=>pos;set=>throw new NotSupportedException();}
            public override int Read(byte[] buffer,int offset,int length){
                if(owner==null)throw new ObjectDisposedException(nameof(PackedMeshStream));
                if(buffer==null)throw new ArgumentNullException(nameof(buffer));
                if(offset<0||length<0||offset>buffer.Length-length)throw new ArgumentOutOfRangeException();
                int n=Math.Min(length,bytes.Length-pos);
                if(n>0)Unity.Collections.NativeArray<byte>.Copy(bytes,pos,buffer,offset,n);
                pos+=n;
                return n;
            }
            protected override void Dispose(bool disposing){owner=null;base.Dispose(disposing);}
            public override void Flush(){}
            public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
            public override void SetLength(long value)=>throw new NotSupportedException();
            public override void Write(byte[] buffer,int offset,int length)=>throw new NotSupportedException();
        }
        readonly BinaryReader r;
        readonly Inspection104 view;
        readonly List<Object> owned;
        readonly Dictionary<int,Material> library=new Dictionary<int,Material>();
        internal readonly GalleryDistance Distance;
        internal readonly WinterFinish Finish;
        readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        readonly List<Vector3> points=new List<Vector3>();
        int I()=>r.ReadInt32();
        float F()=>r.ReadSingle();
        string Str()=>Encoding.UTF8.GetString(r.ReadBytes(I()));
        T[] Block<T>(int n) where T:unmanaged {
            var a=new T[n];
            var dest=System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan());
            while(dest.Length!=0){
                int got=r.BaseStream.Read(dest);
                if(got<=0)throw new EndOfStreamException();
                dest=dest.Slice(got);
            }
            return a;
        }
        Material Surface(int id,int kind,string name,Color pigment,Material[] palette){
            if(library.TryGetValue(id,out var cached))return cached;
            if(kind>=0)return library[id]=Finish!=null?Finish.Original(view.finishes[kind],kind):view.finishes[kind];
            int index=Array.IndexOf(view.frame.names,name);
            Color color=index>=0?view.frame.colors[index]:pigment.gamma;
            if(name.Contains("石狮"))color=new Color(.58f,.57f,.54f);
            var m=new Material(view.lit){name=name,hideFlags=HideFlags.HideAndDontSave};
            m.SetColor("_BaseColor",color);bool gold=name.Contains("金");
            m.SetFloat("_Smoothness",gold?.59f:name.Contains("釉")?.48f:.29f);
            if(gold)m.SetColor("_BaseColor",color*new Color(.92f,.803f,.68f,1));
            m.SetFloat("_Metallic",gold?.72f:0);m.SetFloat("_DoubleSidedEnable",1);
            if(Finish!=null&&(gold||name.Contains("釉")))Finish.ApplyGlaze(m,gold);
            else if(Finish!=null&&(WinterFinish.Grain(name)||WinterFinish.Stone(name)))
                Finish.Apply(m,WinterFinish.Stone(name));
            HDMaterial.ValidateMaterial(m);owned.Add(m);library[id]=m;return m;
        }
        // Keep individual, UV-varied timber renderers. Other repeated parts
        // share an immutable mesh and draw in batches on the dynamic scene.
        readonly List<(Mesh mesh,Material mat,Matrix4x4[] matrices)> batches=new();
        internal IReadOnlyList<(Mesh mesh,Material mat,Matrix4x4[] matrices)> Instances => batches;
        public void Submit(ShadowCastingMode casting=ShadowCastingMode.On,int? layer=null){
            if(!view.house.gameObject.activeInHierarchy)return;
            foreach(var b in batches){
                var rp=new RenderParams(b.mat){camera=view.eye,shadowCastingMode=casting,
                    receiveShadows=true,layer=layer??view.gameObject.layer,motionVectorMode=MotionVectorGenerationMode.Camera};
                Graphics.RenderMeshInstanced(rp,b.mesh,0,b.matrices);
            }
        }
        public Abb104(Inspection104 v,List<Object> objects,Transform parent,Material[] palette,bool indexSolid=false){
            view=v;owned=objects;
#if UNITY_EDITOR_WIN
            if(Application.isBatchMode)GC.Collect();
#endif
            using var file=new PackedMeshStream(view.abbGeometry);
            using var reader=new BinaryReader(new GZipStream(file,CompressionMode.Decompress));r=reader;
            if(Str()!="JX104ABB/1"||Str()!="cbedc7ad1525cbaf4a1bd0d62d596886a59da582f5d7617dfc1109f0a13314a5")throw new InvalidDataException("104 production source");
            int total=I(),instances=0,tris=0,saved=0;
            if(indexSolid)Distance=new GalleryDistance(owned,view.abbGeometry,total);
            if(indexSolid)Finish=new WinterFinish(owned);
            Bounds bounds=default;
            var timber=new Dictionary<Material,Timber104>();
            // Keep the original material slots and authored tangent frames.
            // Repeated timber can use the regular high-detail 104 renderer
            // with per-slot UV translations, without expanding every corner.
            bool sharedTimber=Array.IndexOf(Environment.GetCommandLineArgs(),"-sharedTimber14")>=0;
            var indexer=indexSolid?new JianXiu.Snow.RigidMeshStreams.MappedIndexer():null;
            int woodCopies=0,woodTemplates=0;
            long woodVertexBytes=0,woodIndexBytes=0;
            bool live=view.frame.live!=null&&Application.isPlaying&&parent.localToWorldMatrix==Matrix4x4.identity;
            for(int t=0;t<total;t++){
#if UNITY_EDITOR_WIN
                // The synchronous reader prevents EditorApplication.update from polling.
                if(Application.isBatchMode && (t&255)==255)GC.Collect();
                if((t&15)==0)JianXiu.R16.StormAir.BeforeStormAllocation?.Invoke(2304);
#endif
                string name=Str();int n=I(),parts=I(),copies=I();
                var mesh=new Mesh{name=name,indexFormat=n>65535?IndexFormat.UInt32:IndexFormat.UInt16,hideFlags=HideFlags.HideAndDontSave};
                owned.Add(mesh);var positions=Block<Vector3>(n);
                if(name=="104 平座·檐口压边"&&n==216){
                    int moved=0;
                    for(int i=0;i<n;i++){
                        float x=CopingEnd14(positions[i].x);
                        if(x==positions[i].x)continue;
                        positions[i].x=x;moved++;
                    }
                    if(moved>0)Debug.Log($"SNOW_COPING_END copies={copies} moved={moved} stepMm=0.7");
                }
                mesh.vertices=positions;var normals=Block<Vector3>(n);mesh.normals=normals;
                var groups=new int[parts][];
                var uv=Block<Vector2>(n);
                mesh.uv=uv;mesh.subMeshCount=parts;
                var mats=new Material[parts];var types=new int[parts];bool mapped=false,statue=false;
                for(int k=0;k<parts;k++){
                    int id=I(),kind=I();string label=Str();var color=new Color(F(),F(),F());
                    types[k]=kind;mapped|=kind>=0;mats[k]=Surface(id,kind,label,color,palette);
                    if(Finish!=null){
                        mapped|=WinterFinish.Grain(label)||WinterFinish.Stone(label)||label.Contains("釉")||label.Contains("金");
                        statue|=label.Contains("石狮");
                    }
                    int count=I();var indices=Block<int>(count);
                    groups[k]=indices;mesh.SetTriangles(indices,k,false);tris+=copies*(count/3);
                }
                var far=Distance?.Read(groups,n);
                if(indexSolid && name.EndsWith("·鼓镜覆盆",StringComparison.Ordinal) && n==624 && parts==1){
                    // Read the original distance record before changing topology.
                    // Identical turned profile for the raster survey and both render distances.
                    float maxRadius=0;
                    foreach(var p in positions)maxRadius=Mathf.Max(maxRadius,p.x);
                    string filename="Drum"+Mathf.RoundToInt(maxRadius*10000)+".bytes";
                    using var drum=new BinaryReader(File.OpenRead(Path.Combine(Application.streamingAssetsPath,filename)));
                    if(drum.ReadUInt32()!=0x314d5244)throw new InvalidDataException(filename);
                    n=drum.ReadInt32();int length=drum.ReadInt32();
                    if(n!=4386||length!=24576)throw new InvalidDataException(filename);
                    positions=new Vector3[n];normals=new Vector3[n];uv=new Vector2[n];
                    for(int i=0;i<n;i++){
                        positions[i]=new Vector3(drum.ReadSingle(),drum.ReadSingle(),drum.ReadSingle());
                        normals[i]=new Vector3(drum.ReadSingle(),drum.ReadSingle(),drum.ReadSingle());
                        uv[i]=new Vector2(drum.ReadSingle(),drum.ReadSingle());
                    }
                    tris+=copies*((length-groups[0].Length)/3);
                    int[] indices=new int[length];
                    for(int i=0;i<length;i++)indices[i]=drum.ReadInt32();
                    groups[0]=indices;far=null;
                    mesh.Clear();mesh.vertices=positions;mesh.normals=normals;mesh.uv=uv;
                    mesh.SetTriangles(indices,0,false);
                    Debug.Log($"SNOW_TURN {filename} placements={copies} facets={length/3}");
                }
                // The authored plinth already contains a two-segment fillet.
                // Reparameterize its existing octants, preserving extrema,
                // UVs and index order at every placement and LOD.
                if(indexSolid && name.EndsWith("·方础",StringComparison.Ordinal) && n==216){
                    var half=Vector3.zero;
                    foreach(var p in positions)half=Vector3.Max(half,p);
                    const float cut=.0035f;
                    var inner=half-Vector3.one*cut;
                    bool compatible=true;
                    foreach(var p in positions){
                        var e=Vector3.Max(Vector3.zero,new Vector3(Mathf.Abs(p.x),Mathf.Abs(p.y),Mathf.Abs(p.z))-inner);
                        if(Mathf.Abs(e.magnitude-cut)>.00008f){compatible=false;break;}
                    }
                    if(compatible){
                        for(int i=0;i<n;i++){
                            Vector3 pt=positions[i];
                            var sign=new Vector3(Mathf.Sign(pt.x),Mathf.Sign(pt.y),Mathf.Sign(pt.z));
                            float radius=.036f+.004f*sign.x*sign.z+.002f*sign.z;
                            var radii=new Vector3(radius,.014f+.001f*sign.x,radius);
                            positions[i]=pt+Vector3.Scale(pt-Vector3.Scale(sign,half),radii/cut-Vector3.one);
                            var normal=normals[i];
                            normals[i]=new Vector3(normal.x/radii.x,normal.y/radii.y,normal.z/radii.z).normalized;
                        }
                        mesh.vertices=positions;mesh.normals=normals;
                        Debug.Log($"SNOW_FILLET {name} placements={copies} variable radius, original bounds");
                    }
                }
                if(statue){
                    // Carved lions have no authored UVs. Cylindrical grain in
                    // the source frame, with planar coordinates at the poles.
                    mesh.RecalculateBounds();
                    var center=mesh.bounds.center;float scale=1/Mathf.Max(.001f,mesh.bounds.size.magnitude);
                    for(int i=0;i<n;i++){
                        Vector3 point=(positions[i]-center)*scale;
                        uv[i]=Mathf.Abs(normals[i].y)>.86f?new Vector2(point.x,point.z)*2:
                            new Vector2(Mathf.Atan2(point.z,point.x)/Mathf.PI,point.y*2);
                    }
                    mesh.uv=uv;
                }
                if(Finish!=null){
                    Finish.Carve(mesh,positions,normals,groups);
                    if(!statue){
                        int repaired=WinterFinish.StoneFrame(positions,uv,groups,mats,types);
                        if(repaired>0){
                            mesh.uv=uv;mapped=true;
                            Debug.Log($"SNOW_STONE_FRAME {name} vertices={repaired} copies={copies}");
                        }
                    }
                    if((name.Contains("瓦当")||name.Contains("滴水"))&&WinterFinish.MapOrnament(positions,uv)){
                        mesh.uv=uv;mapped=true;
                    }
                }
                mesh.RecalculateBounds();if(mapped)mesh.RecalculateTangents();
                bool wood=live&&Array.TrueForAll(types,k=>k==1||k==2||k==4);
                bool reuse=wood&&sharedTimber&&copies>1;
                if(reuse){
                    woodCopies+=copies;woodTemplates++;
                    woodVertexBytes+=(long)(copies-1)*n*mesh.GetVertexBufferStride(0);
                    foreach(var part in groups)woodIndexBytes+=(long)(copies-1)*part.Length*(n>65535?4:2);
                    wood=false;
                }
                bool pack=indexSolid&&mapped&&!wood&&positions.Length>=96;
                var tangents=wood||pack||(!wood&&far!=null&&mapped)?mesh.tangents:null;
                var remap=wood?new int[n]:null;
                if(!wood&&far!=null)Distance.Add(mesh,far,positions,normals,mapped?uv:null,mapped?tangents:null);
                if(pack)indexer.Upload(mesh,positions,normals,uv,tangents,groups);
                if(indexSolid&&!mapped)saved+=copies*JianXiu.Snow.RigidMeshStreams.IndexSolid(mesh,positions,normals,groups);
                if(!wood)mesh.UploadMeshData(true);
                bool batch=!name.Contains("夯筑台芯")&&view.frame.live!=null&&Application.isPlaying&&SystemInfo.supportsInstancing&&copies>1&&
                    copies<=500&&parts==1&&types[0]<0&&parent.localToWorldMatrix==Matrix4x4.identity;
                Matrix4x4[] transforms=null;
                if(batch){
                    mats[0].enableInstancing=true;transforms=new Matrix4x4[copies];
                    batches.Add((mesh,mats[0],transforms));
                }
                for(int j=0;j<copies;j++){
                    var matrix=Matrix4x4.identity;
                    for(int a=0;a<3;a++)for(int b=0;b<4;b++)matrix[a,b]=F();
                    var grain=new Vector4(1,1,F(),F());var cut=new Vector4(1,1,F(),F());
                    if(wood){
                        for(int k=0;k<parts;k++){
                            if(!timber.TryGetValue(mats[k],out var page))
                                timber[mats[k]]=page=new Timber104(parent,mats[k],owned);
                            page.Append(matrix,types[k]==1?grain:cut,positions,normals,tangents,uv,groups[k],remap,Distance,far?[k]);
                        }
                        if(instances++==0)bounds=new Bounds(matrix.MultiplyPoint3x4(positions[0]),Vector3.zero);
                        foreach(var point in positions)bounds.Encapsulate(matrix.MultiplyPoint3x4(point));
                        continue;
                    }
                    if(batch){
                        transforms[j]=matrix;
                        if(instances++==0)bounds=new Bounds(matrix.MultiplyPoint3x4(positions[0]),Vector3.zero);
                        foreach(var point in positions)bounds.Encapsulate(matrix.MultiplyPoint3x4(point));
                        continue;
                    }
                    var go=new GameObject(name){hideFlags=HideFlags.HideAndDontSave};
                    // HDRP validates cached sunlight through GetShadowCasterBounds.
                    // Keep the actual rammed-earth foundation in the camera cull.
                    if(live&&!name.Contains("夯筑台芯"))go.layer=Opaque104.Layer;
                    var tr=go.transform;tr.SetParent(parent,false);
                    tr.localPosition=matrix.GetColumn(3);
                    tr.localRotation=Quaternion.LookRotation(matrix.GetColumn(2),matrix.GetColumn(1));
                    tr.localScale=new Vector3(matrix.GetColumn(0).magnitude,matrix.GetColumn(1).magnitude,matrix.GetColumn(2).magnitude);
                    var actual=Matrix4x4.TRS(tr.localPosition,tr.localRotation,tr.localScale);
                    for(int q=0;q<12;q++)if(Mathf.Abs(actual[q]-matrix[q])>.00005f)throw new InvalidDataException("Shear: "+name);
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var mr=go.AddComponent<MeshRenderer>();mr.sharedMaterials=mats;
                    if(live)mr.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
                    for(int k=0;k<parts;k++)if(types[k]==1||types[k]==2||types[k]==4){
                        var delta=types[k]==1?grain:cut;
                        block.Clear();
                        // Baking used UV0+delta before the material's own ST.
                        // Compose in the same order, including unlinked detail.
                        if(reuse){
                            Vector4 Translate(string map){
                                Vector2 scale=mats[k].GetTextureScale(map),offset=mats[k].GetTextureOffset(map);
                                return new Vector4(scale.x,scale.y,offset.x+scale.x*delta.z,offset.y+scale.y*delta.w);
                            }
                            block.SetVector("_BaseColorMap_ST",Translate("_BaseColorMap"));
                            if(mats[k].HasProperty("_LinkDetailsWithBase") && mats[k].GetFloat("_LinkDetailsWithBase")<.5f)
                                block.SetVector("_DetailMap_ST",Translate("_DetailMap"));
                        }else block.SetVector("_BaseColorMap_ST",delta);
                        mr.SetPropertyBlock(block,k);
                    }
                    // Use vertex extrema rather than the rotated object bounding box.
                    if(instances++==0)bounds=new Bounds(actual.MultiplyPoint3x4(positions[0]),Vector3.zero);
                    var bb=mr.bounds;
                    if(!bounds.Contains(bb.min)||!bounds.Contains(bb.max))
                        foreach(var p in positions)bounds.Encapsulate(actual.MultiplyPoint3x4(p));
                }
                if(wood){owned.Remove(mesh);Object.Destroy(mesh);}
            }
            if(sharedTimber)Debug.Log($"SNOW_TIMBER_SHARE templates={woodTemplates} copies={woodCopies} vertexBytes={woodVertexBytes} indexBytes={woodIndexBytes}");
            if(indexSolid)Debug.Log($"SNOW_MAPPED_INDEX templates={indexer.compacted} vertexBytes={indexer.vertexBytes} indexBytes={indexer.indexBytes}");
            if(indexSolid)Debug.Log($"Solid stream vertices saved over all instances {saved}");
            int pages=0,woodTris=0;
            foreach(var page in timber.Values){page.Flush();pages+=page.draws;woodTris+=page.triangles;}
            Debug.Log($"104 timber {pages} pages, {woodTris} triangles");
            if(instances!=11680||tris!=11992678+(indexSolid?38*(8192-332):0)||r.BaseStream.ReadByte()!=-1)throw new InvalidDataException("Incomplete 104");
            r=null; // release the disposed reader and its compressed input
            view.triangles+=tris;view.productionBounds=bounds;view.productionObjects=instances;
            Debug.Log($"ABB104 loaded {instances} objects, {batches.Count} instanced draws, {total} templates, {tris} triangles. Bounds {bounds.min:F6} to {bounds.max:F6}");
        }
    }
}