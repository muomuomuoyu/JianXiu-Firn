#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using JianXiu.Snow;
using JianXiu.Snow104;
using Object=UnityEngine.Object;

namespace JianXiu.R16 {
// A single Play session renders any number of snapshot comparisons.
// The original simulation components remain disabled in the temporary scene.
public sealed class SnowCore14 : MonoBehaviour {
    [Serializable] public class Request {
        public string id,lab,phase,mode,view;
        public bool tangentControl;
        public string motion;
        public float[] temporal;
        public Vector4 crestResponse;
        public int hide,frames=8;
        public float azimuth,light=0,gain=1;
    }
    [Serializable] class Lens { public Vector3 location; public Quaternion rotation; public float fov; }
    [Serializable] class Weather { public Vector3 tree; public Vector2 drift;public float speed,age; }
    [Serializable] class Stats {
        public string id,lab,phase,mode; public double load,render,encode,total;
        public long allocated,driver,process;public int triangles;
        public double gpuMs;public float deviation;public bool visible;
        public int hide;public float light,azimuth,gain;
    }
    string root,cache,field,output;
    GameObject solids,tree,coat;
    readonly List<Object> fixedAssets=new(),dynamicAssets=new();
    readonly Dictionary<string,Material> materials=new();
    WinterFinish finish;
    Camera cam;
    Light sun;
    Quaternion direction;
    Material pack,film,underFilm,vistaFilm,detailPack;
    Inspection104 original;
    Snapshot104 sourcePalette;
    string[] paletteNames;
    Color[] palette;
    Texture2D texture;
    RenderTexture rt;
    string active,phase;
    bool tangentControl;
    int triSolid,triSnow;
    readonly Dictionary<int,GameObject> layers=new();
    T Keep<T>(T value,bool fixedPart=true) where T:Object {
        (fixedPart?fixedAssets:dynamicAssets).Add(value);return value;
    }
    void Initialise(){
        root=Path.GetFullPath("..");var basis=Path.GetFullPath("../.."+"/R08_14_SnowCore"); cache=Path.Combine(basis,"bench");field=Path.Combine(basis,"climate");
        // Keep interrupted whole-hall jobs out of the accepted frame set.
        bool staged=Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(),"-jxStage14")>=0;
        output=staged?Path.Combine(root,"bench","focus-stage"):Path.Combine(root,"quick");
        Directory.CreateDirectory(output);
        original=FindFirstObjectByType<Inspection104>(FindObjectsInactive.Include);
        // A replay reads particle and stock buffers from the chosen
        // weather snapshot. Never inflate Frame120 geometry for colours.
        sourcePalette=Snapshot104.LivePalette(original.snapshot);
        paletteNames=sourcePalette.names;palette=sourcePalette.colors;
        cam=original.eye;cam.enabled=true;StormAir.ResolveEdges(cam);
        sun=Array.Find(FindObjectsByType<Light>(FindObjectsSortMode.None),l=>l.type==LightType.Directional);
        direction=sun.transform.rotation;
        rt=new RenderTexture(2560,1105,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();cam.targetTexture=rt;cam.aspect=2560f/1105;cam.allowDynamicResolution=false;
        texture=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false,false);
        if(QualitySettings.names[QualitySettings.GetQualityLevel()]!="High Fidelity")throw new InvalidOperationException("High Fidelity required");
        finish=new WinterFinish(fixedAssets);
        pack=Keep(new Material(Resources.Load<Shader>("ContinuousSnow/Snowpack")));
        var grains=Keep(new Texture2D(512,512,TextureFormat.RGBA32,true,true){anisoLevel=8,filterMode=FilterMode.Trilinear});
        grains.SetPixelData(Resources.Load<TextAsset>("TJSnowV3/sintered-grains").bytes,0);grains.Apply(true,true);
        pack.SetTexture("_Grains",grains);pack.SetFloat("_WorldStream",1);pack.SetFloat("_UseState",1);
        film=Keep(PowderContactMaterial.Create(pack,true));
        underFilm=Keep(new Material(film));
        vistaFilm=Keep(new Material(film));
        detailPack=Keep(new Material(pack));detailPack.SetFloat("_PowderShadow",0);
        Debug.Log("CORE14 READY "+SystemInfo.graphicsDeviceName);
    }
    Material Surface(int id,int kind,string label,Color c){
        string key=id+"#"+kind+"#"+label;
        if(materials.TryGetValue(key,out var old))return old;
        if(kind>=0)return materials[key]=finish.Original(original.finishes[kind],kind);
        var m=Keep(new Material(original.lit){name=label});
        int pigment=Array.IndexOf(paletteNames,label);
        bool gold=label.Contains("金");
        c=label.Contains("云杉")?new Color(.22f,.143f,.09f):label.Contains("石狮")?new Color(.58f,.57f,.54f):pigment>=0?palette[pigment]:c.gamma;
        m.SetColor("_BaseColor",gold?c*new Color(.92f,.803f,.68f,1):c);
        m.SetFloat("_Smoothness",gold?.59f:label.Contains("釉")?.48f:.29f);
        m.SetFloat("_Metallic",gold?.72f:0);m.SetFloat("_DoubleSidedEnable",1);
        if(gold||label.Contains("釉"))finish.ApplyGlaze(m,gold);
        else if(WinterFinish.Grain(label)||WinterFinish.Stone(label))finish.Apply(m,WinterFinish.Stone(label));
        HDMaterial.ValidateMaterial(m);return materials[key]=m;
    }
    GameObject Draw(GameObject parent,Mesh mesh,Material mat,string label,bool shadows){
        var holder=new GameObject(label);holder.transform.SetParent(parent.transform,false);
        holder.AddComponent<MeshFilter>().sharedMesh=mesh;
        var mr=holder.AddComponent<MeshRenderer>();mr.sharedMaterial=mat;
        mr.shadowCastingMode=shadows?ShadowCastingMode.On:ShadowCastingMode.Off;
        mr.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;return holder;
    }
    static void FillIndices(BinaryReader file,int[] values){
        var bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan());
        while(!bytes.IsEmpty){
            int n=file.BaseStream.Read(bytes);
            if(n<=0)throw new EndOfStreamException();
            bytes=bytes.Slice(n);
        }
    }
    int Load(string file,GameObject parent,bool snow,float gain){
        using var r=new BinaryReader(File.OpenRead(file));int total=0;
        int n=r.ReadInt32();
        for(int i=0;i<n;i++){
            int nv=r.ReadInt32(),nt=r.ReadInt32(),id=r.ReadInt32(),kind=r.ReadInt32();
            var color=new Color(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            string label=Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            byte[] data=r.ReadBytes(checked(nv*32));
            var indices=new int[checked(3*nt)];FillIndices(r,indices);
            if(!snow){
                int moved=Abb104.FitSurveyCoping14(label,System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(data.AsSpan()));
                if(moved>0)Debug.Log($"LOCAL_COPING_END moved={moved} stepMm=0.7");
            }
            if(!snow&&kind<0&&WinterFinish.Stone(label)&&!label.Contains("石狮")){
                int repaired=WinterFinish.StoneFrame(System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(data.AsSpan()),8,6,indices);
                if(repaired>0)Debug.Log($"LOCAL_STONE_FRAME {label} vertices={repaired}");
            }
            if(snow&&gain!=1){
                var a=new float[nv*8];Buffer.BlockCopy(data,0,a,0,data.Length);
                for(int q=0;q<nv;q++){
                    int j=8*q;float d=a[j+7];a[j+1]+=Mathf.Max(0,d)*(gain-1);a[j+7]=d*gain;
                }
                Buffer.BlockCopy(a,0,data,0,data.Length);
            }
            var m=Keep(new Mesh{indexFormat=IndexFormat.UInt32,name=label},!snow);
            m.SetVertexBufferParams(nv,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(snow?VertexAttribute.Color:VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,2));
            m.SetVertexBufferData(data,0,0,data.Length);
            m.SetIndices(indices,MeshTopology.Triangles,0,true);
            if(!snow)m.RecalculateTangents();
            m.RecalculateBounds();
            if(nt>30000)Debug.Log("LOCAL_BOUNDS "+label+" "+m.bounds+" "+GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam),m.bounds));
            m.UploadMeshData(true);total+=nt;
            if(!snow)Draw(parent,m,Surface(id,kind,label,color),label,true);
            else{
                var g=new GameObject(label);g.transform.SetParent(parent.transform,false);layers[id]=g;
                Draw(g,m,id<=1?pack:detailPack,label,true);
                Draw(g,m,id==4||id==5||id==6?underFilm:id==1?vistaFilm:film,"contact",false);
            }
        }
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new IOException(file);
        return total;
    }
    readonly List<IDisposable> buffers=new();
    NeedleGeometry needles;
    ComputeShader canopy;
    ComputeBuffer state;
    int slot;
    T Hold<T>(T buffer) where T:IDisposable {buffers.Add(buffer);return buffer;}
    void Forest(){
        tree=new GameObject("Local conifer");tree.transform.SetParent(solids.transform,false);
        slot=int.Parse(File.ReadAllText(Path.Combine(cache,"tree.txt")));
        canopy=Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/CanopySnow"));
        int build=canopy.FindKernel("LoadBranches"),twig=canopy.FindKernel("Shoots");
        ComputeBuffer Input(string name,int stride){
            var bytes=File.ReadAllBytes(Path.Combine(field,name+".bin"));
            var b=Hold(new ComputeBuffer(bytes.Length/stride,stride));b.SetData(bytes);return b;
        }
        var rest=Input("rest",12);var branch=Input("branch",16);var area=Input("areas",4);
        int n=branch.count;
        var trees=Input("forest",16);
        if(trees.count*165!=n||slot<0||slot>=trees.count)throw new IOException("Canopy snapshot and branch count differ");
        canopy.SetBuffer(build,"Trees",trees);
        canopy.SetBuffer(canopy.FindKernel("FitCanopy"),"Trees",trees);
        // Replay frozen branch storage. No live imports, pending collisions
        // or clock steps belong to this isolated capture.
        var intake=Hold(new ComputeBuffer(n,16));
        intake.SetData(new Vector4[n]);canopy.SetBuffer(build,"TwigIntake14",intake);
        var source=Hold(new GraphicsBuffer(GraphicsBuffer.Target.Raw,n*36*6,4));
        var twigs=Hold(new GraphicsBuffer(GraphicsBuffer.Target.Raw,1344*43*8,4));
        var slots=Hold(new ComputeBuffer(1,4));slots.SetData(new[]{slot});
        state=Hold(new ComputeBuffer(n,16));
        canopy.SetBuffer(build,"Rest",rest);canopy.SetBuffer(build,"Branch",branch);
        canopy.SetBuffer(build,"Areas",area);canopy.SetBuffer(build,"Storage",state);
        var carry=Hold(new ComputeBuffer(n,12));
        carry.SetData(new Vector3[n]);canopy.SetBuffer(build,"Remainder",carry);
        canopy.SetBuffer(build,"Ejected",Hold(new ComputeBuffer(n,16)));
        canopy.SetBuffer(build,"Surface",source);
        canopy.SetBuffer(twig,"Surface",source);canopy.SetBuffer(twig,"Branch",branch);
        canopy.SetBuffer(twig,"Storage",state);canopy.SetBuffer(twig,"ShootVerts",twigs);
        canopy.SetBuffer(twig,"NearTrees",slots);
        canopy.SetInt("Count",n);canopy.SetInt("GeometricTrees",1);canopy.SetInt("VisibleShoots",1320);
        needles=new NeedleGeometry(original.lit,canopy,twigs,new Bounds(new Vector3(24.6f,4.7f,-.35f),Vector3.one*19f),source,state,slots,1);
        needles.Attach(tree.transform);
    }
    void RebuildTree(string dir){
        var weather=JsonUtility.FromJson<Weather>(File.ReadAllText(Path.Combine(dir,"weather.json")));
        state.SetData(File.ReadAllBytes(Path.Combine(dir,"storage.bin")));
        Vector2 w=weather.speed*weather.drift;
        canopy.SetVector("Wind",new Vector4(w.x,w.y,0,0));canopy.SetFloat("Clock",weather.age);
        canopy.SetInt("ShowSnow",1);canopy.SetInt("ResetAll",0);canopy.SetFloat("Incoming",0);canopy.SetFloat("Dt",0);
        canopy.Dispatch(canopy.FindKernel("LoadBranches"),(state.count+127)/128,1,1);
        canopy.SetVector("Eye",cam.transform.position);canopy.Dispatch(canopy.FindKernel("Shoots"),21,1,1);
        needles.Present(1,true);
    }
    void Drop(bool all){
        if(coat){coat.SetActive(false);Destroy(coat);}layers.Clear();
        foreach(var a in dynamicAssets)if(a)Destroy(a);dynamicAssets.Clear();
        if(!all)return;
        volumes?.Dispose();volumes=null;court=null;courtVisible=false;showGraph=false;
        if(solids){solids.SetActive(false);Destroy(solids);}
        needles?.Dispose();needles=null;
        if(canopy)Destroy(canopy);canopy=null;
        foreach(var b in buffers)b.Dispose();buffers.Clear();tree=null;
    }
    GameObject air;
    void Air(string dir){
        using var r=new BinaryReader(File.OpenRead(Path.Combine(dir,"air.bin")));
        var pts=new List<Vector3>();var uv=new List<Vector2>();var tint=new List<Color>();var ids=new List<int>();
        var eye=cam.transform;
        var cloud=new Vector3(7,8,-2);
        while(r.BaseStream.Position<r.BaseStream.Length){
            Vector3 x=new(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()),v=new(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            float life=r.ReadSingle(),radius=r.ReadSingle();uint seed=r.ReadUInt32();
            if((x-cloud).sqrMagnitude>625||life<=0)continue;
            Vector3 dirV=(x-eye.position).normalized;
            var speed=Vector3.ProjectOnPlane(v,dirV);
            var y=speed.normalized*(radius+Mathf.Min(.027f,speed.magnitude*.00135f));
            var a=Vector3.Cross(dirV,speed.normalized)*radius;
            int k=pts.Count;pts.Add(x-a-y);pts.Add(x+a-y);pts.Add(x+a+y);pts.Add(x-a+y);
            uv.Add(Vector2.zero);uv.Add(Vector2.right);uv.Add(Vector2.one);uv.Add(Vector2.up);
            var c=new Color(.83f,.89f,.96f,.72f+.19f*(seed%31)/31f);
            for(int j=0;j<4;j++)tint.Add(c);
            ids.AddRange(new[]{k,k+1,k+2,k,k+2,k+3});
        }
        if(ids.Count==0)return;
        var mesh=Keep(new Mesh{indexFormat=IndexFormat.UInt32},false);
        mesh.SetVertices(pts);mesh.SetColors(tint);mesh.SetUVs(0,uv);mesh.SetTriangles(ids,0);
        air=Draw(coat,mesh,Keep(new Material(Resources.Load<Shader>("Surface08/BlowingSnow")),false),"wind",false);
    }
    CourtSurface14 court;
    bool courtVisible;
    // Load only immutable bed records for the native capture worker. The
    // synchronous path already has this buffer. Both use the same GPU kernel.
    void SetupCourt(string path,int count){
        using var r=new BinaryReader(File.OpenRead(path));
        int version=r.ReadInt32();
        if((version!=0x4a585304 && version!=0x4a585303)||r.ReadInt32()!=count)
            throw new InvalidDataException("Unexpected courtyard survey");
        int faces=r.ReadInt32(),bodies=r.ReadInt32();
        var h=new float[8];for(int j=0;j<h.Length;j++)h[j]=r.ReadSingle();
        float dx=h[6];
        int nx=1+Mathf.CeilToInt((h[2]-h[0])/dx),nz=1+Mathf.CeilToInt((h[3]-h[1])/dx);
        long origin=48L+bodies*(20L+4*(8192+32));
        if(origin+44L*count+4L*faces!=r.BaseStream.Length || (long)nx*nz>=4000000)
            throw new InvalidDataException("Bad courtyard layout");
        r.BaseStream.Position=origin;
        var exterior=new CourtSurvey14(nx,nz,h[0],h[1],dx);
        const int rows=16384;
        var page=new byte[rows*44];
        var sites=new float[rows*11];
        for(int at=0;at<count;at+=rows){
            int n=Math.Min(count-at,rows);
            SnowInput.Fill(r,page,n*44);
            Buffer.BlockCopy(page,0,sites,0,n*44);
            for(int j=0;j<n*11;j+=11){
                if(sites[j+1]<=1.023f)exterior.Add(sites[j],sites[j+1],sites[j+2],sites[j+3],at+j/11);
            }
        }
        var climate=Keep(Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/MeshClimate")));
        climate.SetInt("Count",count);climate.SetFloat("Step",dx);
        court=Hold(exterior.Build(climate,volumes.FlightBounds14));
    }
    SnowSolid volumes;
    ComputeBuffer volumeHistory,childIds,previous,current;
    bool showGraph,opaqueOnly,castSnow;
    [Serializable] class Clock14 {public float blend;}
    void SetupVolume(string view){
        if(view=="needles")return;
        var path=Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin");
        using var r=new BinaryReader(File.OpenRead(path+".cells"));
        r.ReadInt64();int count=r.ReadInt32(),n=r.ReadInt32();
        var digest=r.ReadBytes(32);
        var ids=new int[n];
        FillIndices(r,ids);
        volumeHistory=Hold(new ComputeBuffer(count,8));
        childIds=Hold(BuildingTransport.LeafRows(count,ids));
        previous=Hold(new ComputeBuffer(n,16));current=Hold(new ComputeBuffer(n,16));
        void Bind(ComputeShader sh,int k,float pitch){
            sh.SetInt("RefinedGroups",n);
            sh.SetFloat("ReceiverPitch",pitch);
            sh.SetBuffer(k,"ChildLookup",childIds);
            sh.SetBuffer(k,"PreviousLeaves",previous);sh.SetBuffer(k,"CurrentLeaves",current);
        }
        volumes=SnowSolid.Open(path+".volume14",count,digest,pack,film,Bind,view,pack,detailPack,film,vistaFilm,underFilm);
        if((view==null || view=="steps") && Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(),"-jxCourt14")>=0)
            SetupCourt(path,count);
    }
    string wetPair;
    static void Upload(string path,ComputeBuffer target,float loadFactor=1f,string patch=null){
        using var changes=patch==null?null:new BinaryReader(File.OpenRead(patch));
        if(changes!=null && (target.stride!=8 || changes.BaseStream.Length%8!=0))throw new IOException(patch);
        int Next()=>changes==null||changes.BaseStream.Position==changes.BaseStream.Length?int.MaxValue:changes.ReadInt32();
        int slot=Next();
        using var f=File.OpenRead(path);
        if(f.Length!=target.count*(long)target.stride)throw new IOException(path);
        var data=new byte[1048576];
        // Unity's partial upload indexes by input element type.
        for(int offset=0;offset<f.Length;){
            int size=(int)Math.Min(f.Length-offset,data.Length);
            int at=0;
            while(at<size){int n=f.Read(data,at,size-at);if(n==0)throw new EndOfStreamException();at+=n;}
            // Diagnostic load sweep only. Scale published samples and
            // child deviations together in RAM. Never rewrite a snapshot.
            if(loadFactor!=1f){
                var values=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(data.AsSpan(0,size));
                for(int j=0;j<values.Length;j++)values[j]*=loadFactor;
            }
            if(changes!=null){
                var values=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(data.AsSpan(0,size));
                while(slot<(offset+size)/8){
                    float depth=changes.ReadSingle();
                    if(slot<offset/8 || !(depth>=0 && depth<10))throw new IOException(patch);
                    values[(slot-offset/8)*2]=depth;
                    int prior=slot;slot=Next();
                    if(slot<=prior)throw new IOException(patch);
                }
            }
            target.SetData(data,0,offset,size);offset+=size;
        }
        if(slot!=int.MaxValue)throw new IOException(patch);
    }
    // A/B consumes the real, closed-contact DX11 solver's sparse deltas.
    // The full-size stock and historic child residuals remain read-only.
    string volumeCase;
    void LoadClosed(string dir,string variant){
        string stage=Path.GetFileName(dir);
        string source=stage switch{"first"=>"rollBase","deep"=>"drift14/deep","settled"=>"drift14",
            _=>throw new InvalidDataException("Missing closed snapshot")};
        var file=Path.Combine(root,source,"catchment14");
        var raw=new Vector2[volumeHistory.count];
        using(var input=File.OpenRead(file+".stock2")){
            var span=System.Runtime.InteropServices.MemoryMarshal.AsBytes(raw.AsSpan());
            if(input.Length!=span.Length)throw new InvalidDataException("Wrong inventory size");
            while(span.Length>0){
                int got=input.Read(span);if(got<=0)throw new EndOfStreamException();
                span=span.Slice(got);
            }
        }
        var delta=Path.Combine(root,"bench",variant+"-"+stage+".bin");
        bool device=active=="hall" && variant=="bulkAfter";
        if(device){
            var basis=Path.GetFullPath("../../R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin");
            ContactTrial14.SolveHall(basis,volumeHistory,raw,delta,stage);
        }else using(var r=new BinaryReader(File.OpenRead(delta))){
            int n=r.ReadInt32(),last=-1;
            if(n!=raw.Length || r.BaseStream.Length%8!=4)throw new InvalidDataException("Bad transfer list");
            while(r.BaseStream.Position<r.BaseStream.Length){
                int site=r.ReadInt32();float depth=r.ReadSingle();
                if(site<=last || site>=n || !(depth>=0 && depth<10))throw new InvalidDataException("Bad transfer");
                raw[site].x=depth;last=site;
            }
        }
        if(!device)volumeHistory.SetData(raw);
        Upload(file+".children",previous);Upload(file+".children",current);
        volumes.PersistentContacts=true;
        volumes.Form(volumeHistory,1);
    }
    void RefreshVolume(string dir,float gain,string lab){
        if(volumes==null)return;
        volumes.ArchiveSurface=volumeCase=="bulkBefore";
        if(volumeCase!=null&&volumeCase.StartsWith("mpm",StringComparison.Ordinal)){
            string path=Path.Combine(root,volumeCase=="mpmLive14"?"jxLive":volumeCase,Path.GetFileName(dir));
            if(volumeCase=="mpmLive14" && Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-relayLanding14")>=0){
                bool prior=Array.IndexOf(Environment.GetCommandLineArgs(),"-priorLanding14")>=0;
                path=Path.Combine(prior?Path.Combine(root,"..","R08_14_Joint"):root,"firLive",Path.GetFileName(dir));
                Debug.Log("RELAY_GROUND "+path);
            }else if(volumeCase=="mpmLive14" && Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-jointFixed14")>=0){
                path=Array.IndexOf(Environment.GetCommandLineArgs(),"-firCrest14")>=0?
                    Path.Combine(root,"firCrest",Path.GetFileName(dir)):
                    Array.IndexOf(Environment.GetCommandLineArgs(),"-firSplice14")>=0?
                    Path.Combine(root,"firSplice",Path.GetFileName(dir)):
                    Path.Combine(root,"..","R08_14_Flow","jxLive",Path.GetFileName(dir));
                Debug.Log("JOINT_FIXED "+path);
            }else if(volumeCase=="mpmLive14" && Application.isBatchMode &&
                Array.IndexOf(Environment.GetCommandLineArgs(),"-jointWeather14")>=0){
                bool arc=Array.IndexOf(Environment.GetCommandLineArgs(),"-arcWeather14")>=0;
                bool glint=Array.IndexOf(Environment.GetCommandLineArgs(),"-glintWeather14")>=0;
                path=Path.Combine(root,glint?"glintWeather":arc?"arcWeather":"jointWeather",Path.GetFileName(dir));
                Debug.Log("JOINT_WEATHER "+path);
            }
            string patch=wetPair==null?null:Path.Combine(root,"bench",$"wet-{wetPair}-{Path.GetFileName(dir)}.delta");
            Upload(Path.Combine(path,"current.bin"),volumeHistory,1f,patch);
            if(patch!=null)Debug.Log("JX_WET_PAIR "+patch);
            Upload(Path.Combine(path,"previousLeaves.bin"),previous);
            Upload(Path.Combine(path,"deviation.bin"),current);
            volumes.PersistentContacts=true;
            volumes.Form(volumeHistory,1,court);
            bool captureLocal=Array.IndexOf(Environment.GetCommandLineArgs(),"-arcWeather14")<0;
            if(patch==null&&captureLocal)court?.Capture(Path.Combine(root,"bench","court-stock-"+Path.GetFileName(dir)+".bin"));
#if UNITY_EDITOR
            if(court!=null && patch==null&&captureLocal)volumes.CaptureApron(Path.Combine(root,"bench","apron-"+Path.GetFileName(dir)+".bin"));
#endif
            Debug.Log("MPM14 REPLAY "+path+" "+UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver());
            return;
        }
        if(volumeCase!=null){LoadClosed(dir,volumeCase);return;}
        // A stopped storm is a different snapshot from the original quick
        // lab's "deep". Keep the old cameras, replace both stock histories.
        string key=Path.Combine(root,"bench","replay.flag");
        if(lab=="post"&&Path.GetFileName(dir)=="deep"&&File.Exists(key)){
            string variant=File.ReadAllText(key).Trim();
            bool prior=variant=="prior";
            string at=Path.Combine(prior?Path.Combine(root,"..","R08_14_SurfaceProbe"):root,"contactB","catchment14");
            if(variant=="closed")at=Path.Combine(root,"bench","closed","catchment14");
            Upload(at+".stock2",volumeHistory,gain);
            Upload(at+".children",previous,gain);
            Upload(at+".children",current,gain);
            volumes.PersistentContacts=!prior;
            volumes.Form(volumeHistory,1);
            return;
        }
        volumes.PersistentContacts=false;
        Upload(Path.Combine(dir,"current.bin"),volumeHistory,gain);
        Upload(Path.Combine(dir,"previousLeaves.bin"),previous,gain);
        Upload(Path.Combine(dir,"deviation.bin"),current,gain);
        var c=JsonUtility.FromJson<Clock14>(File.ReadAllText(Path.Combine(dir,"weather.json")));
        volumes.Form(volumeHistory,c.blend);
    }
    void LateUpdate(){
        if(showGraph)volumes?.Submit(!opaqueOnly,castSnow);
        if(showGraph && courtVisible && court!=null)volumes.SubmitCourt(court);
        else court?.HideReturn();
    }
    float lastGain;long lastRevision;
    // Whole-building validation without simultaneous allocation of the
    // weather solver, terrain and props. Only the six chart renderers are
    // submitted. The rest of the building is the real 104 geometry.
    Abb104 hall;
    void ConfigureHall(Request request){
        if(!Application.isBatchMode || volumeCase==null ||
           Array.IndexOf(Environment.GetCommandLineArgs(),"-full104")<0)
            throw new InvalidOperationException("Native full architecture required");
        if(hall==null){
            Drop(true);active="hall";phase=null;
            cam.cullingMask|=1<<Opaque104.Layer;
            cam.nearClipPlane=.07f;cam.farClipPlane=150;cam.fieldOfView=34;
            solids=new GameObject("Complete architecture");
            original.house=solids.transform;
            original.house.SetParent(original.transform,false);
            original.frame=sourcePalette;
            hall=new Abb104(original,fixedAssets,original.house,null,true);
            original.frame=null;
            // Abb104 keeps repeated decorations out of the ordinary
            // object list. Register them for both eye and shadow culls
            // just as GalleryWeather does before measuring the hall.
            StaticSunCache.Register(original.house,hall.Instances);
            int copies=0;
            foreach(var group in hall.Instances)copies+=group.matrices.Length;
            Debug.Log($"HALL14 REGISTERED groups={hall.Instances.Count} copies={copies}");
            hall.Distance.Register(original.house);
            triSolid=original.triangles;triSnow=0;
            GC.Collect();GC.WaitForPendingFinalizers();
            SetupVolume(null);
            if(volumes==null || original.productionObjects!=11680)
                throw new InvalidOperationException("Incomplete architecture");
            pack.SetFloat("_PowderShadow",1);
            Shader.SetGlobalFloat("_SnowProbe14",-1);
            Debug.Log("HALL14 FULL "+original.productionObjects+" "+volumes.TriangleCount);
        }
        PoseHall(request);
    }
    void PoseHall(Request request){
        void Look(Vector3 target,float heading,float elevation,float distance){
            var rot=Quaternion.Euler(elevation,heading+request.azimuth,0);
            cam.transform.SetPositionAndRotation(target-rot*Vector3.forward*distance,rot);
        }
        courtVisible=court!=null && (request.hide&1024)==0;
        switch(request.view){
            case "landing":Look(new Vector3(11.53f,.36f,2.43f),-75,34,2.9f);break;
            case "toe":Look(new Vector3(6.26f,.42f,-8.30f),-24,21,5.25f);break;
            case "garden":Look(new Vector3(-9.8f,.3f,-6.84f),54,23,7.50f);break;
            case "wide":Look(new Vector3(0,8.3f,.6f),21,13,36.5f);break;
            case "steps":Look(new Vector3(3.65f,.68f,-7.18f),25,32,5.25f);break;
            case "left":Look(new Vector3(-5.42f,.77f,-7.12f),64,21,3.98f);break;
            case "oblique":Look(new Vector3(5.42f,.77f,-7.12f),-64,21,3.98f);break;
            case "post":Look(new Vector3(8.76f,1.68f,1.295f),-108,23,4.125f);break;
            case "corner":Look(new Vector3(8.76f,1.41f,1.295f),-79,16,2.6f);break;
            case "edge":Look(new Vector3(7.7f,8.33f,-3.04f),-81,8,2.4f);break;
            case "drip":Look(new Vector3(7.7f,8.33f,-3.04f),-86,4,1.7f);break;
            case "outer":Look(new Vector3(9.78f,1.33f,1.31f),-115,10,2.4f);break;
            case "eave":Look(new Vector3(-4.655f,14.78f,-3.75f),3.5f,45,1.435f);break;
            default:throw new InvalidDataException("Unknown hall camera");
        }
        if(phase!=request.phase){
            RefreshVolume(Path.Combine(field,request.phase),1,"hall");
            phase=request.phase;
        }
        // Hall-only inspection: retain geometry, weather buffers and native
        // lighting rig across diagnostic passes of the same view.
        Shader.SetGlobalFloat("_SnowProbe14",request.hide>=1&&request.hide<=5?request.hide:-1);
        sun.shadows=request.hide==6?LightShadows.None:LightShadows.Soft;
        bool inspect=Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(),"-rimeProbe14")>=0;
        showGraph=!inspect||request.hide!=256;opaqueOnly=false;castSnow=request.hide!=7;
        if(inspect && request.hide==0 && (request.view=="toe"||request.view=="edge"))
            volumes.ProjectSection14(cam,Path.Combine(root,"bench",request.view=="toe"?"rime-toe.raw":"rime-edge.raw"),request.view=="toe");
    }
    void Configure(Request job){
        var lab=job.lab;
        string side=job.id.StartsWith("jx-weton-")?"on":job.id.StartsWith("jx-wetoff-")?"off":null;
        if(side!=null && (!Application.isBatchMode || lab!="focus" || job.mode!="mpmLive14" ||
            Array.IndexOf(Environment.GetCommandLineArgs(),"-jxWetPair14")<0))throw new InvalidDataException("Wet replay scope");
        if(wetPair!=side){phase=null;wetPair=side;}
        bool coverageProbe=Application.isBatchMode && lab=="focus" && job.view=="edge"
            && job.id.StartsWith("jx-yield") && job.temporal?.Length==7;
        StormAir.ResolveEdges(cam,coverageProbe || (lab=="tree" && job.motion!="smaa"));
        if(coverageProbe || (lab=="tree" && Application.isBatchMode && job.motion!=null && job.motion.StartsWith("arc"))){
            // Capture an isolated camera response with the same whorl, pose
            // and motion. The lab whitelist below controls all output names.
            float[] t=job.temporal;
            if(t==null || t.Length!=7)throw new InvalidDataException("Missing temporal response");
            var hd=cam.GetComponent<HDAdditionalCameraData>();
            hd.taaBaseBlendFactor=t[0];hd.taaSharpenStrength=t[1];
            hd.taaAntiFlicker=t[2];hd.taaMotionVectorRejection=t[3];
            hd.taaJitterScale=t[4];hd.taaRingingReduction=t[5];
            hd.taaSharpenMode=t[6]>.5f?HDAdditionalCameraData.TAASharpenMode.PostSharpen:HDAdditionalCameraData.TAASharpenMode.LowQuality;
        }
        if(lab=="tree" && !string.IsNullOrEmpty(job.motion) && !job.motion.StartsWith("arc") && job.motion!="current"){
            var hd=cam.GetComponent<HDAdditionalCameraData>();
            hd.taaSharpenMode=HDAdditionalCameraData.TAASharpenMode.LowQuality;
            hd.taaRingingReduction=0f;hd.taaJitterScale=1f;
            hd.taaAntiFlicker=.60f;
        }
        if(job.motion=="previous"){
            var hd=cam.GetComponent<HDAdditionalCameraData>();
            hd.taaBaseBlendFactor=.89f;hd.taaSharpenStrength=.34f;
            hd.taaHistorySharpening=.16f;hd.taaAntiFlicker=.60f;
            hd.taaMotionVectorRejection=.55f;
        }
        if(job.motion=="history" || job.motion=="reject" || job.motion=="variance" || job.motion=="filter"){
            var hd=cam.GetComponent<HDAdditionalCameraData>();
            hd.taaBaseBlendFactor=.89f;hd.taaSharpenStrength=.34f;
            hd.taaHistorySharpening=job.motion=="history"||job.motion=="filter" ? 0f:.16f;
            hd.taaAntiFlicker=job.motion=="variance"||job.motion=="filter"?1f:.6f;
            hd.taaMotionVectorRejection=job.motion=="reject"||job.motion=="filter"?.0f:.55f;
        }
        if(job.motion=="light"||job.motion=="medium"||job.motion=="short"||job.motion=="neutral"){
            var hd=cam.GetComponent<HDAdditionalCameraData>();
            hd.taaBaseBlendFactor=job.motion=="light"?.86f:job.motion=="medium"?.84f:.82f;
            hd.taaSharpenStrength=job.motion=="neutral"?.44f:.34f;
            hd.taaHistorySharpening=0f;
        }
        // Poses and phases jump discretely between jobs.
        if(coverageProbe || lab=="tree")HDCamera.GetOrCreate(cam).Reset();
        string selected=job.mode=="bulkBefore"||job.mode=="bulkAfter"||job.mode=="mpmClimate"||job.mode=="mpmHouse"||job.mode=="mpmControl"||job.mode=="mpmLive14"?job.mode:null;
        if(volumeCase!=selected){volumeCase=selected;phase=null;}
        if(lab=="hall"){ConfigureHall(job);return;}
        if(lab=="focus"){
            if(!Application.isBatchMode || volumeCase==null || !volumeCase.StartsWith("mpm") ||
                Array.IndexOf(Environment.GetCommandLineArgs(),"-jxFocus")<0)throw new InvalidDataException("Scope");
            string patch=job.view switch{"edge" or "drip"=>"edge","corner" or "post"=>"post","landing" or "toe" or "garden" or "steps" or "left" or "oblique"=>"steps",_=>throw new InvalidDataException(job.view)};
            // The cached stone soup predates the surveyed corner fillets.
            // Retain the actual hall once it is requested, including later angles.
            if(patch=="post" || hall!=null){ConfigureHall(job);return;}
            if(active!=patch){
                Drop(true);active=patch;phase=null;
                solids=new GameObject("Local surveyed support "+patch);
                triSolid=Load(Path.Combine(cache,patch+".solid"),solids,false,1);
                triSnow=0;SetupVolume(patch);
                tangentControl=false;
                Debug.Log($"JX_FOCUS {patch} support={triSolid} snow={volumes.TriangleCount}");
            }
            cam.nearClipPlane=.07f;cam.farClipPlane=150;cam.fieldOfView=34;
            if(patch=="edge" && volumes.CrestResponse!=job.crestResponse){
                volumes.CrestResponse=job.crestResponse;phase=null;
            }
            if(patch=="steps" && tangentControl!=job.tangentControl){
                volumes.SelectFlightTangentControl(job.tangentControl);
                tangentControl=job.tangentControl;phase=null;
            }
            pack.SetFloat("_PowderShadow",1);
            PoseHall(job);return;
        }
        string view=lab switch{"wind"=>"edge","optics"=>"edge","tree"=>"needles","edge" or "post" or "steps" or "eave"=>lab,_=>throw new ArgumentException(lab)};
        string dir=Path.Combine(field,job.phase);
        var pose=JsonUtility.FromJson<Lens>(File.ReadAllText(Path.Combine(dir,view=="eave"?"edge":view,"view.json")));
        cam.transform.SetPositionAndRotation(pose.location,pose.rotation);cam.fieldOfView=pose.fov;
        if(lab=="tree" && job.view=="whorl"){
            var storm=JsonUtility.FromJson<Weather>(File.ReadAllText(Path.Combine(dir,"weather.json")));
            var rot=Quaternion.Euler(19,69,0);
            var p=storm.tree+new Vector3(.54f,-.35f,.48f);
            cam.transform.SetPositionAndRotation(p-rot*Vector3.forward*1.34f,rot);
        }
        if(lab=="steps"&&job.mode=="profile"){
            // Sight along the flight from near tread height.
            var target=new Vector3(5.68f,.65f,-7.31f);
            var position=new Vector3(8.81f,1.77f,-8.6f);
            cam.transform.SetPositionAndRotation(position,Quaternion.LookRotation(target-position));
            cam.fieldOfView=36;
        }
        if(lab=="eave"){
            var facing=Quaternion.Euler(45,3.5f,0);
            cam.transform.SetPositionAndRotation(new Vector3(-4.655f,14.78f,-3.75f)-facing*Vector3.forward*1.435f,facing);
        }
        if(lab=="optics"){
            cam.transform.SetPositionAndRotation(new Vector3(9.399f,8.45f,-3.159f),Quaternion.Euler(4,-86,0));
        }
        if(job.azimuth!=0)cam.transform.RotateAround(cam.transform.position+cam.transform.forward*2.7f,Vector3.up,job.azimuth);
        cam.ResetCullingMatrix();cam.ResetProjectionMatrix();cam.useOcclusionCulling=false;
        Debug.Log("LOCAL_CAMERA "+cam.transform.position+" "+cam.transform.forward+" "+cam.nearClipPlane+" "+cam.farClipPlane+" "+cam.orthographic);
        sun.transform.rotation=Quaternion.AngleAxis(job.light,Vector3.up)*direction;
        float split=job.mode switch{"opaque2"=>.002f,"opaque4"=>.004f,"opaque6"=>.006f,"opaque8"=>.008f,_=>PowderContactMaterial.JoinDepth};
        pack.SetFloat("_ContactJoin",split);film.SetFloat("_ContactJoin",split);
        pack.SetFloat("_PowderShadow",job.mode=="castOff"?0:1);
        detailPack.SetFloat("_ContactJoin",split);underFilm.SetFloat("_ContactJoin",split);
        float nearest=job.mode.StartsWith("nearest",StringComparison.Ordinal)?1:0;
        vistaFilm.SetFloat("_ContactJoin",split);vistaFilm.SetFloat("_OwnDepth14",nearest);
        float variant=job.mode switch{"path14"=>1f,"span14"=>2f,"hemi14"=>3f,"both14"=>4f,_=>0f};
        if(variant>0)vistaFilm.EnableKeyword("JX_PROBE_VISTA");else vistaFilm.DisableKeyword("JX_PROBE_VISTA");
        vistaFilm.SetFloat("_VerticalFilm14",variant);
        float horizon=variant>0?(variant>=3?.16f:0f):job.mode switch{
            "soft14"=>.26f,"verticalOnly"=>0f,_=>PowderContactMaterial.VistaHorizon};
        vistaFilm.SetFloat("_VistaHorizon",horizon);
        film.SetFloat("_OwnDepth14",nearest);underFilm.SetFloat("_OwnDepth14",nearest);
        underFilm.renderQueue=film.renderQueue+(job.mode.EndsWith("Back")?2:job.mode=="legacy"||job.mode=="nearest"?0:-2);
        sun.shadows=job.mode=="unlitSky"?LightShadows.None:LightShadows.Soft;
        Shader.SetGlobalFloat("_JXInspectSurface",job.mode=="clay"?1:0);
        Shader.SetGlobalFloat("_SnowProbe14",Array.IndexOf(new[]{"none","depth","geometry","normal","occlusion","grain"},job.mode));
        if(active!=view){
            Drop(true);phase=null;active=view;solids=new GameObject("Support "+view);
            triSolid=Load(Path.Combine(cache,(view=="needles"?"tree":view)+".solid"),solids,false,1);
            if(view=="needles")Forest();else SetupVolume(view);
        }
        long revision=lab=="eave"?0:File.GetLastWriteTimeUtc(Path.Combine(cache,job.phase,view+".pack")).Ticks;
        if(phase!=job.phase||lastGain!=job.gain||lab=="wind"||air||lastRevision!=revision){
            lastRevision=revision;
            Drop(false);coat=new GameObject("Frozen "+job.phase);air=null;
            triSnow=lab=="eave"?0:Load(Path.Combine(cache,job.phase,view+".pack"),coat,true,job.gain);
            if(view=="needles")RebuildTree(dir);else RefreshVolume(dir,job.gain,view);
            if(lab=="wind")Air(dir);
            phase=job.phase;lastGain=job.gain;
        }
        showGraph=volumes!=null&&job.mode!="oldGraph"&&job.mode!="bare"&&(job.hide&256)==0;
        volumes?.Enable(showGraph);
        opaqueOnly=job.mode=="solid";castSnow=job.mode!="noLayerShadow";
        solids.SetActive(job.mode!="snowOnly");
        if(tree)tree.SetActive(job.mode!="bare");
        coat.SetActive(job.mode!="bare");
        foreach(var entry in layers){
            bool replaced=showGraph&&(entry.Key==4||entry.Key==5);
            entry.Value.SetActive(!replaced&&(job.hide&(1<<entry.Key))==0);
            entry.Value.transform.GetChild(1).gameObject.SetActive(job.mode!="solid");
            entry.Value.transform.GetChild(0).GetComponent<MeshRenderer>().shadowCastingMode=
                job.mode=="noLayerShadow"||entry.Key==4||entry.Key==5||entry.Key==6?ShadowCastingMode.Off:ShadowCastingMode.On;
        }
    }
    public IEnumerator Run(){
        Initialise();
        var inbox=Path.Combine(root,"jobs");Directory.CreateDirectory(inbox);
        double idle=Time.realtimeSinceStartupAsDouble;
        FrameTiming[] ft=new FrameTiming[1];
        while(Time.realtimeSinceStartupAsDouble-idle<480){
            var files=Directory.GetFiles(inbox,"*.job");Array.Sort(files,StringComparer.Ordinal);
            if(files.Length==0){yield return new WaitForSecondsRealtime(.06f);continue;}
            string path=files[0];
            string id=Path.GetFileNameWithoutExtension(path);
            if(id=="stop"){File.Delete(path);break;}
            var job=JsonUtility.FromJson<Request>(File.ReadAllText(path));File.Delete(path);
            if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[a-zA-Z0-9_-]+$")||
               !System.Text.RegularExpressions.Regex.IsMatch(job.phase,@"^(dry|first|steady|squall|easing|deep|continued|settled)$"))throw new InvalidDataException(id);
            Stats st=new(){id=id,lab=job.lab,phase=job.phase,mode=job.mode,hide=job.hide,light=job.light,azimuth=job.azimuth,gain=job.gain};
            var watch=System.Diagnostics.Stopwatch.StartNew();
            Configure(job);st.load=watch.Elapsed.TotalMilliseconds;
            if(!string.IsNullOrEmpty(job.motion)){
                if(!Application.isBatchMode || job.lab!="tree" || job.view!="whorl" ||
                   (job.motion!="smaa" && job.motion!="previous" && job.motion!="current" &&
                    job.motion!="history" && job.motion!="reject" && job.motion!="variance" && job.motion!="filter" &&
                    job.motion!="arc4Short" && job.motion!="arc4Base" && job.motion!="arc4Long" &&
                    job.motion!="arc4Strong" && job.motion!="arc4Ring" &&
                    job.motion!="arc3Light" && job.motion!="arc3Lean" && job.motion!="arc3Base" &&
                    job.motion!="arc3Post" && job.motion!="arc3Fine" &&
                    job.motion!="arc2Mix" && job.motion!="arc2Reject" && job.motion!="arc2Hold" &&
                    job.motion!="arc2Crisp" && job.motion!="arc2Soft" && job.motion!="arc2Grain" &&
                    job.motion!="arc2Turn" && job.motion!="arcBase" && job.motion!="arcClamp" && job.motion!="arcPost" &&
                    job.motion!="arcJitter" && job.motion!="arcWeak" && job.motion!="arcStable" &&
                    job.motion!="light" && job.motion!="medium" && job.motion!="short" && job.motion!="neutral"))
                    throw new InvalidDataException("Invalid needle motion probe");
                string folder=Array.IndexOf(Environment.GetCommandLineArgs(),"-jxStage14")>=0
                    ?Path.Combine(output,"motion"):Path.Combine(root,"bench","motion");
                Directory.CreateDirectory(folder);
                var center=cam.transform.rotation;
                float angularStep=Mathf.Atan(2f*Mathf.Tan(cam.fieldOfView*Mathf.Deg2Rad*.5f)*.71f/rt.height)*Mathf.Rad2Deg;
                // Both passes visit the same poses. No temporal history
                // reset between directions and no branch/stock changes.
                for(int f=-18;f<=24;f++){
                    int offset=Mathf.Max(0,12-Mathf.Abs(12-f));
                    cam.transform.rotation=center*Quaternion.AngleAxis(angularStep*offset,Vector3.up);
                    yield return null;
                    if(f<0||f%2!=0||f==12)continue;
                    var bound=RenderTexture.active;RenderTexture.active=rt;
                    try{texture.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);}
                    finally{RenderTexture.active=bound;}
                    File.WriteAllBytes(Path.Combine(folder,job.motion+"-"+f+".png"),texture.EncodeToPNG());
                }
                cam.transform.rotation=center;
                Debug.Log("JOINT_MOTION "+job.motion+" step="+angularStep);
                idle=Time.realtimeSinceStartupAsDouble;
                continue;
            }
            for(int j=0;j<Mathf.Clamp(job.frames,2,30);j++){FrameTimingManager.CaptureFrameTimings();yield return null;}
            var prev=RenderTexture.active;RenderTexture.active=rt;
            texture.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);RenderTexture.active=prev;
            st.render=watch.Elapsed.TotalMilliseconds-st.load;
            st.gpuMs=FrameTimingManager.GetLatestTimings(1,ft)==1&&ft[0].gpuFrameTime>0?ft[0].gpuFrameTime:-1;
            st.allocated=Profiler.GetTotalAllocatedMemoryLong();st.driver=Profiler.GetAllocatedMemoryForGraphicsDriver();
            st.process=Profiler.GetTotalReservedMemoryLong();
            st.triangles=triSolid+triSnow+(showGraph?volumes.TriangleCount+(courtVisible?court.Faces:0):0);
            var raw=texture.GetRawTextureData<byte>();double sum=0,squares=0;int samples=0;
            for(int y=16;y<rt.height-16;y+=13)for(int x=16;x<rt.width-16;x+=13){
                float grey=raw[3*(y*rt.width+x)+1];sum+=grey;squares+=grey*grey;samples++;
            }
            st.deviation=(float)Math.Sqrt(Math.Max(0,squares/samples-Math.Pow(sum/samples,2)));
            st.visible=st.deviation>9&&st.triangles>0;
            if(!st.visible)Debug.LogWarning("CORE14 EMPTY "+id);
            if(id=="jx-twig-whorl"&&Environment.GetEnvironmentVariable("JX_TRACE_SPRIG")=="1")
                needles.TraceCrowns(cam,Path.Combine(output,id+".bin"));
            File.WriteAllBytes(Path.Combine(output,id+".png"),texture.EncodeToPNG());
            st.total=watch.Elapsed.TotalMilliseconds;st.encode=st.total-st.render-st.load;
            File.WriteAllText(Path.Combine(output,id+".json"),JsonUtility.ToJson(st));
            Debug.Log("CORE14 FRAME "+id+" "+st.total);
            idle=Time.realtimeSinceStartupAsDouble;
        }
        if(Application.isBatchMode && needles!=null && Environment.GetEnvironmentVariable("JX_RETIRE14")=="1"){
            var trial=needles.ProbeRetirement(cam,Path.Combine(root,"bench","bond-retire"));
            while(trial.MoveNext())yield return trial.Current;
        }
        Drop(true);cam.targetTexture=null;rt.Release();Destroy(rt);Destroy(texture);
        foreach(var a in fixedAssets)if(a)Destroy(a);
        Debug.Log("CORE14 DONE");UnityEditor.EditorApplication.Exit(0);
    }
}
}
#endif