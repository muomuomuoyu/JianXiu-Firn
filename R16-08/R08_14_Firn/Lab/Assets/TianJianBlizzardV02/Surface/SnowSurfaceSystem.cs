using System;
using System.Collections.Generic;
using UnityEngine;

namespace TianJian.BlizzardV02
{
    public enum SnowStampShape { Foot, Palm, Knee, Body, Blade, Impact, Heat, Circle, Capsule }

    // The CPU owns the sparse four-channel pages. Only the near working set occupies GPU slices.
    // Encoding is identical for the shader, contact queries and the inspector preview.
    [DisallowMultipleComponent]
    public sealed class SnowSurfaceSystem : MonoBehaviour
    {
        public const float TileSize = 3f, HeightStep = 0.125f;
        const int TableSize = 128, MaxArchivePages = 256, CpuPixelBudget = 32*1024*1024;
        public bool pauseRecovery;
        // The data page uses alpha for heat. Produce an opaque preview only while the UI reads it.
        public Texture DebugTexture
        {
            get
            {
                if (debugPage==null || resolution<=0) return null;
                const int size=80;
                if (!preview)
                {
                    preview=new Texture2D(size,size,TextureFormat.RGBA32,false,true)
                        {name="Snow state preview",filterMode=FilterMode.Point};
                    previewPixels=new Color32[size*size];
                }
                if (Time.unscaledTime<nextPreview) return preview;
                nextPreview=Time.unscaledTime+.15f;
                float elapsed=recovery-debugPage.clock;
                for (int j=0;j<size;j++) for (int i=0;i<size;i++)
                {
                    int u=1+i*resolution/size,v=1+j*resolution/size;
                    var value=Decode(debugPage.pixels[v*(resolution+2)+u],elapsed);
                    previewPixels[j*size+i]=new Color32(Byte(Mathf.Max(value.x,value.w)),
                        Byte(value.y),Byte(Mathf.Max(value.z,value.w)),255);
                }
                preview.SetPixelData(previewPixels,0); preview.Apply(false,false);
                return preview;
            }
        }
        public int PageCount => pages.Count;
        public static SnowSurfaceSystem Active { get; private set; }
        readonly Dictionary<Vector4IntKey, Page> pages = new();
        readonly List<Vector4IntKey> expired = new();
        readonly List<Page> candidates = new();
        readonly Vector4[] keys = new Vector4[TableSize], info = new Vector4[TableSize];
        readonly Stack<Color32[]> freePixels = new();
        Page[] slots;
        int resolution, archiveCapacity, quality = -1;
        float recovery, nextRefresh;
        bool mappingDirty;
        Texture2DArray array;
        Texture2D upload,preview;
        Color32[] previewPixels;
        Page debugPage;
        float nextPreview;
        WeatherManager manager;

        readonly struct Vector4IntKey : IEquatable<Vector4IntKey>
        {
            public readonly int x, z, h, id;
            public Vector4IntKey(int x, int z, int h, int id)
            { this.x=x; this.z=z; this.h=h; this.id=id; }
            public bool Equals(Vector4IntKey o) => x==o.x && z==o.z && h==o.h && id==o.id;
            public override bool Equals(object obj) => obj is Vector4IntKey other && Equals(other);
            public override int GetHashCode() => unchecked(x*73856093 ^ z*19349663 ^ h*83492791 ^ id);
            public int Bucket => unchecked(x*17 + z*31 + h*13 + id*7) & (TableSize-1);
        }
        sealed class Page
        {
            public Vector4IntKey key;
            public Color32[] pixels;
            public float clock, touched, distance;
            public int slot = -1, minU, maxU, minV, maxV;
            public bool dirty;
        }

        void OnEnable() { manager=GetComponent<WeatherManager>(); Active=this; }
        void OnDisable()
        {
            if (Active==this) { Active=null; Shader.SetGlobalFloat("_TJSnowReady",0); }
            ReleaseGPU();
            if (preview) Destroy(preview);
            preview=null; previewPixels=null; debugPage=null;
            pages.Clear(); freePixels.Clear(); quality=-1; recovery=0;
        }
        void ReleaseGPU()
        {
            if (array) Destroy(array);
            if (upload) Destroy(upload);
            array=null; upload=null;
        }
        void Configure()
        {
            int q=Mathf.Clamp(manager.Quality,0,2);
            if (q==quality) return;
            int old=resolution;
            quality=q;
            resolution= q==2 ? 256 : q==1 ? 128 : 64;
            int width=resolution+2;
            // Reserve room for the eight reusable pixel buffers within the same 32 MiB budget.
            archiveCapacity=Mathf.Min(MaxArchivePages,CpuPixelBudget/(width*width*4)-8);
            while (pages.Count>archiveCapacity) EvictOldest();
            ReleaseGPU();
            slots=new Page[q==2 ? 48 : q==1 ? 32 : 16];
            array=new Texture2DArray(width,width,slots.Length,TextureFormat.RGBA32,false,true)
                {name="Snow interaction tiles",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            array.Apply(false,true);
            upload=new Texture2D(width,width,TextureFormat.RGBA32,false,true)
                {name="Snow interaction page",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            freePixels.Clear();
            foreach (Page page in pages.Values)
            {
                var resized=new Color32[width*width];
                int minU=Mathf.Max(0,Mathf.FloorToInt((page.minU-1f)*resolution/old));
                int minV=Mathf.Max(0,Mathf.FloorToInt((page.minV-1f)*resolution/old));
                int maxU=Mathf.Min(width-1,Mathf.CeilToInt((page.maxU+1f)*resolution/old)+1);
                int maxV=Mathf.Min(width-1,Mathf.CeilToInt((page.maxV+1f)*resolution/old)+1);
                for (int j=minV;j<=maxV;j++)
                    for (int i=minU;i<=maxU;i++)
                    {
                        int u=Mathf.Clamp(Mathf.RoundToInt((i-.5f)*old/resolution+.5f),0,old+1);
                        int v=Mathf.Clamp(Mathf.RoundToInt((j-.5f)*old/resolution+.5f),0,old+1);
                        resized[j*width+i]=page.pixels[v*(old+2)+u];
                    }
                page.pixels=resized; page.slot=-1; page.dirty=true;
                page.minU=minU; page.maxU=maxU; page.minV=minV; page.maxV=maxV;
            }
            Shader.SetGlobalTexture("_TJSnowPages",array);
            Shader.SetGlobalFloat("_TJSnowPixels",resolution);
            mappingDirty=true; nextRefresh=0;
        }
        void LateUpdate()
        {
            if (Active!=this || !manager || !manager.Profile) return;
            Configure();
            var profile=manager.Profile;
            Vector3 eye=manager.Focus ? manager.Focus.position : transform.position;
            Vector3 wind=manager.WindAt(eye);
            // Integrate snowfall over time so archived pages experience the same storms on re-entry.
            if (!pauseRecovery)
                recovery+=Time.deltaTime*(Mathf.Clamp01(profile.snowfall*profile.intensity)
                    + Mathf.Clamp01(wind.magnitude/25f)*.075f)/Mathf.Max(.1f,profile.recoverySeconds);
            Shader.SetGlobalFloat("_TJSnowClock",recovery);
            Shader.SetGlobalFloat("_TJSnowAmount",Mathf.Clamp01(manager.Accumulation));
            Shader.SetGlobalFloat("_TJSnowThickness",Mathf.Max(0,profile.thickness));
            Shader.SetGlobalVector("_TJSnowFocus",eye);
            Shader.SetGlobalFloat("_TJSnowGeomRange",Range());
            Shader.SetGlobalFloat("_TJSnowSubdivision",quality==2 ? 48 : quality==1 ? 12 : 1);
            Shader.SetGlobalFloat("_TJSnowReady",1);
            if (Time.unscaledTime>=nextRefresh)
            {
                nextRefresh=Time.unscaledTime+(quality==0 ? .4f : .2f);
                RefreshWorkingSet(eye);
            }
            foreach (Page p in slots) if (p!=null && p.dirty) Upload(p);
            if (mappingDirty) PublishTable();
        }
        float Range() => Mathf.Max(2f,manager.Profile.interactionRange)*(quality==0 ? .6f : quality==1 ? .8f : 1f);
        static int ComparePages(Page a, Page b)
        {
            int byDistance=a.distance.CompareTo(b.distance);
            return byDistance!=0 ? byDistance : b.touched.CompareTo(a.touched);
        }
        void RefreshWorkingSet(Vector3 eye)
        {
            expired.Clear(); candidates.Clear();
            float range=Range()+TileSize;
            foreach (var entry in pages)
            {
                var p=entry.Value;
                if (recovery-p.clock>1.6f) { expired.Add(entry.Key); continue; }
                Vector3 centre=new((p.key.x+.5f)*TileSize,(p.key.h+.5f)*HeightStep,(p.key.z+.5f)*TileSize);
                p.distance=(centre-eye).sqrMagnitude;
                if (p.distance<=range*range) candidates.Add(p);
                else Detach(p);
            }
            foreach (var key in expired) Remove(key);
            candidates.Sort(ComparePages);
            for (int i=slots.Length;i<candidates.Count;i++) Detach(candidates[i]);
            int free=0;
            for (int i=0;i<Mathf.Min(candidates.Count,slots.Length);i++)
            {
                var p=candidates[i];
                if (p.slot>=0) continue;
                while (free<slots.Length && slots[free]!=null) free++;
                if (free==slots.Length) break;
                p.slot=free; slots[free]=p; p.dirty=true; mappingDirty=true;
            }
        }
        void Detach(Page p)
        {
            if (p.slot<0) return;
            slots[p.slot]=null; p.slot=-1; mappingDirty=true;
        }
        void Remove(Vector4IntKey key)
        {
            var p=pages[key]; Detach(p); pages.Remove(key);
            if (debugPage==p) debugPage=null;
            if (freePixels.Count<8) freePixels.Push(p.pixels);
        }
        void EvictOldest()
        {
            Page oldest=null;
            foreach (var test in pages.Values)
                if (oldest==null || (test.slot<0 && oldest.slot>=0) ||
                    ((test.slot<0)==(oldest.slot<0) && test.touched<oldest.touched)) oldest=test;
            if (oldest!=null) Remove(oldest.key);
        }
        void PublishTable()
        {
            Array.Clear(keys,0,keys.Length);
            foreach (Page p in slots)
            {
                if (p==null) continue;
                var k=p.key; int bucket=k.Bucket;
                while (keys[bucket].w!=0) bucket=(bucket+1)&(TableSize-1);
                keys[bucket]=new Vector4(k.x,k.z,k.h,k.id);
                info[bucket]=new Vector4(p.slot,p.clock,0,0);
            }
            Shader.SetGlobalVectorArray("_TJSnowKeys",keys);
            Shader.SetGlobalVectorArray("_TJSnowTileInfo",info);
            mappingDirty=false;
        }
        void Upload(Page p)
        {
            upload.SetPixelData(p.pixels,0); upload.Apply(false,false);
            Graphics.CopyTexture(upload,0,0,array,p.slot,0); p.dirty=false;
        }
        static byte Byte(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp01(value)*255);
        static Vector4 Decode(Color32 c,float elapsed) => new(
            Mathf.Max(0,c.r/255f-elapsed),Mathf.Max(0,c.g/255f-elapsed*.68f),
            Mathf.Max(0,c.b/255f-elapsed*1.35f),Mathf.Max(0,c.a/255f-elapsed));
        public Vector4 SampleState(SnowReceiver receiver, Vector3 point)
        {
            if (!receiver || resolution<=0) return Vector4.zero;
            int x=Mathf.FloorToInt(point.x/TileSize),z=Mathf.FloorToInt(point.z/TileSize);
            var key=new Vector4IntKey(x,z,HeightKey(point.y),receiver.SurfaceId);
            if (!pages.TryGetValue(key,out Page p)) return Vector4.zero;
            int u=Mathf.Clamp(Mathf.FloorToInt((point.x/TileSize-x)*resolution)+1,0,resolution+1);
            int v=Mathf.Clamp(Mathf.FloorToInt((point.z/TileSize-z)*resolution)+1,0,resolution+1);
            return Decode(p.pixels[v*(resolution+2)+u],recovery-p.clock);
        }
        static int HeightKey(float worldY) => Mathf.FloorToInt((worldY+.001f)/HeightStep);
        public void ClearState()
        {
            pages.Clear(); freePixels.Clear();
            debugPage=null;
            if (slots!=null) Array.Clear(slots,0,slots.Length);
            if (upload) { upload.SetPixelData(new Color32[(resolution+2)*(resolution+2)],0); upload.Apply(false,false); }
            mappingDirty=true;
            if (slots!=null) PublishTable();
        }
        Page Writable(Vector4IntKey key)
        {
            if (!pages.TryGetValue(key,out var p))
            {
                if (pages.Count>=archiveCapacity) EvictOldest();
                int n=resolution+2;
                var buffer=freePixels.Count>0 ? freePixels.Pop() : new Color32[n*n];
                Array.Clear(buffer,0,buffer.Length);
                p=new Page { key=key,pixels=buffer,clock=recovery,minU=n,minV=n,maxU=-1,maxV=-1 };
                pages.Add(key,p); nextRefresh=0;
            }
            // Accumulate sub-byte recovery in the page clock, even for continuously stamped pages.
            float elapsed=recovery-p.clock;
            if (elapsed>=1f/128)
            {
                int stride=resolution+2;
                for (int v=p.minV;v<=p.maxV;v++) for (int u=p.minU;u<=p.maxU;u++)
                {
                    int i=v*stride+u;
                    Color32 c=p.pixels[i];
                    if ((c.r|c.g|c.b|c.a)==0) continue;
                    var value=Decode(c,elapsed);
                    p.pixels[i]=new Color32(Byte(value.x),Byte(value.y),Byte(value.z),Byte(value.w));
                }
                p.clock=recovery; mappingDirty=true;
            }
            p.touched=Time.unscaledTime; p.dirty=true; debugPage=p;
            return p;
        }
        // size is full width/length in metres; point is the underlying collider hit.
        public bool Stamp(SnowReceiver receiver,Vector3 point,Vector3 normal,Vector3 forward,Vector2 size,float pressure,SnowStampShape shape)
        {
            if (!manager || !manager.Profile || !receiver || normal.y<.2f || pressure<=0 ||
                size.x<=0 || size.y<=0 || !receiver.TryDepth(point,normal,out float depth)) return false;
            Configure();
            if (manager.Focus && (point-manager.Focus.position).sqrMagnitude>Range()*Range()) return false;
            Vector3 along=Vector3.ProjectOnPlane(forward,normal).normalized;
            if (along.sqrMagnitude<.5f) along=Vector3.ProjectOnPlane(Vector3.forward,normal).normalized;
            Vector3 across=Vector3.Cross(normal,along).normalized;
            size=Vector2.Min(size,new Vector2(8,8))*.5f;
            float radius=size.magnitude*1.57f+TileSize/resolution;
            // Strength is a fraction of the undisturbed bed. Revisiting a planted sole must not deepen it again.
            float initialDepth=receiver.BaseDepth(point,normal);
            float strength=shape==SnowStampShape.Heat ? Mathf.Clamp01(pressure) :
                Mathf.Clamp01(pressure*Mathf.Max(.001f,manager.Profile.footprintDepth)/Mathf.Max(.012f,initialDepth));
            if(shape==SnowStampShape.Foot) strength=Mathf.Min(.73f,strength*.82f);
            int minX=Mathf.FloorToInt((point.x-radius)/TileSize),maxX=Mathf.FloorToInt((point.x+radius)/TileSize);
            int minZ=Mathf.FloorToInt((point.z-radius)/TileSize),maxZ=Mathf.FloorToInt((point.z+radius)/TileSize);
            bool painted=false;
            for (int z=minZ;z<=maxZ;z++) for (int x=minX;x<=maxX;x++)
            {
                int n=resolution+2;
                float step=TileSize/resolution;
                float originX=x*TileSize-.5f*step,originZ=z*TileSize-.5f*step;
                int x0=Mathf.Clamp(Mathf.CeilToInt((point.x-radius-originX)/step),0,n-1);
                int x1=Mathf.Clamp(Mathf.FloorToInt((point.x+radius-originX)/step),0,n-1);
                int z0=Mathf.Clamp(Mathf.CeilToInt((point.z-radius-originZ)/step),0,n-1);
                int z1=Mathf.Clamp(Mathf.FloorToInt((point.z+radius-originZ)/step),0,n-1);
                Page current=null;
                for (int j=z0;j<=z1;j++) for (int i=x0;i<=x1;i++)
                {
                    float dx=originX+i*step-point.x,dz=originZ+j*step-point.z;
                    float dy=-(dx*normal.x+dz*normal.z)/normal.y;
                    Vector3 delta=new(dx,dy,dz);
                    float u=Vector3.Dot(delta,across)/size.x,v=Vector3.Dot(delta,along)/size.y;
                    float d=ShapeDistance(shape,u,v);
                    if (d>=1.55f) continue;
                    float weight=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.70f,1.065f,d));
                    float rim=1-Mathf.SmoothStep(0,1,Mathf.Clamp01(Mathf.Abs(d-1.09f)/.32f));
                    float packing=weight;
                    if(shape==SnowStampShape.Foot)
                    {
                        weight=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.32f,1.19f,d));
                        // Load transfers along the outside edge of the sole even below the arch.
                        // Keep the tread in the compressed surface rather than cutting bands into the bed.
                        float arch=Mathf.Exp(-7.5f*(v+.12f)*(v+.12f))*
                                   Mathf.Lerp(.25f,1,Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.65f,.7f,u)));
                        weight*=1f-.105f*arch;
                        packing=weight;
                        rim=.43f*(1-Mathf.SmoothStep(0,1,Mathf.Clamp01(Mathf.Abs(d-1.18f)/.40f)));
                        rim*=.67f+.33f*Mathf.Clamp01(Mathf.Abs(v)+.15f*u);
                        if(quality>0)
                        {
                            float tread=Mathf.Cos((v+.17f*Mathf.Abs(u-.12f))*21f);
                            float groove=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.38f,.94f,tread));
                            float interior=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.20f,.75f,d));
                            packing*=1-.075f*groove*interior;
                            weight*=1-.012f*groove*interior;
                        }
                    }
                    rim*=strength;
                    if(weight<=0 && rim<=0) continue;
                    if (shape==SnowStampShape.Heat && weight<=0) continue;
                    float height=point.y+dy;
                    int lo=HeightKey(height-.022f),hi=HeightKey(height+.022f);
                    for (int h=lo;h<=hi;h++)
                    {
                        if (current==null || current.key.h!=h) current=Writable(new Vector4IntKey(x,z,h,receiver.SurfaceId));
                        int idx=j*n+i;
                        var c=current.pixels[idx];
                        if (shape==SnowStampShape.Heat) c.a=Math.Max(c.a,Byte(weight*strength));
                        else
                        {
                            c.r=Math.Max(c.r,Byte(weight*strength));
                            c.g=Math.Max(c.g,Byte(packing*Mathf.Sqrt(strength)));
                            c.b=Math.Max(Byte(c.b/255f*(1-.89f*weight)),Byte(rim));
                        }
                        current.pixels[idx]=c; painted=true;
                        if (i<current.minU) current.minU=i;
                        if (i>current.maxU) current.maxU=i;
                        if (j<current.minV) current.minV=j;
                        if (j>current.maxV) current.maxV=j;
                    }
                }
            }
            return painted;
        }
        static float Oval(float u,float v) => Mathf.Sqrt(u*u+v*v);
        static float ShapeDistance(SnowStampShape shape,float u,float v)
        {
            switch (shape)
            {
                case SnowStampShape.Foot:
                    // Continuous shoe outline with a squared rounded heel, narrow waist and radiused toe.
                    float width=.85f+.14f*Mathf.Exp(-6.3f*(v-.38f)*(v-.38f))-.12f*Mathf.Exp(-9.8f*(v+.19f)*(v+.19f));
                    float side=Mathf.Abs(u-.037f*(v+.2f))/width;
                    float tip=Mathf.Max(0,(v-.54f)/.46f);
                    float heel=Mathf.Max(0,(-v-.73f)/.27f);
                    return Mathf.Sqrt(side*side+tip*tip+heel*heel);
                case SnowStampShape.Palm:
                    float palm=Oval(u/.79f,(v+.26f)/.65f);
                    for (int k=0;k<4;k++)
                        palm=Mathf.Min(palm,Oval((u-(k-1.5f)*.36f)/.18f,(v-.40f)/(.55f-.06f*Mathf.Abs(k-1.5f))));
                    return Mathf.Min(palm,Oval((u+.78f)/.21f,(v-.03f)/.42f));
                case SnowStampShape.Capsule:
                case SnowStampShape.Blade: return Oval(u,Mathf.Max(0,Mathf.Abs(v)-.68f)/.32f);
                case SnowStampShape.Body: return Oval(u*(1+.11f*Mathf.Sin(6*v)),v);
                case SnowStampShape.Impact: return Oval(u,v)*(1+.09f*Mathf.Sin(7*Mathf.Atan2(v,u)));
                default: return Oval(u,v);
            }
        }
    }
}
