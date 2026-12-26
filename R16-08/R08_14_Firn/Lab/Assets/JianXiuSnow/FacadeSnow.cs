using System;
using System.IO;
using System.Security.Cryptography;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.Snow
{
    // World-space geometry with a per-receiver history of normal-equivalent retained volume/area.
    internal sealed class FacadeSnow : IDisposable
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct FacadeVertex { public Vector3 position,normal;public Vector4 surface; }
        struct Vector4IntBits { public uint x,y,z,w; }
        ComputeShader solver;
        Material snow, film;
        readonly int[] subsetFaces = new int[4];
        Mesh mesh;
        ComputeBuffer source, sky, aperture;
        GraphicsBuffer output;
        int step, reset, count, building, buildingFaces, fixtureFaces;
        bool fixtureVisible;
        Vector3[] centers, sizes;
        Color[] colors;
        Bounds[] solids;
        GameObject fixture;
        FacadeFlight flight;
        Material[] substrate;
        internal string InputDigest { get; private set; }

        public static FacadeSnow Load(string path, Material modelSnow,Lazy<byte[]> binding)
        {
            if(!File.Exists(path))return null;
            var result=new FacadeSnow();
            try{result.Read(path,modelSnow,binding);return result;}
            catch(Exception e){result.Dispose();Debug.LogWarning("Facade snow unavailable: "+e.Message);return null;}
        }
        static Vector3 Vec(BinaryReader r)=>new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
        // Bind a wind companion only to the exact facade receiver sequence it was baked on.
        static uint[] ReadWind(string facadePath, uint[] precipitation)
        {
            string path = facadePath + ".wind";
            if (!File.Exists(path)) return precipitation;
            try {
                using var r = new BinaryReader(File.OpenRead(path));
                int count = precipitation.Length;
                if (r.BaseStream.Length != 48L + 4L * count || r.ReadUInt32() != 0x5746584au)
                    throw new InvalidDataException("Invalid facade wind header");
                uint version = r.ReadUInt32();
                if ((version != 1u && version != 2u) || r.ReadUInt32() != 28u || r.ReadUInt32() != (uint)count)
                    throw new InvalidDataException("Invalid facade wind header");
                byte[] expected = r.ReadBytes(32);
                using var facade = File.OpenRead(facadePath);
                using var sha = SHA256.Create();
                byte[] actual = sha.ComputeHash(facade);
                for (int i = 0; i < actual.Length; i++)
                    if (actual[i] != expected[i]) throw new InvalidDataException("Facade wind receiver changed");
                uint mode = version == 2u ? 0xc0000000u : 0x80000000u;
                var packed = new uint[count];
                for (int i = 0; i < count; i++) {
                    uint horizontal = r.ReadUInt32();
                    if (horizontal >= (1u << 28)) throw new InvalidDataException("Invalid facade wind flags");
                    packed[i] = mode | (horizontal << 1) | (precipitation[i] & 1u);
                }
                return packed;
            } catch (Exception e) {
                Debug.LogWarning("Facade wind cache unavailable; using precipitation shelter: " + e.Message);
                return precipitation;
            }
        }
        void Read(string path,Material original,Lazy<byte[]> binding)
        {
            using var r=new BinaryReader(File.OpenRead(path));
            uint format=r.ReadUInt32();
            bool hasAperture=format==0x3246584au;
            if(!hasAperture && format!=0x3146584au)throw new InvalidDataException("Facade format");
            count=r.ReadInt32();int faces=r.ReadInt32();building=r.ReadInt32();buildingFaces=r.ReadInt32();
            int boxes=r.ReadInt32();fixtureFaces=faces-buildingFaces;
            if(count<0||faces<0||boxes<0||building<0||building>count||buildingFaces<0||fixtureFaces<0||
                r.BaseStream.Length!=56L+boxes*36L+(hasAperture?56L:40L)*count+12L*faces)
                throw new InvalidDataException("Facade counts");
            var hash=r.ReadBytes(32);InputDigest=BitConverter.ToString(hash).Replace("-","").ToLowerInvariant();
            if(binding!=null){var actual=binding.Value;for(int i=0;i<32;i++)if(actual[i]!=hash[i])throw new InvalidDataException("Facade file needs rebaking for this receiver");}
            centers=new Vector3[boxes];sizes=new Vector3[boxes];colors=new Color[boxes];solids=new Bounds[boxes];
            for(int i=0;i<boxes;i++){
                centers[i]=Vec(r);sizes[i]=Vec(r);var rgb=Vec(r);colors[i]=new Color(rgb.x,rgb.y,rgb.z).linear;
                solids[i]=new Bounds(centers[i],sizes[i]);
            }
            if(count==0)return;
            var attrs=new Vector4[2*count];var masks=new uint[count];
            var bounds=new Bounds();
            for(int i=0;i<count;i++){
                var p=Vec(r);var n=Vec(r);float rough=r.ReadSingle(),edge=r.ReadSingle();masks[i]=r.ReadUInt32();r.ReadInt32();
                float check=p.x+p.y+p.z+n.x+n.y+n.z+rough+edge;
                if(float.IsNaN(check)||float.IsInfinity(check)||rough<0||rough>1||
                    Mathf.Abs(n.sqrMagnitude-1)>.015f||edge<0)throw new InvalidDataException("Invalid facade sample");
                attrs[2*i]=new Vector4(p.x,p.y,p.z,rough);attrs[2*i+1]=new Vector4(n.x,n.y,n.z,edge);
                if(i==0)bounds=new Bounds(p,Vector3.zero);else bounds.Encapsulate(p);
            }
            bounds.Expand(1f);
            int[] triangles=new int[3*faces];
            for(int i=0;i<triangles.Length;i++){
                int v=r.ReadInt32();if(v<0||v>=count||(i<3*buildingFaces)!=(v<building))throw new InvalidDataException("Invalid facade triangle");
                triangles[i]=v;
            }
            if(hasAperture){
                var words=new Vector4IntBits[count];
                for(int j=0;j<count;j++)words[j]=new Vector4IntBits{
                    x=r.ReadUInt32(), y=r.ReadUInt32(), z=r.ReadUInt32(), w=r.ReadUInt32()};
                aperture=new ComputeBuffer(count,16);
                aperture.SetData(words);
                masks=ReadWind(path,masks);
            }
            if(buildingFaces>0)flight=new FacadeFlight(attrs,building,triangles,buildingFaces);
            solver=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/FacadeFilm"));
            snow=new Material(original);snow.SetFloat("_WorldStream",0f);
            var optical=Resources.Load<Shader>("ContinuousSnow/PorousSnowFilm");
            if(!optical)throw new InvalidDataException("Missing transparent facade film shader");
            film=new Material(optical);
            film.SetTexture("_Grains",snow.GetTexture("_Grains"));
            foreach(string key in new[]{"_UseState","_WorldStream","_Packed","_Crust","_Ice"})
                film.SetFloat(key,snow.GetFloat(key));
            film.renderQueue=(int)RenderQueue.Transparent;
            film.SetFloat("_FacadeFilm",1f);
            source=new ComputeBuffer(count,16);
            sky=new ComputeBuffer(count,4);sky.SetData(masks);
            mesh=new Mesh{name="Weathered facade surfaces",indexFormat=IndexFormat.UInt32};
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            mesh.SetVertexBufferParams(count,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,4));
            if(mesh.GetVertexBufferStride(0)!=40 || mesh.GetVertexAttributeOffset(VertexAttribute.Color)!=24)
                throw new InvalidDataException("FacadeFilm vertex layout");
            // The output already holds a normal, roughness and retained depth
            // in float32. Only the rest position and edge clearance are external.
            const int pageSize=4096;
            var page=new FacadeVertex[Math.Min(pageSize,count)];
            var rest=new Vector4[page.Length];
            for(int start=0;start<count;start+=pageSize){
                int size=Math.Min(page.Length,count-start);
                for(int j=0;j<size;j++){
                    int row=2*(start+j);
                    Vector4 p=attrs[row],n=attrs[row+1];
                    rest[j]=new Vector4(p.x,p.y,p.z,n.w);
                    page[j]=new FacadeVertex{position=p,normal=n,surface=new Vector4(0,p.w,0,0)};
                }
                mesh.SetVertexBufferData(page,0,start,size,0,MeshUpdateFlags.DontRecalculateBounds);
                source.SetData(rest,0,start,size);
            }
            Debug.Log($"SNOW_FACADE_REUSE nodes={count} saved={count*20L}");
            Debug.Log($"SNOW_FACADE_STREAM vertices={count} stride=40 avoided={16L*count}");
            // Opaque load-bearing caps use the same snow shader as roofs. Adherent
            // films blend over the actual painted/sculpted surface in HDRP's forward pass.
            var sets=new List<int>[] {new List<int>(),new List<int>(),new List<int>(),new List<int>()};
            // Multiple static renderers can export the very same polygon. A
            // transparent film would brighten twice while the solid substrate
            // occupies a single depth. Weld at the 10 micrometre bake precision
            // and preserve oriented order, so true opposite faces stay separate.
            var pointIds=new Dictionary<(long,long,long),int>();
            var vertexIds=new int[count];
            var drawn=new HashSet<(int,int,int,int)>();
            int SharedVertex(int i){
                if(vertexIds[i]!=0)return vertexIds[i];
                Vector4 p=attrs[2*i];
                var key=((long)Math.Round((double)p.x*100000.0),
                         (long)Math.Round((double)p.y*100000.0),
                         (long)Math.Round((double)p.z*100000.0));
                if(!pointIds.TryGetValue(key,out int id)){
                    id=pointIds.Count+1;
                    pointIds.Add(key,id);
                }
                vertexIds[i]=id;
                return id;
            }
            for(int i=0;i<triangles.Length;i+=3){
                bool wall=Mathf.Abs(attrs[2*triangles[i]+1].y)<.7f;
                int group=(i<3*buildingFaces?0:2)+(wall?1:0);
                if(wall){
                    int a=SharedVertex(triangles[i]),b=SharedVertex(triangles[i+1]),c=SharedVertex(triangles[i+2]);
                    if(a==b||b==c||a==c)continue;
                    var key=a<=b&&a<=c?(group,a,b,c):b<=c?(group,b,c,a):(group,c,a,b);
                    if(!drawn.Add(key))continue;
                }
                var set=sets[group];
                set.Add(triangles[i]);set.Add(triangles[i+1]);set.Add(triangles[i+2]);
            }
            mesh.subMeshCount=sets.Length;
            for(int i=0;i<sets.Length;i++){
                mesh.SetIndices(sets[i],MeshTopology.Triangles,i,false);
                subsetFaces[i]=sets[i].Count/3;
            }
            mesh.bounds=bounds;mesh.UploadMeshData(true);output=mesh.GetVertexBuffer(0);
            reset=solver.FindKernel("Reset");step=solver.FindKernel(hasAperture?"StepAngular":"Step");
            if(hasAperture)solver.SetBuffer(step,"Aperture",aperture);
            foreach(int k in new[]{reset,step}){
                solver.SetBuffer(k,"Source",source);solver.SetBuffer(k,"Output",output);
            }
            solver.SetBuffer(step,"Sky",sky);Reset();
        }
        void Run(int kernel,int first,int end){
            if(!solver)return;
            // D3D11 supports at most 65535 threadgroups per dispatch.
            const int batch=128*65535;
            for(int at=first;at<end;){
                int next=at+Math.Min(end-at,batch);
                solver.SetInt("Count",next);solver.SetInt("StartNode",at);
                solver.Dispatch(kernel,(next-at+127)/128,1,1);at=next;
            }
        }
        public void Reset()=>Run(reset,0,count);
        public void Tick(float incident,Vector2 drift,float dt,float settlingSpeed){
            if(!solver)return;
            solver.SetFloat("Incident",incident);solver.SetFloat("Seconds",dt);
            solver.SetFloat("SettlingSpeed",settlingSpeed);
            solver.SetFloat("DriftX",drift.x);solver.SetFloat("DriftZ",drift.y);
            Run(step,0,fixtureVisible?count:building);
        }
        public void Submit(){
            if(!mesh)return;
            var rp=new RenderParams(snow){shadowCastingMode=ShadowCastingMode.On,receiveShadows=true,worldBounds=mesh.bounds,
                motionVectorMode=MotionVectorGenerationMode.Camera};
            var filmDraw=new RenderParams(film){shadowCastingMode=ShadowCastingMode.Off,
                receiveShadows=true,worldBounds=mesh.bounds,motionVectorMode=MotionVectorGenerationMode.Camera};
            for(int i=0;i<(fixtureVisible?4:2);i++)
                if(subsetFaces[i]>0)Graphics.RenderMesh((i&1)==0?rp:filmDraw,mesh,i,Matrix4x4.identity);
        }
        public void ShowFixture(bool show)
        {
            if(show==fixtureVisible||centers.Length==0)return;
            if(show&&!fixture){
                fixture=new GameObject("宫墙灰泥与挑檐 · 实尺寸对照"){hideFlags=HideFlags.DontSave};
                var lit=Shader.Find("HDRP/Lit");
                substrate=new Material[solids.Length];
                for(int i=0;i<solids.Length;i++){
                    var piece=GameObject.CreatePrimitive(PrimitiveType.Cube);
                    piece.transform.SetParent(fixture.transform,false);
                    piece.transform.position=centers[i];piece.transform.localScale=sizes[i];
                    var mat=new Material(lit);mat.SetColor("_BaseColor",colors[i]);mat.SetFloat("_Smoothness",.24f);
                    substrate[i]=mat;piece.GetComponent<MeshRenderer>().sharedMaterial=mat;
                    var collider=piece.GetComponent<Collider>();collider.enabled=false;Object.Destroy(collider);
                }
            }
            fixtureVisible=show;fixture.SetActive(show);
            if(show)Run(reset,building,count);
        }
        public bool Crossed(Vector3 from,Vector3 to){
            if(flight!=null&&flight.Crossed(from,to))return true;
            if(!fixtureVisible)return false;
            var move=to-from;float distance=move.magnitude;
            if(distance<1e-8f)return false;
            var ray=new Ray(from,move/distance);
            foreach(var bounds in solids)if(bounds.IntersectRay(ray,out float enter)&&enter<=distance)return true;
            return false;
        }
        public void Dispose(){
            output?.Dispose();aperture?.Dispose();sky?.Dispose();source?.Dispose();
            if(mesh)Object.Destroy(mesh);if(solver)Object.Destroy(solver);if(snow)Object.Destroy(snow);if(film)Object.Destroy(film);
            if(fixture)Object.Destroy(fixture);if(substrate!=null)foreach(var m in substrate)if(m)Object.Destroy(m);
        }
    }
}
