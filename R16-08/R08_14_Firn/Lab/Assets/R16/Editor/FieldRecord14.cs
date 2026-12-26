using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Profiling;
using JianXiu.R16;
using JianXiu.Snow;

internal static class FieldRecord14 {
    internal const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    internal static object Get(object obj,string field){
        var m=obj.GetType().GetField(field,Flags)??throw new MissingFieldException(obj.GetType().Name,field);
        return m.GetValue(obj);
    }
    [Serializable] internal class Weather {
        public string phase;
        public float incident,elapsed,speed,rate,clock,blend;
        public Vector2 drift;
        public double age;
        public uint seed;
        public int tick,pendingGroups,version=2;
        public string gpu;
        public long memory,graphics;
        public Vector3 tree;
    }
    internal static bool Recording=>Array.IndexOf(Environment.GetCommandLineArgs(),"-record14")>=0;
    internal static string Folder(string parent,string phase){
        var p=Path.Combine(parent,phase);
        Directory.CreateDirectory(p);return p;
    }
    // Synchronous editor capture: the hash, raw state and PNG export never
    // overlap. Reuse a single managed page across the entire camera matrix.
    static readonly byte[] page14=new byte[1048576];
    internal static void WriteNativePng(string path,Texture2D texture){
        using var encoded=ImageConversion.EncodeNativeArrayToPNG(texture.GetRawTextureData<byte>(),
            texture.graphicsFormat,(uint)texture.width,(uint)texture.height);
        if(!encoded.IsCreated || encoded.Length<8)throw new IOException("PNG encoding failed: "+path);
        using var output=NewPage14(path);
        for(int at=0;at<encoded.Length;){
            int n=Math.Min(page14.Length,encoded.Length-at);
            Unity.Collections.NativeArray<byte>.Copy(encoded,at,page14,0,n);
            output.Write(page14,0,n);
            at+=n;
        }
    }
    // Verified captures may share an NTFS file. A new recording must
    // detach its own name before writing, never truncate a sibling.
    static FileStream NewPage14(string path){
        if(File.Exists(path))File.Delete(path);
        return new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
    }
    static void Dump(string path,ComputeBuffer b){
        using var s=NewPage14(path);
        for(int i=0;i<b.count;){
            int n=Math.Min(b.count-i,page14.Length/b.stride);
            var t=AsyncGPUReadback.Request(b,n*b.stride,i*b.stride);
            t.WaitForCompletion();
            if(t.hasError)throw new IOException(path);
            Unity.Collections.NativeArray<byte>.Copy(t.GetData<byte>(),0,page14,0,n*b.stride);
            s.Write(page14,0,n*b.stride);i+=n;
        }
    }
    static void Save(object source,string folder,params string[] fields){
        foreach(var f in fields)Dump(Path.Combine(folder,f+".bin"),(ComputeBuffer)Get(source,f));
    }
    // Hash only published physical buffers. Including the visible mesh would make
    // this test sensitive to frustum selection, which is exactly what must vary.
    internal static string StockHash(SnowRegion region,string destination=null){
        object body=Get(region,"catchment"),fine=Get(body,"transport");
        using var sha=System.Security.Cryptography.SHA256.Create();
        // One bounded staging allocation for the four published buffers.
        // On the first pass, hash exactly the bytes being saved. The second
        // hash still reads fresh GPU state after the camera sweep.
        var staging=new Unity.Collections.NativeArray<byte>(page14.Length,
            Unity.Collections.Allocator.Persistent,Unity.Collections.NativeArrayOptions.UninitializedMemory);
        try{
            foreach(string field in new[]{"current","ageClasses","deviation","previousLeaves"}){
                var b=(ComputeBuffer)Get(field=="current"||field=="ageClasses"?body:fine,field);
                using var output=destination==null?null:NewPage14(Path.Combine(destination,field+".bin"));
                for(int i=0;i<b.count;){
                    int n=Math.Min(b.count-i,page14.Length/b.stride);
                    int bytes=n*b.stride;
                    var t=AsyncGPUReadback.RequestIntoNativeArray(ref staging,b,bytes,i*b.stride);
                    t.WaitForCompletion();
                    if(t.hasError)throw new IOException("stock hash "+field);
                    Unity.Collections.NativeArray<byte>.Copy(staging,0,page14,0,bytes);
                    output?.Write(page14,0,bytes);
                    sha.TransformBlock(page14,0,bytes,page14,0);
                    i+=n;
                }
            }
        }finally{staging.Dispose();}
        sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
        return BitConverter.ToString(sha.Hash).Replace("-","");
    }
    internal static void LiveSample(GalleryWeather g,SnowRegion region,string phase,ParticleSystem ps){
        var body=Get(region,"catchment");
        var t=Get(body,"transport");
        t.GetType().GetMethod("TimberTotals14",Flags).Invoke(t,null);
        int tick=Convert.ToInt32(Get(t,"contactTick"));
        int publish=Convert.ToInt32(Get(body,"livePublications"));
        int submit=Convert.ToInt32(Get(body,"liveSubmissions"));
        if(publish<tick||submit<=0||g.source.productionObjects!=11680||!g.source.eye.isActiveAndEnabled)
            throw new InvalidOperationException("MPM or camera out of step");
        Debug.Log($"HALL_LIVE {phase} frame={Time.frameCount} tick={tick} builds={publish} draws={submit} parts={g.source.productionObjects} air={ps.particleCount} snow={region.Triangles}");
    }
    internal static void Climate(StormAir air,SnowRegion region,string folder,string phase,ParticleSystem ps,bool saved=false){
        var path=Folder(folder,phase);
        object body=Get(region,"catchment"),fine=Get(body,"transport"),valley=Get(air,"valley");
        var w=new Weather{phase=phase,incident=(float)region.Domain.IncidentDepth,drift=region.drift,
            speed=region.ReferenceSettlingSpeed,rate=region.metresPerSecond,elapsed=(float)Get(region,"elapsed"),
            tick=Convert.ToInt32(Get(fine,"sequence")),clock=Time.time,seed=ps.randomSeed,
            gpu=SystemInfo.graphicsDeviceName,memory=Profiler.GetTotalAllocatedMemoryLong(),
            graphics=Profiler.GetAllocatedMemoryForGraphicsDriver()};
        w.blend=Mathf.Clamp01(w.elapsed/.1f);
        if(!saved){Save(body,path,"current","ageClasses");Save(fine,path,"deviation","previousLeaves");}
        fine.GetType().GetMethod("Airborne",Flags).Invoke(fine,new object[]{Path.Combine(path,"fragments.bin")});
        var particles=new ParticleSystem.Particle[ps.particleCount];
        int n=ps.GetParticles(particles);
        using(var file=new BinaryWriter(File.Create(Path.Combine(path,"air.bin")))){
            for(int i=0;i<n;i++){
                var p=particles[i];var x=p.position;var v=p.velocity;
                file.Write(x.x);file.Write(x.y);file.Write(x.z);file.Write(v.x);file.Write(v.y);file.Write(v.z);
                file.Write(p.remainingLifetime);file.Write(p.startSize);file.Write(p.randomSeed);
            }
        }
        if(valley!=null){
            var forest=Get(valley,"Canopy");
            forest.GetType().GetMethod("Audit",Flags).Invoke(forest,new object[]{Path.Combine(folder,"canopy.csv"),phase,(double)w.incident});
        }
        File.WriteAllText(Path.Combine(path,"weather.json"),JsonUtility.ToJson(w));
        Debug.Log($"SNOW_CLIMATE_PHASE {phase} input={w.incident:F5} particles={n} playing={ps.isPlaying} emitting={ps.emission.rateOverTime.constant} valley={valley!=null} memory={w.memory>>20} driver={w.graphics>>20}");
    }
    internal static void Record(StormAir air,SnowRegion region,string folder,string phase,ParticleSystem ps){
        var path=Folder(folder,phase);
        object body=Get(region,"catchment"),fine=Get(body,"transport"),valley=Get(air,"valley"),
            forest=Get(valley,"Canopy"),floor=Get(forest,"ground");
        var w=new Weather{phase=phase,incident=(float)region.Domain.IncidentDepth,drift=region.drift,
            speed=region.ReferenceSettlingSpeed,rate=region.metresPerSecond,age=(double)Get(forest,"age"),elapsed=(float)Get(region,"elapsed"),
            tick=Convert.ToInt32(Get(fine,"sequence")),pendingGroups=(int)Get(body,"stagedGroups"),clock=Time.time,seed=ps.randomSeed,
            gpu=SystemInfo.graphicsDeviceName,memory=Profiler.GetTotalAllocatedMemoryLong(),
            graphics=Profiler.GetAllocatedMemoryForGraphicsDriver(),tree=air.TreeTarget};
        w.blend=Mathf.Clamp01(w.elapsed/.1f);
        Save(body,path,"current","ageClasses","flow");Save(fine,path,"deviation","previousLeaves");
        Save(forest,path,"storage","remainder","ejected");
        Save(floor,path,"mass","carry","loss","packets");
        if(phase=="dry"){
            Save(forest,folder,"branch","areas","rest","forest");
            Save(floor,folder,"soil","axis");
            var m=(Mesh)Get(valley,"stems");
            using var log=new BinaryWriter(File.Create(Path.Combine(folder,"trunks.bin")));
            var vv=m.vertices;var nn=m.normals;var uv=m.uv;var idx=m.triangles;
            log.Write(vv.Length);log.Write(idx.Length);
            for(int j=0;j<vv.Length;j++){
                var a=vv[j];var b=nn[j];
                log.Write(a.x);log.Write(a.y);log.Write(a.z);
                log.Write(b.x);log.Write(b.y);log.Write(b.z);
                log.Write(uv[j].x);log.Write(uv[j].y);
            }
            foreach(int i in idx)log.Write(i);
        }
        var particles=new ParticleSystem.Particle[ps.particleCount];
        int n=ps.GetParticles(particles);
        using(var file=new BinaryWriter(File.Create(Path.Combine(path,"air.bin")))){
            for(int i=0;i<n;i++){
                var p=particles[i];var x=p.position;var v=p.velocity;
                file.Write(x.x);file.Write(x.y);file.Write(x.z);file.Write(v.x);file.Write(v.y);file.Write(v.z);
                file.Write(p.remainingLifetime);file.Write(p.startSize);file.Write(p.randomSeed);
            }
        }
        forest.GetType().GetMethod("Audit",Flags).Invoke(forest,new object[]{Path.Combine(folder,"canopy.csv"),phase,(double)w.incident});
        File.WriteAllText(Path.Combine(path,"weather.json"),JsonUtility.ToJson(w,true));
        Debug.Log("FIELD_RECORD "+phase+" "+w.incident+" "+w.age);
    }
    [Serializable] internal class Lens {
        public Vector3 location;
        public Quaternion rotation;
        public float fov;
        public int mask;
        public Matrix4x4 vp;
    }
    internal static void Slice(StormAir air,SnowRegion r,Camera cam,string folder,string phase,string view){
        var path=Folder(Path.Combine(folder,phase),view);
        var body=Get(r,"catchment");var photo=Get(body,"photo");
        int mask=(int)photo.GetType().GetProperty("ActiveMask",Flags).GetValue(photo);
        var eye=new Lens {location=cam.transform.position,rotation=cam.transform.rotation,fov=cam.fieldOfView,
            vp=cam.nonJitteredProjectionMatrix*cam.worldToCameraMatrix,mask=mask};
        File.WriteAllText(Path.Combine(path,"view.json"),JsonUtility.ToJson(eye));
        if(view=="needles"){
            var forest=Get(Get(air,"valley"),"Canopy");
            Save(forest,path,"close");return;
        }
        if(view=="wide"||phase=="dry")return;
        var lo=view=="steps"?new Vector3(-8.5f,-.2f,-10.7f):view=="edge"?new Vector3(6.6f,7.8f,-4.7f):new Vector3(6.5f,.5f,-1.7f);
        var hi=view=="steps"?new Vector3(8.5f,1.9f,-5.27f):view=="edge"?new Vector3(8.8f,9.9f,-.23f):new Vector3(10,2.4f,3.8f);
        var cs=Resources.Load<ComputeShader>("ContinuousSnow/Extract14");
        var k=cs.FindKernel("Sample");
        const int cap=262144;
        using var output=new ComputeBuffer(cap*28,4,ComputeBufferType.Raw);
        using var hits=new ComputeBuffer(1,4);
        cs.SetBuffer(k,"Hits",hits);cs.SetBuffer(k,"Output",output);cs.SetVector("Lo",lo);cs.SetVector("Hi",hi);
        int[] counter=new int[1];
        foreach(var name in new[]{"main","vista","eaves","backing","returns","seats","details","photo"}){
            if(name=="photo"&&mask==0)continue;
            var surface=name=="main"?body:Get(body,name);if(surface==null)continue;
            bool small=name=="details";
            var args=(GraphicsBuffer)Get(surface,small?"ranges":"args");
            var cmd=new GraphicsBuffer.IndirectDrawIndexedArgs[args.count];args.GetData(cmd);
            var v=(GraphicsBuffer)Get(surface,"vertices");
            cs.SetBuffer(k,"V",v);
            cs.SetBuffer(k,"I",small?(GraphicsBuffer)Get(body,"indicesLive"):(GraphicsBuffer)Get(surface,name=="main"?"indicesLive":"indices"));
            cs.SetInt("ShortVertex",small?1:0);
            using var s=File.Create(Path.Combine(path,name+".tri"));
            foreach(var draw in cmd){
                if(draw.instanceCount==0)continue;
                if(draw.indexCountPerInstance%3!=0||draw.baseVertexIndex!=0)throw new InvalidDataException(name);
                for(int at=0;at<draw.indexCountPerInstance/3;at+=cap){
                    int len=Math.Min(cap,(int)draw.indexCountPerInstance/3-at);
                    cs.SetInt("Start",(int)draw.startIndex+3*at);cs.SetInt("Count",len);
                    counter[0]=0;hits.SetData(counter);
                    cs.Dispatch(k,(len+127)/128,1,1);hits.GetData(counter);
                    if(counter[0]==0)continue;
                    var request=AsyncGPUReadback.Request(output,112*counter[0],0);
                    request.WaitForCompletion();if(request.hasError)throw new IOException(name);
                    s.Write(request.GetData<byte>().ToArray());
                }
            }
        }
        Debug.Log("FIELD_SLICE "+phase+" "+view+" zone "+mask);
    }
}