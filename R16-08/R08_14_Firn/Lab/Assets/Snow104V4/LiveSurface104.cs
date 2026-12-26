using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104
{
    internal sealed class LiveSurface104 : IDisposable
    {
        readonly ComputeShader cs;
        readonly Mesh mesh;
        readonly Material mat;
        readonly Texture2D optical;
        static Texture2D Optics(){
            var tex=new Texture2D(2,256,TextureFormat.RGBA32,false,true){
                name="104 continuous optical depth",wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Bilinear,hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[512];
            for(int j=0;j<256;j++){
                float a=j/255f,k=.86f+.14f*a;
                pixels[2*j]=pixels[2*j+1]=new Color(k,k,k,a);
            }
            tex.SetPixels32(pixels);tex.Apply(false,true);return tex;
        }
        readonly ComputeBuffer hitCount=new ComputeBuffer(1,4),hits=new ComputeBuffer(256,16);
        readonly Vector4[] results=new Vector4[256];
        readonly uint[] counter=new uint[1];
        public bool Probe(Ray ray,out Vector4 hit){
            hit=Vector4.zero;hit.x=float.PositiveInfinity;
            counter[0]=0;hitCount.SetData(counter);
            int k=cs.FindKernel("Probe");
            cs.SetVector("RayStart",ray.origin);cs.SetVector("RayDir",ray.direction);
            cs.SetBuffer(k,"Beds",bed);cs.SetBuffer(k,"Corners",tri);
            cs.SetBuffer(k,"Hits",hits);cs.SetBuffer(k,"HitCount",hitCount);
            if(!renderer.enabled)return false;
            cs.SetBuffer(k,"Vertices",vertices);cs.SetBuffer(k,"RimPoints",rimPoints);cs.SetBuffer(k,"RimLinks",rimLinks);
            Run(k,nt+8*ne,256);hitCount.GetData(counter);
            if(counter[0]==0||counter[0]>results.Length)return false;
            hits.GetData(results,0,0,(int)counter[0]);
            for(int i=0;i<counter[0];i++)if(results[i].x<hit.x)hit=results[i];
            return true;
        }
        readonly GraphicsBuffer vertices,indices;
        readonly ComputeBuffer bed,tri,stock,depth,area,temp,columns;
        ComputeBuffer goal,working;
        int passes;
        public bool busy=>passes!=0;
        bool changed=true,lastExact;
        readonly int slip,advance,drum,rows;
        readonly ComputeBuffer rings;
        readonly int nv,nt,set,shape,faces;
        readonly int nr,ne,rimShape,rimFaces;
        readonly ComputeBuffer rimPoints,rimLinks;
        readonly MeshRenderer renderer;
        public readonly int donors;
        static ComputeBuffer Raw(BinaryReader r,int words){
            var raw=new ComputeBuffer(words,4,ComputeBufferType.Raw);
            var temp=new int[262144];var bytes=new byte[temp.Length*4];
            for(int at=0;at<words;){
                int n=Math.Min(words-at,temp.Length);
                for(int b=0;b<4*n;){
                    int more=r.Read(bytes,b,4*n-b);if(more==0)throw new EndOfStreamException();b+=more;
                }
                Buffer.BlockCopy(bytes,0,temp,0,n*4);
                raw.SetData(temp,0,at,n);at+=n;
            }
            return raw;
        }
        internal LiveSurface104(Inspection104 v,ComputeShader source,string path){
            using var r=new BinaryReader(File.OpenRead(path));
            if(r.ReadInt32()!=0x104004)throw new IOException("Wrong topology");
            nv=r.ReadInt32();nt=r.ReadInt32()/3;donors=r.ReadInt32();
            if(nv<=0||nt<=0||r.BaseStream.Length!=16L+40L*nv+12L*nt)throw new IOException("Incomplete topology");
            cs=Object.Instantiate(source);
            set=cs.FindKernel("Deposit");shape=cs.FindKernel("Shape");faces=cs.FindKernel("Faces");
            slip=cs.FindKernel("Slip");advance=cs.FindKernel("Advance");
            rimShape=cs.FindKernel("RimShape");rimFaces=cs.FindKernel("RimFaces");
            using(var side=new BinaryReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(path),"rim104.bin")))){
                if(side.ReadInt32()!=nv||side.ReadInt32()!=nt)throw new IOException("Boundary data belongs to another surface");
                nr=side.ReadInt32();ne=side.ReadInt32();
                if(nr<=0||ne<=0||side.BaseStream.Length!=16L+12L*nr+8L*ne||
                    nt+8L*ne>65535L*256)throw new IOException("Boundary size or DX11 dispatch limit");
                rimPoints=Raw(side,nr*3);rimLinks=Raw(side,ne*2);
            }
            cs.SetInt("TopVertices",nv);cs.SetInt("TopTriangles",nt);
            string layout=Path.Combine(Path.GetDirectoryName(path),"columns104.bin");
            #if UNITY_EDITOR
            if(!File.Exists(layout)&&nv==5143382)columns=new ComputeBuffer(10,4,ComputeBufferType.Raw);
            else
            #endif
            using(var c=new BinaryReader(File.OpenRead(layout))){
                if(c.BaseStream.Length==0||c.BaseStream.Length%40!=0)throw new InvalidDataException("104 column profile");
                columns=Raw(c,checked((int)(c.BaseStream.Length/4)));
            }
            foreach(var k in new[]{set,shape,rimShape})cs.SetBuffer(k,"Columns",columns);
            string courses=Path.Combine(Path.GetDirectoryName(path),"rings104.bin");
            if(File.Exists(courses)){
                using var file=new BinaryReader(File.OpenRead(courses));
                rows=checked((int)(file.BaseStream.Length/8));rings=Raw(file,rows*2);
                drum=cs.FindKernel("Drum");cs.SetBuffer(drum,"RingRows",rings);
            }
            bed=Raw(r,9*nv);tri=Raw(r,3*nt);area=Raw(r,nv);
            goal=new ComputeBuffer(nv,4);working=new ComputeBuffer(nv,4);temp=new ComputeBuffer(nv,4);
            depth=new ComputeBuffer(nv,4);stock=new ComputeBuffer(donors*24+V4Bridge104.Extra,4);
            mesh=new Mesh{name="104 · shared support surface",hideFlags=HideFlags.HideAndDontSave};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;mesh.indexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(nv+4*nr,new VertexAttributeDescriptor(VertexAttribute.Position),new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float16,2));
            mesh.SetIndexBufferParams((nt+8*ne)*3,IndexFormat.UInt32);
            var box=new Bounds(new Vector3(0,10,0),new Vector3(33,26,30));
            mesh.subMeshCount=1;
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,(nt+8*ne)*3){bounds=box,vertexCount=nv+4*nr},MeshUpdateFlags.DontValidateIndices|MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds=box;mesh.UploadMeshData(true);
            vertices=mesh.GetVertexBuffer(0);indices=mesh.GetIndexBuffer();
            if(mesh.GetVertexBufferStride(0)!=28)throw new InvalidOperationException("Wrong vertex layout");
            mat=new Material(v.lit){name="Wind-deposited snow",hideFlags=HideFlags.HideAndDontSave};
            mat.SetColor("_BaseColor",new Color(.875f,.926f,.967f));mat.SetFloat("_Smoothness",.27f);
            optical=Optics();mat.SetTexture("_BaseColorMap",optical);
            mat.SetFloat("_AlphaCutoffEnable",0);
            mat.SetFloat("_BlendMode",0);mat.SetFloat("_EnableBlendModePreserveSpecularLighting",0);
            mat.SetFloat("_TransparentSortPriority",-20);mat.SetFloat("_TransparentZWrite",1);
            HDMaterial.SetSurfaceType(mat,true);
            mat.renderQueue=2980;
            HDMaterial.ValidateMaterial(mat);
            v.snow.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=v.snow.gameObject.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
            renderer.enabled=false;
            Debug.Log($"104 shared mesh loaded: {nv} samples / {nt} triangles / {donors} reservoirs / {ne} rounded edges");
        }
        void Run(int kernel,int count,int threads=128){
            cs.SetInt("Count",count);cs.SetBuffer(kernel,"Depth",depth);
            cs.Dispatch(kernel,(count+threads-1)/threads,1,1);
        }
        public void Receive(float[] samples){changed=true;stock.SetData(samples,0,0,Math.Min(samples.Length,donors*24+V4Bridge104.Extra));cs.SetInt("Offset",samples.Length<donors*24?0:donors*12);}
        public bool exact;
        public void Draw(float amount,bool visible,bool immediate=true){
            cs.SetInt("Exact",exact?1:0);
            bool rebuild=changed||exact!=lastExact;
            if(rebuild){
                changed=false;lastExact=exact;cs.SetInt("Count",nv);
                passes=visible&&!exact?12:0;
                cs.SetBuffer(set,"Beds",bed);cs.SetBuffer(set,"Stock",stock);cs.SetBuffer(set,"Depth",passes>0?working:goal);
                cs.Dispatch(set,(nv+127)/128,1,1);
                if(passes>0&&rows>0){
                    cs.SetBuffer(drum,"Beds",bed);cs.SetBuffer(drum,"Areas",area);
                    cs.SetBuffer(drum,"Depth",working);cs.Dispatch(drum,rows,1,1);
                }
            }
            if(passes>0){
                // Only publish a fully relaxed sheet. Spread the memory traffic
                // over render frames while airborne motion continues independently.
                cs.SetInt("Count",nv);cs.SetBuffer(slip,"Beds",bed);cs.SetBuffer(slip,"Areas",area);
                for(int j=0;j<(immediate?12:2)&&passes>0;j++,passes--){
                    cs.SetBuffer(slip,"InputDepth",passes%2==0?working:temp);
                    cs.SetBuffer(slip,"Next",passes%2==0?temp:working);
                    cs.Dispatch(slip,(nv+127)/128,1,1);
                }
                if(passes>0)return;
                var old=goal;goal=working;working=old;rebuild=true;
            }
            cs.SetFloat("Ease",amount);cs.SetBuffer(advance,"InputDepth",goal);Run(advance,nv);
            if(visible){
                cs.SetBuffer(shape,"Beds",bed);cs.SetBuffer(shape,"Vertices",vertices);Run(shape,nv);
                cs.SetBuffer(rimShape,"RimPoints",rimPoints);cs.SetBuffer(rimShape,"Beds",bed);
                cs.SetBuffer(rimShape,"Vertices",vertices);Run(rimShape,nr);
                if(rebuild||amount>=1){
                    cs.SetBuffer(faces,"Corners",tri);cs.SetBuffer(faces,"Indices",indices);Run(faces,nt,256);
                    cs.SetBuffer(rimFaces,"RimPoints",rimPoints);cs.SetBuffer(rimFaces,"RimLinks",rimLinks);
                    cs.SetBuffer(rimFaces,"Indices",indices);Run(rimFaces,ne);
                }
            }
            renderer.enabled=visible;
        }
        #if UNITY_EDITOR
        public void Dump(string path){
            // Capture the exact GPU buffer used by Shape/Faces. Do not resample
            // the roof coefficients or issue a second simulation step.
            var pixels=new float[65536];var bytes=new byte[pixels.Length*4];
            using var file=File.Create(path);
            for(int i=0;i<nv;i+=pixels.Length){
                int count=Math.Min(pixels.Length,nv-i);
                depth.GetData(pixels,0,i,count);Buffer.BlockCopy(pixels,0,bytes,0,count*4);
                file.Write(bytes,0,count*4);
            }
        }
#endif
        public void Dispose(){
            rings?.Release();columns.Release();rimPoints.Release();rimLinks.Release();hitCount.Release();hits.Release();working.Release();vertices.Dispose();indices.Dispose();bed.Release();tri.Release();area.Release();goal.Release();temp.Release();depth.Release();stock.Release();
            Object.Destroy(optical);Object.Destroy(mesh);Object.Destroy(mat);Object.Destroy(cs);
        }
    }
}