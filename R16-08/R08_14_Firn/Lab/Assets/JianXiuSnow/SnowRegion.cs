using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using TianJian.Blizzard;

namespace JianXiu.Snow
{
    // Runtime adapter for level box faces and upright circular shafts in any static region.
    public sealed class SnowRegion : MonoBehaviour
    {
        public BoxCollider[] blocks=Array.Empty<BoxCollider>();
        public MeshFilter[] shafts=Array.Empty<MeshFilter>();
        [Tooltip("Stable variation of shaft surface adhesion in local coordinates.")]
        public int shaftSurfaceSeed;
        public WeatherManager weather;
        [Tooltip("Optional file relative to StreamingAssets, baked in world coordinates.")]
        public string receiverFile;
        [Tooltip("Optional stationary facade receiver data relative to StreamingAssets. Empty uses the main receiver companion if present.")]
        public string facadeFile;
        FacadeSnow facade;
        MeshCatchment catchment;
        internal SnowMPM Material=>catchment?.Material;
        internal ComputeBuffer BetweenWeatherSteps=>catchment?.BetweenWeatherSteps;
        internal ComputeBuffer SurveyRoles=>catchment?.SurveyRoles;
        ColumnFlight columnFlight;
        public void ShowPalaceWall(bool show)=>facade?.ShowFixture(show);
        public bool HasFacadeSnow=>facade!=null;
        public bool CrossedRoof(Vector3 point,float distance)=>CrossedRoof(point+Vector3.up*distance,point);
        internal bool CrossedRoof(Vector3 before,Vector3 after){
            return (columnFlight!=null && columnFlight.Crossed(before.x,before.y,before.z,after.x,after.y,after.z))
                || (facade!=null && facade.Crossed(before,after))
                || (catchment!=null && catchment.Crossed(before,after));
        }
        internal float FlightFloor=>catchment!=null?catchment.FlightFloor:transform.position.y;
        [Range(.015f,.12f)] public float stockSpacing=.04f;
        [Range(.004f,.04f)] public float meshSpacing=.009f;
        [Min(0)] public float bridgeMetres=.006f;
        // Wind and gravity are independent. Drift is the horizontal displacement
        // per metre of fall at the representative settling speed of this weather.
        public const float DefaultSettlingSpeed=(float)ColumnWind.DefaultSettlingSpeed;
        [Min(.1f)] public float settlingSpeed=DefaultSettlingSpeed;
        public float ReferenceSettlingSpeed=>Mathf.Max(.1f,settlingSpeed);
        public Vector2 drift;
        public float metresPerSecond=.002f;
        public bool paused;
#if UNITY_EDITOR
        [System.NonSerialized] public bool SerialDiagnostic14;
#endif
        public SnowDomain Domain{get;private set;}
        readonly List<Skin> surfaces=new List<Skin>();
        Material snow,contactFilm;
        Texture2D grains;
        ComputeShader compute;
        float elapsed;
        const float Tick=.1f;
        public float PublishedBlend=>Mathf.Clamp01(elapsed/Tick);
        public int Triangles{get;private set;}
        public bool Visible{get;private set;}=true;
        // All skins in one region use the same wind. Set it on this
        // region's two private materials after world-stream copies exist.
        float PublishSkinWind14(){
            float speed=drift.magnitude;
            float crust=Mathf.Clamp01(speed*.57f);
            snow.SetFloat("_SkinWind14",crust);
            if(contactFilm)contactFilm.SetFloat("_SkinWind14",crust);
            return speed;
        }
        public void Show(bool visible){
            bool reveal=visible&&!Visible;
            Visible=visible;if(catchment!=null)catchment.Display=visible;
            foreach(var s in surfaces)s.SetVisible(visible);
            if(reveal&&Domain!=null){
                // Simulation and stock uploads continue while hidden. Present
                // the published state even when Update is currently paused.
                float blend=Mathf.Clamp01(elapsed/Tick);
                catchment?.Draw(blend);
                float wind=PublishSkinWind14();
                foreach(var s in surfaces)s.Draw(blend,wind);
            }
        }
        static Solid Shape(Transform t,Vector3 center,Vector3 dimensions,bool round){
            Vector3 v=t.TransformPoint(center);
            Vector3 b=Vector3.Scale(dimensions,t.lossyScale);
            if(Vector3.Dot(t.up,Vector3.up)<.99999f||b.x<=0||b.z<=0||b.y<=0||(round&&Mathf.Abs(b.x-b.z)>.0005))
                throw new ArgumentException("SnowRegion requires upright boxes or circular shafts: "+t.name);
            var corner=v-t.right*b.x*.5f-t.forward*b.z*.5f;
            return new Solid(corner.x,corner.z,b.x,b.z,v.y-b.y*.5,v.y+b.y*.5,Math.Atan2(t.right.z,t.right.x),round);
        }
        // Locate the planar top inside the box on a bevelled display mesh.
        // Restrict to centred rectangular tops, leave other shapes to their own adapters.
        static Solid Bearing(BoxCollider c){
            var b=Shape(c.transform,c.center,c.size,false);
            var mf=c.GetComponent<MeshFilter>();
            if(!mf||!mf.sharedMesh||!mf.sharedMesh.isReadable)return b;
            var half=c.size*.5f;
            Vector2 lo=new Vector2(float.PositiveInfinity,float.PositiveInfinity),hi=-lo;
            int n=0;
            foreach(var vertex in mf.sharedMesh.vertices){
                Vector3 p=vertex-c.center;
                if(Mathf.Abs(p.y-half.y)*c.transform.lossyScale.y>.0001f)continue;
                var xz=new Vector2(p.x,p.z);
                lo=Vector2.Min(lo,xz);hi=Vector2.Max(hi,xz);n++;
            }
            if(n<4||lo.x>0||lo.y>0||hi.x<0||hi.y<0)return b;
            b.SeatU=Math.Min(.2*b.W,Math.Max(0,half.x-Math.Min(-lo.x,hi.x))*c.transform.lossyScale.x);
            b.SeatV=Math.Min(.2*b.D,Math.Max(0,half.z-Math.Min(-lo.y,hi.y))*c.transform.lossyScale.z);
            return b;
        }
        void OnEnable(){
            var geom=new List<Solid>();
            ShaftContact[] shaftContacts=null;
            foreach(var c in blocks)if(c&&c.enabled)geom.Add(Bearing(c));
            foreach(var c in shafts)if(c&&c.sharedMesh)geom.Add(Shape(c.transform,c.sharedMesh.bounds.center,c.sharedMesh.bounds.size,true));

            snow=new Material(Resources.Load<Shader>("ContinuousSnow/Snowpack")){name="Snowpack · ice grains"};
            grains=new Texture2D(512,512,TextureFormat.RGBA32,true,true){anisoLevel=8,filterMode=FilterMode.Trilinear};
            grains.SetPixelData(Resources.Load<TextAsset>("TJSnowV3/sintered-grains").bytes,0);
            grains.Apply(true,true);snow.SetTexture("_Grains",grains);
            snow.SetFloat("_UseState",1);
            compute=Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/Skin"));
            if(!string.IsNullOrEmpty(receiverFile)){
                if(transform.localToWorldMatrix!=Matrix4x4.identity)throw new ArgumentException("Baked snow receivers use world metres");
                var file=System.IO.Path.Combine(System.IO.Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets"),receiverFile);
                var gallery=UnityEngine.Object.FindFirstObjectByType<GalleryWeather>(FindObjectsInactive.Include);
                if(gallery!=null && gallery.region==this && System.IO.File.Exists(file+".fabric")){
                    if(!gallery.source||!gallery.source.abbGeometry)throw new System.IO.InvalidDataException("Missing gallery mesh");
                    using var sha=System.Security.Cryptography.SHA256.Create();
                    using var packed=new JianXiu.Snow104.Abb104.PackedMeshStream(gallery.source.abbGeometry);
                    byte[] sourceHash=sha.ComputeHash(packed);
                    foreach(var suffix in new[]{".fabric.steps",".joints09",".cone"}){
                        using var stream=System.IO.File.OpenRead(file+suffix);
                        stream.Position=suffix==".cone"?40:48;
                        foreach(byte b in sourceHash)if(stream.ReadByte()!=b)
                            throw new System.IO.InvalidDataException("Stale support graph "+suffix+" — rebake fabric.py");
                    }
                    Debug.Log("SNOW_GRAPH source verified");
                }
                catchment=new MeshCatchment(System.IO.Path.Combine(System.IO.Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets"),receiverFile),snow,transform,null,geom.ToArray());
                geom.AddRange(catchment.Bodies);
                try{
                    string contactPath=System.IO.Path.Combine(System.IO.Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets"),receiverFile)+".shaft-contact";
                    shaftContacts=ShaftContact.Read(contactPath,catchment.Bodies,catchment.InputDigest);
                }catch(Exception e) when(e is System.IO.IOException || e is System.IO.InvalidDataException || e is OverflowException || e is UnauthorizedAccessException){
                    Debug.LogWarning("Shaft contact unavailable; using analytic shaft surface: "+e.Message);
                }
            }
            string facadePath=string.IsNullOrWhiteSpace(facadeFile)
                ?(string.IsNullOrWhiteSpace(receiverFile)?null:receiverFile+".facade"):facadeFile;
            if(facadePath!=null){
                facade=FacadeSnow.Load(System.IO.Path.Combine(System.IO.Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets"),facadePath),snow,
                    string.IsNullOrWhiteSpace(facadeFile)?catchment?.InputDigest:null);
            }
            var geometry=geom.ToArray();
            columnFlight=new ColumnFlight(geometry,geometry.Length-(catchment?.Bodies.Length??0),shaftContacts);
            Domain=new SnowDomain(geometry,stockSpacing,bridgeMetres,shaftSurfaceSeed);
            catchment?.Bind(Domain);
            if(catchment!=null&&blocks.Length==0&&shafts.Length==0){
                staging=new SnowDomain(geometry,stockSpacing,bridgeMetres,shaftSurfaceSeed);
                catchment.Bind(staging);
            }
            Triangles=(catchment?.Triangles??0)+(catchment?.FineTriangles??0);
            contactFilm=PowderContactMaterial.Create(snow,true);
            // Climate capture still advances and publishes every sheet. Only
            // the front/back graphics streams and their tile renderers are absent.
            if(!MeshCatchment.ClimateOnly)foreach(var f in Domain.Sheets){
                if(catchment!=null&&f.Bed.Round&&Array.IndexOf(catchment.Bodies,f.Bed)>=0&&(!f.Mantle||!catchment.Exposed(f)))continue;
                var contact=f.Mantle && f.Catchment!=null && shaftContacts!=null?shaftContacts[f.Column]:null;
                var skin=new Skin(f,meshSpacing,snow,contactFilm,compute,transform,contact);
                if(staging!=null)skin.BindStage(staging.Sheets[Array.IndexOf(Domain.Sheets,f)]);
                surfaces.Add(skin);Triangles+=skin.tris;
            }
            publishedReset=null;
            Show(Visible);
            Sync();
        }
        SnowDomain staging;
        // One in-flight step per domain. Keep the CPU job separate from the
        // four tracer lanes so a ThreadPool join cannot steal the whole solve.
        sealed class AdvanceWorker : IDisposable {
            readonly AutoResetEvent work=new(false);
            readonly ManualResetEventSlim ready=new(false,0);
            readonly Thread thread;
            readonly SnowRegion region;
            Vector2 v;
            float amount,fall;
            Exception error;
            bool stop;
            internal double Milliseconds;
            public AdvanceWorker(SnowRegion r){
                region=r;
                thread=new Thread(Loop){IsBackground=true,Name="JX · snow column step"};
                thread.Start();
            }
            public void Start(Vector2 wind,float velocity,float input){
                v=wind;fall=velocity;amount=input;
                ready.Reset();work.Set();
            }
            public bool IsCompleted=>ready.IsSet;
            public void Join(){
                ready.Wait();
                if(error!=null)throw new InvalidOperationException("Snow column solve",error);
            }
            void Loop(){
                var timer=new System.Diagnostics.Stopwatch();
                while(true){
                    work.WaitOne();if(stop)return;
                    timer.Restart();
                    try{
                        region.staging.Step(amount,v.x,v.y,Tick,fall);
                        region.catchment.Prepare(region.staging.Wind);
                        foreach(var skin in region.surfaces)skin.PrepareUpload();
                    }catch(Exception e){error=e;}
                    Milliseconds=timer.Elapsed.TotalMilliseconds;
                    ready.Set();
                }
            }
            public void Dispose(){
                stop=true;work.Set();thread.Join();work.Dispose();ready.Dispose();
            }
        }
        AdvanceWorker pending,worker;
        public double SolveCost=>worker?.Milliseconds??0;
        float queuedAmount;
        void SolveNext(){
            if(staging==null||pending!=null)return;
            var v=drift;float fall=ReferenceSettlingSpeed;queuedAmount=metresPerSecond*Tick;
            worker??=new AdvanceWorker(this);pending=worker;
            worker.Start(v,fall,queuedAmount);
        }
        void JoinStep(){pending?.Join();pending=null;}
        ulong? publishedReset;
        public event System.Action SnowCleared;
        public event System.Action<float,Vector2,float> WeatherPublished;
        public void Sync(){
            if(publishedReset!=Domain.ResetVersion){
                JoinStep();
                staging?.Reset();catchment?.Reset();facade?.Reset();
                elapsed=0;publishedReset=Domain.ResetVersion;
                SnowCleared?.Invoke();
            }else{
                // The staged tick may already have consumed its rainfall. Await its
                // uploads but keep it queued until Update publishes that exact tick.
                pending?.Join();
            }
            float publishedWind=PublishSkinWind14();
            foreach(var s in surfaces){s.Upload(true);s.Draw(1,publishedWind);}
        }
        // Opt-in only for a single camera with a single shadow-casting directional light.
        internal string PhotoStatus=>catchment?.PhotoStatus??"未载入雪床";
        internal bool PhotoEnabled=>catchment?.PhotoEnabled??false;
#if UNITY_EDITOR
        public int StaggeredSnowFrames=>catchment?.StaggeredFrames??0;
#endif
        internal bool HasBreezeSky=>catchment?.HasBreezeSky??false;
        internal void ToggleCloseup()=>catchment?.TogglePhoto(elapsed/Tick);
        internal void SetInspectionView(Camera eye,Light sun)=>catchment?.SetInspectionView(eye,sun);
        internal int Apron(float x,float z)=>catchment?.Apron(x,z)??-1;
        internal ComputeBuffer DisplayStock=>catchment?.Published;
        internal double StepMs,WindMs,FormMs;
        public double MainMs,TreeMs,SkinMs;
        internal void ProbeForm(){if(catchment!=null){catchment.Display=false;catchment.Draw(elapsed/Tick);}}
        void Update(){
            StepMs=WindMs=FormMs=MainMs=TreeMs=SkinMs=0;
            catchment?.UpdateView(PublishedBlend,paused||Domain==null);
            if(paused||Domain==null)return;
            if(weather&&weather.Profile){
                var profile=weather.Profile;
                var velocity=weather.WindAt(transform.position);
                // Horizontal transport is the measured wind divided by the settling velocity.
                drift=new Vector2(velocity.x,velocity.z)/ReferenceSettlingSpeed;
                metresPerSecond=profile.snowfall*profile.intensity*profile.thickness/Mathf.Max(1,profile.accumulationSeconds);
            }
            SolveNext();elapsed+=Time.deltaTime;
            // A jump already requests a full visibility, atlas and surface
            // refresh. Keep the next step queued for a single presentation.
            bool live=Time.captureDeltaTime==0 && staging!=null;
            bool protectCut=live&&catchment.CutFrame&&elapsed<Tick*1.65f;
            bool allowSlice=true;
#if UNITY_EDITOR
                allowSlice=!SerialDiagnostic14;
#endif
                if(allowSlice&&!protectCut&&elapsed<Tick&&pending!=null&&pending.IsCompleted)
                catchment.AdvanceSlice(staging.Wind,queuedAmount,(float)staging.IncidentDepth,false);
            // In live play a late CPU step must not force a chain of blocking
            // waits. Keep the time debt and original queued flux. Fixed-clock
            // comparison and inventory captures still publish synchronously.
            while(!protectCut&&elapsed>=Tick){
                if(live&&pending!=null){
                    if(!pending.IsCompleted)break;
                    // If the column solver completed just on the deadline,
                    // start the transport pass here and publish next frame.
                    // Beyond half a step of debt catch up without extra delay.
                    if(allowSlice&&catchment.SlicePending && elapsed<Tick*1.5f){
                        catchment.AdvanceSlice(staging.Wind,queuedAmount,(float)staging.IncidentDepth,false);
                        break;
                    }
                }
                double tic=Time.realtimeSinceStartupAsDouble;
                float amount=metresPerSecond*Tick;
                if(staging!=null){
                    JoinStep();Domain.PublishFrom(staging,Tick);amount=queuedAmount;
                }else{
                    Domain.Step(amount,drift.x,drift.y,Tick,ReferenceSettlingSpeed);catchment?.Prepare(Domain.Wind);
                }
                StepMs+=(Time.realtimeSinceStartupAsDouble-tic)*1000;tic=Time.realtimeSinceStartupAsDouble; catchment?.Tick(Domain.Wind,amount,(float)Domain.IncidentDepth);
                facade?.Tick(amount,new Vector2((float)Domain.Wind.X,(float)Domain.Wind.Z),Tick,(float)Domain.Wind.SettlingSpeed);
                double main=Time.realtimeSinceStartupAsDouble;
                MainMs+=(main-tic)*1000;
                WeatherPublished?.Invoke(amount,new Vector2((float)Domain.Wind.X,(float)Domain.Wind.Z)*(float)Domain.Wind.SettlingSpeed,Tick);
                // WeatherPublished includes the forest's substeps and its final
                // receiver credits. Relax those before publication and staging.
                catchment?.SettleImpacts();
                double tree=Time.realtimeSinceStartupAsDouble;
                TreeMs+=(tree-main)*1000;
                foreach(var s in surfaces)s.Upload(false);
                SkinMs+=(Time.realtimeSinceStartupAsDouble-tree)*1000;
                SolveNext();
                WindMs+=(Time.realtimeSinceStartupAsDouble-tic)*1000;elapsed-=Tick;
                if(live)break;
            }
            double mark=Time.realtimeSinceStartupAsDouble;
            if(Visible){
                catchment?.Draw(PublishedBlend,live&&metresPerSecond<.00005f);
                // In the panorama the building already displays published
                // stocks. Match its columns to the same stepping policy.
                float phase=live && catchment.DistantView ? 1f : PublishedBlend;
                float wind=PublishSkinWind14();
                foreach(var s in surfaces)s.Draw(phase,wind);
            }
            FormMs=(Time.realtimeSinceStartupAsDouble-mark)*1000;
        }
        // Horizontal air travel per metre of fall. Weather, tracers and debug view
        // all use the same phase as the conservative transport tick.
        public Vector2 LocalDrift(Vector3 position){
            if(Domain==null)return drift;
            Domain.Wind.Sample(position.x,position.y,position.z,out double u,out double v);
            return new Vector2((float)u,(float)v);
        }
        void LateUpdate(){
            if(!Visible)return;
            catchment?.Submit();facade?.Submit();
            foreach(var surface in surfaces)surface.Submit();
        }
        void OnDisable(){
            try{JoinStep();}finally{worker?.Dispose();worker=null;pending=null;}
            staging=null;columnFlight=null;catchment?.Dispose();catchment=null;facade?.Dispose();facade=null;
            foreach(var s in surfaces)s.Dispose();
            surfaces.Clear();if(contactFilm)Destroy(contactFilm);Destroy(snow);Destroy(grains);Destroy(compute);Domain=null;
        }
#if UNITY_EDITOR
        [ContextMenu("验证积雪隐藏与同步")]
        public void VerifyPresentationSync(){
            if(!Application.isPlaying||!isActiveAndEnabled||Domain==null)
                throw new InvalidOperationException("请先在播放模式中启用积雪区域。");
            if(staging!=null&&pending==null)SolveNext();
            bool wasVisible=Visible;
            var queued=pending;
            double depth=Domain.IncidentDepth;
            float savedTime=elapsed;
            try{
                Show(false);Sync();Sync();
                foreach(var skin in surfaces)if(skin.renderer.enabled)
                    throw new InvalidOperationException("隐藏的积雪表面在同步时重新显示。");
                if(pending!=queued||Domain.IncidentDepth!=depth||elapsed!=savedTime)
                    throw new InvalidOperationException("同步丢失了已计算的天气步进，或改变了累计输入。");
            }finally{Show(wasVisible);}
            Debug.Log("积雪同步检查通过。连续同步两次，保留待发布步进和累计输入，隐藏状态正确。",this);
        }
        public int WriteFormedPrisms(string path,Bounds selected){
            if(!isActiveAndEnabled||Domain==null||catchment==null||!Visible)
                throw new InvalidOperationException("所选积雪区域尚未就绪或已隐藏。请先打开实时近景。");
            return catchment.WriteFormedPrisms(path,selected);
        }
        public void EnableMassAudit(bool enabled=true)=>catchment?.EnableMassAudit(enabled);
        public void AuditMesh(string path)=>catchment?.Audit(path);
        public double CpuStep=>StepMs;
        public double CpuWind=>WindMs;
        public double CpuForm=>FormMs;
        public void SampleStock(string path)=>catchment.SampleStock(path);
        public void InspectProfile(string path)=>catchment.InspectProfile(path);
        public void InspectReturns(string folder)=>catchment.InspectReturns(folder);
        public void ReviewLayers(int mask){
            catchment.ReviewMask=mask;
            foreach(var s in surfaces)s.SetVisible((mask&8)!=0);
        }
        public void Inspect(string path){
            using(var csv=new System.IO.StreamWriter(path)){
                csv.WriteLine("type,centerX_or_bedY,angle_or_i,radial_mm_or_j,gpu_y_mm,stock_y_mm_or_gap_mm");
                foreach(var s in surfaces)s.Inspect(this,csv);
            }
        }
        public void Audit(string path){
            using(var csv=new System.IO.StreamWriter(path)){
                csv.WriteLine("u_m,v_m,bed_a_m,bed_b_m,vertex_a_m,vertex_b_m,abs_delta_mm,buried");
                foreach(var s in surfaces)s.Audit(csv);
            }
        }
#endif
        sealed class Skin:IDisposable
        {
            readonly SnowSheet f;
            readonly Mesh mesh;
            readonly ComputeShader cs;
            readonly GraphicsBuffer vertex;
            readonly ComputeBuffer stock,sites;
            Vector4[] states,prepared;
            SnowSheet stage;
            bool preparedEmpty;
            readonly Material contact;
            readonly int[] count,samples;
            const int VertexFloats=8; // position, normal, edge and full-precision depth
            readonly int form,shade,kind;
            public readonly MeshRenderer renderer;
            public readonly int tris;
            readonly bool hasShaftContact;
            public Skin(SnowSheet field,float pitch,Material mat,Material film,ComputeShader compute,Transform parent,ShaftContact contact){
                f=field;cs=compute;this.contact=film;
                var bed=f.Bed;
                kind=f.Mantle?1:bed.Round?2:f.Unified?3:0;
                int nx=1+Math.Max(12,(int)Math.Ceiling(f.Width/pitch));
                int nz=1+Math.Max(12,(int)Math.Ceiling(f.Length/pitch));
                count=new[]{nx,nz};samples=new[]{f.Nx,f.Nz};
                var go=new GameObject(f.Mantle?"Wind adhesion":"Bearing layer");
                go.transform.SetParent(parent,false);
                go.transform.SetPositionAndRotation(new Vector3((float)bed.Px(bed.W*.5,bed.D*.5),(float)(f.Mantle?bed.Bottom:bed.Top),(float)bed.Pz(bed.W*.5,bed.D*.5)),
                    Quaternion.Euler(0,-(float)Math.Atan2(bed.S,bed.C)*Mathf.Rad2Deg,0));
                go.transform.localScale=new Vector3(1/parent.lossyScale.x,1/parent.lossyScale.y,1/parent.lossyScale.z);
                tiled=f.Mantle&&f.Catchment!=null;
                int span=tiled?Span:Math.Max(nx,nz);
                // Each strip addresses the same global grid through baseVertex.
                // Exclude the reserved 0xffff primitive restart index.
                bool local16=tiled && (long)Math.Min(nz-1,span)*nx+Math.Min(nx-1,span)<65535L;
                mesh=new Mesh{name="Continuous snow · "+nx+" × "+nz,indexFormat=local16?IndexFormat.UInt16:IndexFormat.UInt32};
                mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
                mesh.SetVertexBufferParams(nx*nz,new VertexAttributeDescriptor(VertexAttribute.Position),
                    new VertexAttributeDescriptor(VertexAttribute.Normal),
                    new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
                tris=(nx-1)*(nz-1)*2;
                tilesX=(nx-2)/span+1;tilesZ=(nz-2)/span+1;
                mesh.subMeshCount=tilesX*tilesZ;
                var faces=new int[Math.Min(nx-1,span)*Math.Min(nz-1,span)*6];
                for(int z=0;z<tilesZ;z++)for(int x=0;x<tilesX;x++){
                    int origin=local16?x*span+z*span*nx:0;
                    int n=0;
                    for(int j=z*span;j<Math.Min(nz-1,(z+1)*span);j++)
                    for(int i=x*span;i<Math.Min(nx-1,(x+1)*span);i++){
                        int a=i+j*nx-origin;
                        faces[n++]=a;faces[n++]=a+nx;faces[n++]=a+1;
                        faces[n++]=a+1;faces[n++]=a+nx;faces[n++]=a+nx+1;
                    }
                    int part=z*tilesX+x;
                    mesh.SetIndices(faces,0,n,MeshTopology.Triangles,part,false,origin);
                    if(local16 && (mesh.GetBaseVertex(part)!=origin||mesh.GetIndexCount(part)!=n))
                        throw new System.IO.InvalidDataException("Column index range");
                }
#if UNITY_EDITOR
                if(local16&&MeshCatchment.LiveHall)Debug.Log($"RELAY_INDEX16 nx={nx} nz={nz} tiles={tilesX*tilesZ} tris={tris} bytesSaved={6L*tris}");
#endif
                mesh.bounds=new Bounds(Vector3.up*(f.Mantle?(float)f.Length*.5f:1.5f),new Vector3((float)bed.W+.2f,f.Mantle?(float)f.Length+.1f:3.6f,(float)bed.D+.2f));
                mesh.UploadMeshData(true);
                
#if UNITY_EDITOR
                if(MeshCatchment.LiveHall)Debug.Log($"CONTOUR_SKIN vertices={mesh.vertexCount} stride={mesh.GetVertexBufferStride(0)} saved={8L*mesh.vertexCount}");
#endif
                if(mesh.GetVertexBufferStride(0)!=VertexFloats*sizeof(float))throw new InvalidOperationException("Snow vertex layout");
                vertex=mesh.GetVertexBuffer(0);
                states=new Vector4[f.H.Length];stock=new ComputeBuffer(states.Length,16,ComputeBufferType.Default,ComputeBufferMode.Dynamic);
                form=cs.FindKernel("Form");shade=cs.FindKernel("Shade");
                hasShaftContact=contact!=null;
                var contactGrid=contact?.BuildGrid(nx,nz);
                sites=new ComputeBuffer(contactGrid?.Length??(f.Unified?nx*nz:1),16);
                if(contactGrid!=null)sites.SetData(contactGrid);
                if(f.Unified){
                    // Bake in sheet coordinates. The same code works when the entire assembly turns.
                    var data=new Vector4[2*(f.Supports.Length-1)];
                    for(int i=1;i<f.Supports.Length;i++){
                        Solid b=f.Supports[i];
                        double x=b.Px(b.W*.5,b.D*.5),z=b.Pz(b.W*.5,b.D*.5);
                        data[2*i-2]=new Vector4((float)bed.U(x,z),(float)bed.V(x,z),(float)b.W*.5f,(float)b.D*.5f);
                        data[2*i-1]=new Vector4((float)(b.C*bed.C+b.S*bed.S),(float)(b.S*bed.C-b.C*bed.S),(float)(b.Top-bed.Top),0);
                    }
                    using(var rects=new ComputeBuffer(data.Length,16)){
                        int bake=cs.FindKernel("Bake");rects.SetData(data);
                        cs.SetInts("Count",count);cs.SetInt("RectCount",data.Length/2);
                        cs.SetVector("Size",new Vector4((float)f.Width,(float)f.Length,0,0));
                        cs.SetBuffer(bake,"Rects",rects);cs.SetBuffer(bake,"Sites",sites);
                        cs.Dispatch(bake,(nx+7)/8,(nz+7)/8,1);
                    }
                }
                go.AddComponent<MeshFilter>().sharedMesh=mesh;
                renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;
                renderer.shadowCastingMode=ShadowCastingMode.On;renderer.receiveShadows=true;
                renderer.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
                if(tiled)renderer.enabled=false;
                rp=new RenderParams(mat){shadowCastingMode=ShadowCastingMode.On,receiveShadows=true,
                    motionVectorMode=MotionVectorGenerationMode.ForceNoMotion};
            }
            const int Span=40;
            // Tile bounds include one extra vertex and the full quadratic sampling
            // stencil, including both sides of the periodic seam.
            List<int> live=new List<int>(),preparedLive=new List<int>();
            int tilesX,tilesZ;
            bool tiled;
            RenderParams rp;
            void SelectTiles(Vector4[] states,List<int> live,bool dry){
                live.Clear();
                if(dry)return;
                int nx=count[0]-1,nz=count[1]-1;
                // The contact grid may move a vertex by half a display cell onto a wood facet.
                int padX=hasShaftContact?(int)Math.Ceiling(.5*f.Nx/nx):0;
                int padZ=hasShaftContact?(int)Math.Ceiling(.5*f.Nz/nz):0;
                for(int z=0;z<tilesZ;z++)for(int x=0;x<tilesX;x++){
                    int x0=x*Span*f.Nx/nx-1-padX,x1=Math.Min(nx,(x+1)*Span)*f.Nx/nx+1+padX;
                    int z0=Math.Max(0,z*Span*f.Nz/nz-1-padZ),z1=Math.Min(f.Nz-1,Math.Min(nz,(z+1)*Span)*f.Nz/nz+1+padZ);
                    bool wet=false;
                    for(int j=z0;j<=z1&&!wet;j++)for(int i=x0;i<=x1;i++){
                        var h=states[j*f.Nx+(i+f.Nx)%f.Nx];
                        if(Math.Max(h.x,h.y)>=.000001f){wet=true;break;}
                    }
                    if(wet)live.Add(z*tilesX+x);
                }
            }
            public void Submit(){
                if(!shown||emptyStock)return;
                var matrix=renderer.localToWorldMatrix;
                rp.worldBounds=renderer.bounds;
                if(tiled)foreach(var i in live)Graphics.RenderMesh(rp,mesh,i,matrix);
                if(!contact)return;
                var film=rp;
                film.material=contact;film.shadowCastingMode=ShadowCastingMode.Off;
                if(tiled)foreach(var i in live)Graphics.RenderMesh(film,mesh,i,matrix);
                else Graphics.RenderMesh(film,mesh,0,matrix);
            }
            bool emptyStock, shown=true, fullyFormed;
            float formedWind;
            bool dry=>f.Mantle && emptyStock;
            public void SetVisible(bool show){
                shown=show;
                renderer.enabled=shown&&!tiled&&!dry;
            }
            public void BindStage(SnowSheet next){
                stage=next;prepared=new Vector4[states.Length];
            }
            // Only the worker writes the back page. GPU submission and the
            // published tile list stay on the Unity thread until JoinStep.
            public void PrepareUpload(){
                preparedEmpty=Fill(stage,states,prepared,false);
                if(tiled)SelectTiles(prepared,preparedLive,preparedEmpty);
            }
            static bool Fill(SnowSheet f,Vector4[] previous,Vector4[] states,bool snap){
                bool empty=true;
                for(int i=0;i<states.Length;i++){
                    var h=f.Active(i)?(float)f.H[i]:-1f;
                    states[i]=new Vector4(snap?h:previous[i].y,h,(float)(f.Floor[i]-f.Bed.Top),(float)f.Scour[i]);
                    if(h>0||states[i].x>0)empty=false;
                }
                return empty;
            }
            public void Upload(bool snap){
                fullyFormed=false;
                if(!snap&&stage!=null){
                    (prepared,states)=(states,prepared);
                    (preparedLive,live)=(live,preparedLive);
                    emptyStock=preparedEmpty;
                }else{
                    emptyStock=Fill(f,states,states,snap);
                    if(tiled)SelectTiles(states,live,dry);
                }
                if(!dry)stock.SetData(states);
            }
            public void Draw(float blend,float wind){
                renderer.enabled=shown&&!tiled&&!dry;if(dry)return;
                // Stock uploads, a wind change and any interpolated close
                // view invalidate reuse. Vertex and tile buffers stay alive.
                if(blend==1f && fullyFormed && wind==formedWind)return;
                fullyFormed=blend==1f;formedWind=wind;
                cs.SetInts("Count",count);cs.SetInts("Samples",samples);
                cs.SetVector("SeatInset",new Vector4((float)f.Bed.SeatU,(float)f.Bed.SeatV,0,0));
                cs.SetInt("ShaftContactEnabled",hasShaftContact?1:0);
                cs.SetInt("Kind",kind);cs.SetFloat("Height",(float)f.Bed.W*.5f);
                cs.SetVector("Size",new Vector4((float)f.Width,(float)f.Length,0,0));
                cs.SetFloat("Blend",blend);cs.SetFloat("Seed",f.Mantle?(float)f.SurfacePhase:(float)(f.Bed.Top*.76+f.Bed.X*.13));
                cs.SetFloat("Wind",Mathf.Clamp01(wind*.57f));cs.SetFloat("Packing",0);
                cs.SetBuffer(form,"Sites",sites);cs.SetBuffer(form,"Stocks",stock);cs.SetBuffer(form,"Vertex",vertex);
                cs.Dispatch(form,(count[0]+7)/8,(count[1]+7)/8,1);
                cs.SetBuffer(shade,"Vertex",vertex);
                cs.Dispatch(shade,(count[0]+7)/8,(count[1]+7)/8,1);
            }
#if UNITY_EDITOR
            public void Inspect(SnowRegion region,System.IO.StreamWriter csv){
                if(f.Mantle||f.Bed.Round)return;
                int nx=count[0],nz=count[1];
                var req=AsyncGPUReadback.Request(vertex);req.WaitForCompletion();
                if(req.hasError)throw new InvalidOperationException("Contact readback");
                var data=req.GetData<float>();
                var b=f.Bed;
                if(f.Unified){
                    foreach(var shaft in region.shafts){
                        Vector3 center=shaft.GetComponent<Renderer>().bounds.center;
                        float r=shaft.sharedMesh.bounds.extents.x*shaft.transform.lossyScale.x;
                        if(!b.Inside(center.x,center.z))continue;
                        for(int k=0;k<72;k++){
                            double angle=k*Math.PI/36;
                            foreach(double offset in new[]{.003,.012,.024,.044,.084,.124,.164}){
                                double x=center.x+Math.Cos(angle)*(r+offset),z=center.z+Math.Sin(angle)*(r+offset);
                                double u=b.U(x,z),v=b.V(x,z);
                                double gridX=u*(nx-1)/f.Width,gridZ=v*(nz-1)/f.Length;
                                if(gridX<0||gridZ<0||gridX>=nx-1||gridZ>=nz-1)continue;
                                int i=(int)gridX,j=(int)gridZ,t=(i+j*nx)*VertexFloats+1;
                                double dx=gridX-i,dz=gridZ-j;
                                double y=dx+dz<=1?data[t]*(1-dx-dz)+data[t+VertexFloats]*dx+data[t+VertexFloats*nx]*dz:
                                    data[t+VertexFloats]*(1-dz)+data[t+VertexFloats*nx]*(1-dx)+data[t+VertexFloats*(nx+1)]*(dx+dz-1);
                                int ci=(int)(u/f.Du)+f.Nx*(int)(v/f.Dv);
                                double stockY=f.Active(ci)?f.H[ci]+f.Floor[ci]:-1;
                                csv.WriteLine(FormattableString.Invariant($"shaft,{center.x:F3},{k*5},{offset*1000:F0},{(b.Top+y)*1000:F3},{stockY*1000:F3}"));
                            }
                        }
                    }
                    return;
                }
                // Compare the return edge against the actual bevel triangles, not the box.
                foreach(var block in region.blocks){
                    var m=block.GetComponent<MeshFilter>();
                    if(!m||!m.sharedMesh||Math.Abs(block.bounds.max.y-b.Top)>.0001||
                       !b.Inside(block.bounds.center.x,block.bounds.center.z))continue;
                    var surface=block.gameObject.AddComponent<MeshCollider>();
                    surface.sharedMesh=m.sharedMesh;
                    try{
                        Physics.SyncTransforms();
                        int open=0,miss=0,n=0;float worst=-999;
                        for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){
                            if(i!=0&&i!=nx-1&&j!=0&&j!=nz-1)continue;
                            int t=(i+j*nx)*VertexFloats;
                            if(data[t+VertexFloats-1]<.0007f)continue;
                            Vector3 p=renderer.transform.TransformPoint(new Vector3(data[t],data[t+1],data[t+2]));
                            bool hit=surface.Raycast(new Ray(p+Vector3.up*.1f,Vector3.down),out var h,.25f);
                            float gap=hit?(p.y-h.point.y)*1000:float.NaN;
                            if(!hit)miss++;
                            else{if(gap>.05f)open++;worst=Math.Max(gap,worst);}
                            n++;
                            csv.WriteLine(FormattableString.Invariant($"rim,{b.Top:F3},{i},{j},{p.y*1000:F4},{gap:F4}"));
                        }
                        Debug.Log(FormattableString.Invariant($"SnowCourt rim top={b.Top:F3} n={n} open={open} missed={miss} maxGapMM={worst:F4}"));
                    }finally{surface.enabled=false;UnityEngine.Object.Destroy(surface);}
                }
            }
            // QA only. Classify burial from independent stocks, never from rendered heights.
            bool Buried(double u,double v,double a,double b){
                int x=(int)(u/f.Du),z=(int)(v/f.Dv);
                bool seenA=false,seenB=false;
                for(int j=Math.Max(0,z-1);j<=Math.Min(z+1,f.Nz-1);j++)
                    for(int i=Math.Max(0,x-1);i<=Math.Min(x+1,f.Nx-1);i++){
                        int k=j*f.Nx+i;
                        if(!f.Active(k))continue;
                        double y=f.Floor[k];
                        if(y+f.H[k]<Math.Max(a,b)+.025)return false;
                        seenA|=Math.Abs(y-a)<.0001;
                        seenB|=Math.Abs(y-b)<.0001;
                    }
                return seenA&&seenB;
            }
            public void Audit(System.IO.StreamWriter csv){
                if(!f.Unified)return;
                var req=AsyncGPUReadback.Request(vertex);req.WaitForCompletion();
                if(req.hasError)throw new InvalidOperationException("Snow readback failed");
                var data=req.GetData<float>();
                int nx=count[0],nz=count[1],bad=0,exposed=0;
                var row=new double[nx];var deltas=new List<double>();
                for(int j=0;j<nz;j++){
                    double left=0;
                    for(int i=0;i<nx;i++){
                        double u=i*f.Width/(nx-1),v=j*f.Length/(nz-1);
                        double bed=f.SupportAt(f.Bed.Px(u,v),f.Bed.Pz(u,v));
                        int k=i+j*nx;
                        double y=data[k*VertexFloats+1]+f.Bed.Top;
                        if(double.IsNaN(y)||double.IsInfinity(y))throw new ArithmeticException("Invalid snow vertex");
                        for(int axis=0;axis<2;axis++){
                            if((axis==0?i:j)==0)continue;
                            double other=axis==0?left:row[i];
                            if(Math.Abs(other-bed)<.0001)continue;
                            double y0=data[(k-(axis==0?1:nx))*VertexFloats+1]+f.Bed.Top;
                            double dy=Math.Abs(y-y0)*1000;
                            bool covered=Buried(u,v,bed,other);
                            if(covered){deltas.Add(dy);if(dy>30)bad++;}else exposed++;
                            csv.WriteLine(FormattableString.Invariant($"{u:F5},{v:F5},{other:F5},{bed:F5},{y0:F6},{y:F6},{dy:F4},{(covered?1:0)}"));
                        }
                        left=row[i]=bed;
                    }
                }
                deltas.Sort();int n=deltas.Count;
                if(n==0)throw new InvalidOperationException("No buried contacts in QA");
                Debug.Log(FormattableString.Invariant($"SnowCourt contacts samples={n} other={exposed} p95mm={deltas[(int)(.95*n)]:F3} maxmm={deltas[n-1]:F3} over30mm={bad}"));
            }
#endif
            public void Dispose(){
                vertex.Dispose();stock.Dispose();sites.Dispose();
                if(renderer)UnityEngine.Object.Destroy(renderer.gameObject);
                UnityEngine.Object.Destroy(mesh);
            }
        }
    }
}