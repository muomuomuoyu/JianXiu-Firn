using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.R16 {
    // A curved bough, main leader and six woody forks per shoot.
    // Close geometry reads the original canopy ledger and does not intercept snow twice.
    internal sealed class NeedleGeometry : IDisposable {
        internal const int Trees=3;
        readonly int capacity;
        const int PerTree=165*8,PerSpray=8,BladesPerShoot=825;
        // Match shootStart14. More insertions on the long current shoot,
        // fewer on old wood and the shorter terminal forks.
        // A triple uses three root corners and three tips. Two staggered
        // triples can grow from the same wood section in nine vertices.
        static readonly int[] BladeCount={60,168,120,120,102,99,78,78};
        static readonly int[] DoubleRings={10,28,20,20,16,16,12,12};
        // Three distinct sides of a helical stem section support three tips. Batches use
        // a base vertex so only one local UInt16 topology is needed on CPU.
        const int WoodAndLeaves=12*PerSpray+1248, Caps=4, Sides=8, Bands=8, Shell=2+Sides*Bands;
        const int JointStart=WoodAndLeaves+Caps*Shell, PerShoot=JointStart+7*6;
        readonly ComputeShader cs;
        readonly int k,fit,join,coverage;
        readonly Mesh[] mesh=new Mesh[Trees];
        readonly MeshRenderer[] holders=new MeshRenderer[Trees];
        readonly Material mat;
        readonly GraphicsBuffer[] buffer=new GraphicsBuffer[Trees];
        readonly Texture2D colours;
        public NeedleGeometry(Shader shader,ComputeShader compute,GraphicsBuffer twigs,Bounds bounds,GraphicsBuffer boughs,ComputeBuffer storage,ComputeBuffer slots,int limit=Trees){
            capacity=Mathf.Clamp(limit,1,Trees);
#if UNITY_EDITOR_WIN
            StormAir.BeforeStormAllocation?.Invoke(3072);
#endif
            const int batch=65535/PerShoot, foldedFrom=0;
            int extra=0;
            for(int i=foldedFrom;i<PerSpray;i++)extra+=BladeCount[i];
            int stride=PerSpray*48+(BladesPerShoot+extra)*3+Caps*Sides*Bands*6+7*24;
            var indices=new ushort[batch*stride];
            int at=0;
            void Face(int a,int b,int c){indices[at++]=(ushort)a;indices[at++]=(ushort)b;indices[at++]=(ushort)c;}
            for(int start=0;start<batch*PerShoot;start+=PerShoot){
                int p=start;
                for(int child=0;child<PerSpray;child++){
                    int pairs=DoubleRings[child],singles=BladeCount[child]/3-2*pairs;
                    int part=12+9*pairs+6*singles;
                    for(int ring=0;ring<2;ring++){
                        for(int j=0;j<4;j++){
                            int a=p+ring*4+j,b=p+ring*4+(j+1)%4;
                            Face(a,b,a+4);Face(a+4,b,b+4);
                        }
                    }
                    int q=p+12;
                    for(int j=0;j<pairs+singles;j++){
                        int tips=j<pairs?6:3;
                        for(int t=0;t<tips;t++){
                            Face(q+t%3,q+(t+1)%3,q+3+t);
                            // Inner and outer shoots both lose coverage edge-on.
                            // Fold their needles about a shared root-to-tip
                            // edge. Reuse an existing stem corner, without
                            // changing length, anchors or snow support.
                            if(child>=foldedFrom)Face(q+(t+1)%3,q+(t+2)%3,q+3+t);
                        }
                        q+=3+tips;
                    }
                    p+=part;
                }
                if(p!=start+WoodAndLeaves)throw new InvalidOperationException("Needle insertions exceed woody section");
                // Seven tapered triangular collars. Their GPU endpoints
                // are evaluated after bending, even on a dry branch.
                for(int limb=0;limb<7;limb++){
                    int first=start+JointStart+limb*6;
                    Face(first,first+2,first+1);Face(first+3,first+4,first+5);
                    for(int j=0;j<3;j++){
                        int a=first+j,b=first+(j+1)%3;
                        Face(a,b,a+3);Face(a+3,b,b+3);
                    }
                }
                for(int clump=0;clump<Caps;clump++){
                    int first=start+WoodAndLeaves+clump*Shell;
                    int last=(Bands-1)*Sides;
                    for(int j=0;j<Sides;j++){
                        int a=first+1+j,b=first+1+(j+1)%Sides;
                        Face(first,a,b);Face(first+Shell-1,b+last,a+last);
                        for(int t=1;t<Bands;t++,a+=Sides,b+=Sides){
                            Face(a,a+Sides,b);Face(b,a+Sides,b+Sides);
                        }
                    }
                }
            }
            if(at!=indices.Length)throw new InvalidOperationException("Bad needle topology");
            topology=indices;meshBounds=bounds;indexStride=stride;
            // The left half preserves the original 12-stop material ramp.
            // Sample a fine, branch-local snow grain field on the right.
            // The left side is a material lookup, not a photograph. A
            // subpixel triangle can select a 1x1 mip that mixes dark spruce
            // with the adjacent snow atlas. Reserve 24 source texels at
            // either end of the ramp. The last mip is 48x24, so all
            // anisotropic footprints have three guard texels per side.
            colours=new Texture2D(384,192,TextureFormat.RGBA32,4,true){
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4};
            var ramp=new[]{new Color(.083f,.043f,.018f),new Color(.047f,.023f,.011f),
                new Color(.009f,.026f,.015f),new Color(.015f,.046f,.024f),
                new Color(.034f,.062f,.039f),new Color(.048f,.088f,.049f),
                new Color(.060f,.116f,.068f),new Color(.086f,.15f,.082f),
                new Color(.116f,.191f,.098f),new Color(.24f,.32f,.27f),
                new Color(.49f,.59f,.69f),new Color(.81f,.868f,.91f)};
            var pixels=new Color32[384*192];
            var random=new System.Random(9276);
            for(int y=0;y<192;y++)for(int x=0;x<384;x++){
                float u=Mathf.Clamp((x+.5f-24f)/12f-.5f,0f,11f);
                int ix=Mathf.Min(10,(int)u);
                Color c=Color.Lerp(ramp[ix],ramp[ix+1],u-ix);
                if(x>=192){
                    float grain=.14f*((float)random.NextDouble()-.5f)
                        +.25f*(Mathf.PerlinNoise(.124f*x,.124f*y)-.5f)
                        +.14f*(Mathf.PerlinNoise(.044f*x,.044f*y)-.5f);
                    c=new Color(.775f+grain,.843f+grain*.92f,.898f+grain*.85f);
                }
                pixels[384*y+x]=c;
            }
            // Keep the colour axis independent of the snow atlas. On a
            // subpixel folded needle the footprint covers both cuticle
            // and skylit gaps. Integrate their diffuse response in the
            // minified levels. The bark and mantle use the original rows.
            for(int lod=0;lod<4;lod++){
                int width=384>>lod,height=192>>lod,step=1<<lod;
                var mip=new Color32[width*height];
                for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                    Color average=Color.clear;
                    for(int yy=0;yy<step;yy++)for(int xx=0;xx<step;xx++)
                        average+=(Color)pixels[(y*step+yy)*384+x*step+xx];
                    average/=step*step;
                    float v=(y+.5f)/height;
                    // The last quarter of the taper has half the mean
                    // projected thickness of the preceding quarter.
                    float t=Mathf.Clamp01((v-.31f)/.65f);
                    float taper=t*t*(2f-t);
                    float foliage=1-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.73f,.90f,((x+.5f)/width-.0625f)/.375f));
                    if(x<width/2 && lod>0){
                        float sky=taper*foliage*(lod==3?.52f:lod==2?.25f:.080f);
                        average=Color.Lerp(average,(ramp[9]+ramp[10])*.5f,sky);
                    }
                    mip[y*width+x]=average;
                }
                colours.SetPixels32(mip,lod);
            }
            colours.Apply(false,true);
            mat=new Material(shader){name="云杉针叶和枝梗"};
            // Both folded faces share one analytic radial normal at the tip.
            // Mirroring it on a winding change makes the same leaflet switch
            // from sky light to ground light during a fractional-pixel pan.
            mat.SetFloat("_DoubleSidedEnable",1);mat.SetFloat("_DoubleSidedNormalMode",2);
            mat.SetTexture("_BaseColorMap",colours);mat.SetColor("_BaseColor",Color.white);
            mat.SetFloat("_Smoothness",.31f);HDMaterial.ValidateMaterial(mat);
            cs=compute;k=cs.FindKernel("Needles");fit=cs.FindKernel("FitCanopy");
            cs.SetBuffer(fit,"NearTrees",slots);
            join=cs.FindKernel("JoinMantles14");
            coverage=cs.FindKernel("BladeCoverage14");
            cs.SetBuffer(join,"NearTrees",slots);cs.SetBuffer(join,"Storage",storage);
            cs.SetBuffer(k,"Surface",boughs);cs.SetBuffer(k,"Storage",storage);cs.SetBuffer(k,"NearTrees",slots);
            cs.SetBuffer(k,"SpraySource",twigs);
        }
        // Submit with the same HDRP cull, scene hierarchy and lifetime as the parent
        // canopy. A per-camera RenderMesh call can miss this camera's culling pass.
        // Keep one CPU batch of indices. Allocate each native slot at
        // first use, then reuse it across pans and changes of tree ID.
        readonly ushort[] topology;
        readonly int indexStride;
        readonly Bounds meshBounds;
        Transform parent;
        public void Attach(Transform parent){this.parent=parent;}
        void EnsureSlot(int i){
            if(mesh[i])return;
            if(!parent)throw new InvalidOperationException("Missing canopy parent");
            var bounds=meshBounds;
            int stride=indexStride;
            var indices=topology;
            const int count=PerTree*PerShoot,batch=65535/PerShoot;
            {
                var m=new Mesh{name="近景云杉 · 木质分枝与螺旋针叶",indexFormat=IndexFormat.UInt16};
                m.vertexBufferTarget=GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.Vertex;
                m.SetVertexBufferParams(count,new VertexAttributeDescriptor(VertexAttribute.Position),
                    new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.SNorm8,4),new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float16,2));
                if(m.GetVertexBufferStride(0)!=20)throw new InvalidOperationException("Needle vertex layout");
                // Allocate the full index stream once. SetIndices on many
                // submeshes resizes and copies already populated batches.
                const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds;
                m.SetIndexBufferParams(PerTree*stride,IndexFormat.UInt16);
                m.subMeshCount=(PerTree+batch-1)/batch;
                for(int j=0;j<m.subMeshCount;j++){
                    int first=j*batch,shoots=Math.Min(PerTree-first,batch);
                    m.SetIndexBufferData(indices,0,first*stride,shoots*stride,flags);
                    m.SetSubMesh(j,new SubMeshDescriptor(first*stride,shoots*stride){
                        bounds=bounds,baseVertex=first*PerShoot,firstVertex=first*PerShoot,
                        vertexCount=shoots*PerShoot},flags);
                }
                m.bounds=bounds;m.UploadMeshData(true);
                mesh[i]=m;buffer[i]=m.GetVertexBuffer(0);
                var go=new GameObject(mesh[i].name);
                go.transform.SetParent(parent,false);
                go.AddComponent<MeshFilter>().sharedMesh=mesh[i];
                var renderer=go.AddComponent<MeshRenderer>();
                var passes=new Material[mesh[i].subMeshCount];
                Array.Fill(passes,mat);renderer.sharedMaterials=passes;
                renderer.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
                renderer.shadowCastingMode=ShadowCastingMode.On;
                renderer.enabled=false;
                holders[i]=renderer;
                Debug.Log($"SNOW_NEEDLE_SLOT index={i} bytes={count*20L+PerTree*stride*2L} capacity={capacity}");
            }
        }
        // A brief camera reversal should reuse the existing GPU mesh.
        // On sustained wide views retire at most one hidden mesh per
        // frame. The tree IDs, live storage and branch simulation survive.
        // A scheduled hall capture cuts to wide views for entire weather
        // stages. Hold across a short group of eight 7-frame views so that
        // the adjacent branch and bridge views reuse the same buffers.
        // Sustained wide shots still retire one slot per frame.
        readonly uint KeepFrames=Array.IndexOf(Environment.GetCommandLineArgs(),"-syncHall14")>=0?56u:240u;
        readonly uint[] lastSeen=new uint[Trees];
        int last;
        uint lastRetire=uint.MaxValue;
        void ReleaseSlot(int i){
            if(holders[i]){
                holders[i].enabled=false;
                Object.Destroy(holders[i].gameObject);
            }
            holders[i]=null;
            buffer[i]?.Dispose();buffer[i]=null;
            if(mesh[i])Object.Destroy(mesh[i]);
            mesh[i]=null;
        }
        public void Present(int count,bool update)=>PresentAt(count,update,unchecked((uint)Time.frameCount));
        void PresentAt(int count,bool update,uint frame){
            if((uint)count>(uint)capacity)throw new ArgumentOutOfRangeException(nameof(count));
            for(int i=0;i<count;i++)lastSeen[i]=frame;
            if(frame!=lastRetire){
                for(int i=capacity-1;i>=count;i--){
                    if(!mesh[i]||unchecked(frame-lastSeen[i])<KeepFrames)continue;
                    ReleaseSlot(i);lastRetire=frame;
                    break;
                }
            }
            if(!update&&last==count)return;
            for(int t=0;t<capacity;t++){
                if(t<count)EnsureSlot(t);
                if(holders[t])holders[t].enabled=t<count;
                if(t>=count)continue;
                cs.SetInt("FirstShoot",t*PerTree);
                cs.SetBuffer(k,"BladeVerts",buffer[t]);
                cs.Dispatch(k,(PerTree*PerSpray+63)/64,1,1);
                cs.SetBuffer(fit,"BladeVerts",buffer[t]);
                cs.Dispatch(fit,(PerTree*Caps*Bands+63)/64,1,1);
                cs.SetBuffer(join,"BladeVerts",buffer[t]);
                cs.Dispatch(join,((PerTree/8)*5+63)/64,1,1);
                cs.SetBuffer(coverage,"BladeVerts",buffer[t]);
                cs.Dispatch(coverage,(PerTree*PerSpray*32+63)/64,1,1);
            }
            last=count;
        }
#if UNITY_EDITOR
        // Exercise the real frame-age path without a 240-frame render.
        // Capture every support shell before retirement and after reuse.
        internal System.Collections.IEnumerator ProbeRetirement(Camera camera,string file){
            if(capacity!=1||last!=1||!mesh[0])throw new InvalidOperationException("Need one visible tree");
            uint start=unchecked((uint)Time.frameCount);
            PresentAt(1,false,start);
            var prior=mesh[0];
            var priorRenderer=holders[0];
            TraceCrowns(camera,file+".before");
            PresentAt(0,false,start+1);
            PresentAt(0,false,start+KeepFrames-1);
            if(mesh[0]!=prior||holders[0].enabled)throw new InvalidOperationException("Premature eviction");
            PresentAt(1,false,start+KeepFrames-1);
            if(mesh[0]!=prior||!holders[0].enabled)throw new InvalidOperationException("Pan failed to reuse slot");
            PresentAt(0,false,start+KeepFrames);
            PresentAt(0,false,start+2*KeepFrames-1);
            if(buffer[0]!=null||mesh[0]||holders[0])throw new InvalidOperationException("Inactive slot retained");
            yield return null;
            if(prior||priorRenderer)throw new InvalidOperationException("Native mesh not retired");
            Present(1,false);
            TraceCrowns(camera,file+".after");
            Debug.Log($"SNOW_NEEDLE_RETIRE reused=1 released=1 restored=1 idleFrames={KeepFrames}");
        }
        // Optional capture-space witnesses. No GPU readback in gameplay.
        struct Sample14 { public Vector3 p;public uint a,b; }
        internal void TraceCrowns(Camera camera,string file){
            // Keep the exact two binary streams while reading the mesh in
            // bounded pages. The former full-tree array was over 49 MiB.
            const int pageShoots=60;
            var v=new Sample14[pageShoots*PerShoot];
            using var f=new System.IO.BinaryWriter(System.IO.File.Create(file));
            using var audit=new System.IO.BinaryWriter(System.IO.File.Create(file+".joints"));
            void Point(Vector3 p){audit.Write(p.x);audit.Write(p.y);audit.Write(p.z);}
            int[] axes={0,102,366,558,750,918,1080,1212};
            for(int shoot=0;shoot<PerTree;shoot++){
                int start=shoot%pageShoots*PerShoot;
                if(start==0)buffer[0].GetData(v,0,shoot*PerShoot,Math.Min(PerTree-shoot,pageShoots)*PerShoot);
                foreach(int axis in axes)
                    for(int ring=0;ring<12;ring+=4){
                        int q=start+axis+ring;
                        Point((v[q].p+v[q+2].p)*.5f);
                    }
                for(int i=0;i<42;i++)Point(v[start+JointStart+i].p);
                for(int cap=0;cap<Caps;cap++){
                    for(int i=0;i<Shell;i++){
                        var p=camera.WorldToViewportPoint(v[start+WoodAndLeaves+cap*Shell+i].p);
                        f.Write(p.x);f.Write(p.y);f.Write(p.z);
                    }
                }
            }
        }
#endif
        public void Dispose(){
            for(int i=0;i<capacity;i++)ReleaseSlot(i);
            Object.Destroy(colours);Object.Destroy(mat);
        }
    }
}