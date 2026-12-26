using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.R16 {
    // The projected area of each four-sided needle pad is a separate receiver.
    // The gallery volume audit deliberately excludes the surrounding forest.
    internal sealed class CanopySnow : IDisposable {
        public readonly Mesh Shape;
        public readonly Material Surface;
        readonly Texture2D ramp;
        readonly ComputeShader cs;
        readonly ComputeBuffer rest,branch,storage,remainder;
        readonly ComputeBuffer areas,ejected;
        readonly ForestFall ground;
        readonly GraphicsBuffer vertices,indices;
        readonly ComputeBuffer forest,visibility;
        readonly int visible,twig;
        // A bounded set of nearby trees receives secondary whorls, fine
        // shoots, and rounded mantles that bend with the parent bough.
        const int Capacity=12,PerTree=165,Shoots=8,Verts=43;
        readonly int[] treeIds=new int[Capacity];
        readonly float[] distances=new float[Capacity];
        readonly Vector4[] anchors;
        readonly Mesh twigs;
        internal readonly NeedleGeometry needles;
        readonly GraphicsBuffer twigVertices;
        internal Mesh Sprays=>twigs;
        internal MeshRenderer SprayRenderer;
        readonly ComputeBuffer close;
        int active,previousSlots=Capacity;
        readonly int[] uploaded=new int[Capacity];
#if UNITY_EDITOR
        internal static bool HideShoots;
        internal void CheckShoots(){
            if(active==0){Debug.LogError("NO_VISIBLE_SHOOTS");return;}
            var sample=new uint[8*43*8];twigVertices.GetData(sample,0,0,sample.Length);
            float F(int i)=>BitConverter.Int32BitsToSingle((int)sample[i]);
            var p=new Vector3(F(0),F(1),F(2));var q=new Vector3(F(56),F(57),F(58));
            Debug.Log($"SHOOT_TEST active {active} id {treeIds[0]} root {p} end {q} bounds {twigs.bounds} indices {twigs.GetIndexCount(0)}");
        }
#endif
        bool dirty;
        readonly Plane[] planes=new Plane[6];
        readonly Vector4[] coeff=new Vector4[6];
        Matrix4x4 lastView;
        bool renderSnow=true;
        int near;
        readonly int[] geometricIds=new int[NeedleGeometry.Trees];
        readonly int kernel,n;
        readonly float[] area;
        double age;
        internal static Vector4[] Survey(Vector3[] v,float[] area){
            int n=area.Length;
            var data=new Vector4[n];
            var order=new int[n];
            var level=new float[n];
            for(int i=0;i<n;i++){
                var a=v[i*5];var b=v[i*5+1];var c=v[i*5+2];var d=v[i*5+3];
                var norm=Vector3.Cross(c-a,d-b)*.5f;
                area[i]=Mathf.Abs(norm.y);
                level[i]=-(a.y+c.y)*.5f;
                order[i]=i;
                float span=(c-a).magnitude;
                float phase=2*Mathf.PI*Mathf.Repeat(i*.618034f,1);
                data[i]=new Vector4(Mathf.Clamp01(norm.normalized.y),Mathf.Lerp(.022f,.066f,Mathf.Clamp01(span*1.52f)),phase,.45f+.21f*Mathf.Cos(phase));
            }
            // Sort top down once. Split projected samples between four points
            // and attenuate successive hits within a column by Beer extinction.
            Array.Sort(level,order);
            const float pitch=.32f;
            const int axis=560;
            var optical=new float[axis*axis];
            int Bucket(Vector3 p)=>Mathf.Clamp((int)(p.x/pitch+280),0,axis-1)+axis*Mathf.Clamp((int)(p.z/pitch+100),0,axis-1);
            foreach(int i in order){
                var mid=(v[5*i]+v[5*i+2])*.5f;
                float visible=0;
                for(int j=0;j<4;j++)visible+=.25f*Mathf.Exp(-optical[Bucket(Vector3.Lerp(mid,v[5*i+j],.59f))]);
                for(int j=0;j<4;j++)optical[Bucket(Vector3.Lerp(mid,v[5*i+j],.59f))]+=.21f*area[i]/(pitch*pitch);
                data[i].x=visible*(.32f+.65f*data[i].x);
                data[i].w=Mathf.Clamp01(data[i].w+.34f*visible);
            }
            return data;
        }
        public Vector3 Target {get;private set;}
        public CanopySnow(Vector3[] v,Shader basis,Vector4[] trees,Mesh terrain,Vector3[] points,float[] coords,RenderTexture mountain,Material valley,JianXiu.Snow.SnowRegion weather){
            n=v.Length/5;
            if(n*5!=v.Length||n<1||n!=trees.Length*165)throw new InvalidOperationException("Unexpected crown layout");
            area=new float[n];
            var data=Survey(v,area);
            Target=new Vector3(24.607f,3.131f,-1.324f);
            const int perTree=165; // 8 whorls of 6,7,8,6,7,8,6,7 boughs, 3 tufts each
            if(n!=trees.Length*perTree)throw new InvalidOperationException("Tree ranges do not match crown pads");
            var bounds=new Bounds(v[0],Vector3.zero);
            for(int i=1;i<v.Length;i++)bounds.Encapsulate(v[i]);
            bounds.Expand(.55f);
            // The four 3x3 patches of every pad are disjoint. Retain the
            // original tree and vertex order. Only reset the index origin
            // at a whole-tree boundary so a tree never straddles two draws.
            const int crownPage=65535/(perTree*36);
            const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
            Shape=new Mesh{name="风雪枝冠",indexFormat=IndexFormat.UInt16};
            Shape.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            Shape.SetVertexBufferParams(36*n,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal,VertexAttributeFormat.Float16,4),new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float16,2));
            if(Shape.GetVertexBufferStride(0)!=24)throw new InvalidOperationException("Branch vertex layout");
            Shape.indexBufferTarget|=GraphicsBuffer.Target.Raw;
            Shape.SetIndexBufferParams(96*n,IndexFormat.UInt16);
            Shape.subMeshCount=(trees.Length+crownPage-1)/crownPage;
            for(int i=0;i<Shape.subMeshCount;i++){
                int first=i*crownPage*perTree,pads=Math.Min(n-first,crownPage*perTree);
                Shape.SetSubMesh(i,new SubMeshDescriptor(first*96,pads*96){
                    bounds=bounds,baseVertex=first*36,firstVertex=first*36,vertexCount=pads*36},flags);
            }
            Shape.bounds=bounds;Shape.UploadMeshData(true);
            vertices=Shape.GetVertexBuffer(0);
            ramp=Sprigs.Generate();
            Surface=new Material(basis){enableInstancing=true};
            Surface.SetFloat("_AlphaCutoffEnable",1);Surface.SetFloat("_AlphaCutoff",.47f);
            Surface.SetFloat("_DoubleSidedEnable",1);Surface.SetFloat("_DoubleSidedNormalMode",1);
            Surface.SetColor("_BaseColor",Color.white);Surface.SetTexture("_BaseColorMap",ramp);
            Surface.SetFloat("_Smoothness",.22f);Surface.SetFloat("_Metallic",0);
            HDMaterial.ValidateMaterial(Surface);
            cs=Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/CanopySnow"));
            kernel=cs.FindKernel("LoadBranches");
            branch=new ComputeBuffer(n,16);branch.SetData(data);
            rest=new ComputeBuffer(v.Length,12);rest.SetData(v);
            storage=new ComputeBuffer(n,16);
            remainder=new ComputeBuffer(n,12);cs.SetBuffer(kernel,"Remainder",remainder);
            areas=new ComputeBuffer(n,4);areas.SetData(area);
            ejected=new ComputeBuffer(n,16);
            cs.SetBuffer(kernel,"Areas",areas);cs.SetBuffer(kernel,"Ejected",ejected);
            ground=new ForestFall(terrain,points,coords,n,ejected,mountain,valley,weather,rest,storage,areas,v);
            cs.SetBuffer(kernel,"TwigIntake14",ground.Intake);
            cs.SetBuffer(kernel,"Rest",rest);cs.SetBuffer(kernel,"Branch",branch);
            cs.SetBuffer(kernel,"Storage",storage);cs.SetBuffer(kernel,"Surface",vertices);
            cs.SetInt("Count",n);
            forest=new ComputeBuffer(trees.Length,16);forest.SetData(trees);
            cs.SetBuffer(kernel,"Trees",forest);
            cs.SetBuffer(cs.FindKernel("FitCanopy"),"Trees",forest);
            indices=Shape.GetIndexBuffer();
            visibility=new ComputeBuffer(trees.Length,4);
            visibility.SetData(new uint[trees.Length]);
            visible=cs.FindKernel("VisibleCrowns");
            cs.SetBuffer(visible,"Visibility",visibility);
            cs.SetBuffer(visible,"Elements",indices);cs.SetBuffer(visible,"Trees",forest);
            cs.SetInt("PerTree",perTree);cs.SetInt("CrownPage14",crownPage);
            anchors=trees;
            close=new ComputeBuffer(Capacity,4);
            twig=cs.FindKernel("Shoots");
            twigs=new Mesh{name="雪松 · 次级枝与分叉针簇",indexFormat=IndexFormat.UInt16};
            int total=Capacity*PerTree*Shoots;
            twigs.vertexBufferTarget=GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.Vertex;
            twigs.SetVertexBufferParams(total*Verts,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,2));
            const int stride=144; // two 3x3 sprays and one 5x5 crown
            const int shootsPerPage=PerTree*Shoots;
            if(shootsPerPage*Verts>65535)throw new InvalidOperationException("Spray page too large");
            var faces=new ushort[shootsPerPage*stride];int at=0;
            void Grid(int start,int w){
                for(int j=0;j<w-1;j++)for(int x=0;x<w-1;x++){
                    int a=start+j*w+x;
                    faces[at++]=(ushort)a;faces[at++]=(ushort)(a+w);faces[at++]=(ushort)(a+1);
                    faces[at++]=(ushort)(a+1);faces[at++]=(ushort)(a+w);faces[at++]=(ushort)(a+w+1);
                }
            }
            for(int i=0;i<shootsPerPage;i++){Grid(i*Verts,3);Grid(i*Verts+9,3);Grid(i*Verts+18,5);}
            if(at!=faces.Length)throw new InvalidOperationException("Incomplete spray topology");
            twigs.SetIndexBufferParams(total*stride,IndexFormat.UInt16);
            twigs.subMeshCount=Capacity;
            for(int i=0;i<Capacity;i++){
                int first=i*shootsPerPage;
                twigs.SetIndexBufferData(faces,0,first*stride,faces.Length,flags);
                twigs.SetSubMesh(i,new SubMeshDescriptor(first*stride,faces.Length){
                    bounds=bounds,baseVertex=first*Verts,firstVertex=first*Verts,vertexCount=shootsPerPage*Verts},flags);
            }
            Debug.Log($"SNOW_CROWN_U16 trees={trees.Length} pages={Shape.subMeshCount} sprays={twigs.subMeshCount} saved={2L*(96*n+total*stride)}");
            twigs.bounds=bounds;twigs.UploadMeshData(true);
            twigVertices=twigs.GetVertexBuffer(0);
            needles=new NeedleGeometry(basis,cs,twigVertices,bounds,vertices,storage,close);
            cs.SetBuffer(visible,"NearTrees",close);
            cs.SetBuffer(twig,"NearTrees",close);cs.SetBuffer(twig,"Surface",vertices);
            cs.SetBuffer(twig,"ShootVerts",twigVertices);cs.SetBuffer(twig,"Storage",storage);
            cs.SetBuffer(twig,"Branch",branch);
            Clear();
            Debug.Log($"FOREST {n} pads. Camera anchor {Target:F3}");
        }
        public void Clear(){age=0;Advance(0,Vector2.zero,0);ground.Clear();}
        public void Advance(float amount,Vector2 wind,float dt){
            age+=dt;
            cs.SetInt("ShowSnow",renderSnow?1:0);
            cs.SetInt("ResetAll",dt==0?1:0);cs.SetFloat("Incoming",amount);
            cs.SetVector("Wind",new Vector4(wind.x,wind.y,0,0));cs.SetFloat("Clock",(float)(age%125.66370614359172));cs.SetFloat("Dt",dt);
            cs.Dispatch(kernel,(n+127)/128,1,1);dirty=true;
            if(dt>0)ground.Advance(wind,dt);
        }
        void SelectTrees(Vector3 eye){
            int count=0;
            for(int i=0;i<anchors.Length;i++){
                var a=anchors[i];var c=new Vector3(a.x,a.y+a.w*.47f,a.z);
                bool seen=true;
                for(int p=0;p<6;p++)if(planes[p].GetDistanceToPoint(c)<-.62f*a.w){seen=false;break;}
                if(!seen)continue;
                float d=(c-eye).sqrMagnitude;
                if(d>22*22 || (count==Capacity && d>=distances[Capacity-1]))continue;
                int at=Math.Min(count,Capacity-1);
                while(at>0&&d<distances[at-1]){
                    treeIds[at]=treeIds[at-1];distances[at]=distances[at-1];at--;
                }
                distances[at]=d;treeIds[at]=i;
                if(count<Capacity)count++;
            }
            bool changed=count!=active;
            for(int i=0;i<count&&!changed;i++)changed=uploaded[i]!=treeIds[i];
            active=count;
            if(changed&&count>0){
                Array.Copy(treeIds,uploaded,count);
                close.SetData(uploaded,0,0,count);
            }
            dirty=true;
        }
        internal bool HasNeedles=>near>0;
        public void Present(Camera camera,bool wet,float blend){
            if(!camera)return;
            ground.Present(camera,wet,blend);
            if(wet!=renderSnow){
                renderSnow=wet;cs.SetInt("ShowSnow",wet?1:0);cs.SetInt("ResetAll",0);
                cs.SetFloat("Incoming",0);cs.SetFloat("Dt",0);
                cs.Dispatch(kernel,(n+127)/128,1,1);dirty=true;
            }
            bool geometryChanged=dirty;
            if(!lastView.Equals(camera.cullingMatrix)){
                lastView=camera.cullingMatrix;
                GeometryUtility.CalculateFrustumPlanes(lastView,planes);
                for(int i=0;i<6;i++){
                    var a=planes[i];
                    coeff[i]=new Vector4(a.normal.x,a.normal.y,a.normal.z,a.distance);
                }
                cs.SetVectorArray("Planes",coeff);cs.SetVector("Eye",camera.transform.position);
                SelectTrees(camera.transform.position);
                near=0;
                while(near<Math.Min(active,NeedleGeometry.Trees)&&distances[near]<10.8f*10.8f)near++;
                for(int t=0;t<near;t++){
                    geometryChanged|=treeIds[t]!=geometricIds[t];geometricIds[t]=treeIds[t];
                }
                cs.SetInt("GeometricTrees",near);
                cs.Dispatch(visible,forest.count,1,1);
            }
            bool show=active>0;
#if UNITY_EDITOR
            show&=!HideShoots;
#endif
            if(SprayRenderer)SprayRenderer.enabled=show&&active>near;
            if(!show){needles.Present(0,false);return;}
            if(dirty){
                cs.SetInt("VisibleShoots",active*PerTree*Shoots);
                // Clear each retired spray once, including the first use of the buffer.
                cs.Dispatch(twig,(Math.Max(active,previousSlots)*PerTree*Shoots+63)/64,1,1);
                previousSlots=active;
                dirty=false;
            }
            needles.Present(near,geometryChanged);
        }
#if UNITY_EDITOR
        public void Audit(string path,string label,double depth){
            var states=new Vector4[Math.Min(8192,n)];
            double retained=0,shed=0,capture=0;
            float peak=0;int wet=0;
            double worst=0;
            for(int start=0;start<n;start+=states.Length){
                int len=Math.Min(states.Length,n-start);
                storage.GetData(states,0,start,len);
                for(int j=0;j<len;j++){
                    var s=states[j];float a=area[start+j];
                    worst=Math.Max(worst,Math.Abs((double)s.x+s.z-s.y));
                    if(!(s.x>=0&&s.x<.5f&&Mathf.Abs(s.x+s.z-s.y)<.000003f))throw new InvalidOperationException($"Invalid canopy balance {s:F9}, max {worst:E6}");
                    peak=Mathf.Max(s.x,peak);if(s.x>.001f)wet++;
                    retained+=a*s.x;shed+=a*s.z;capture+=a*s.y;
                }
            }
            Debug.Log(FormattableString.Invariant($"CANOPY_DRIFT {label} {worst:E8} m"));
            ground.Audit(System.IO.Path.ChangeExtension(path,"fall.csv"),label,shed);
            if(!System.IO.File.Exists(path))System.IO.File.WriteAllText(path,"stage,seconds,incident_mm,pads,wet_over_1mm,peak_mm,capture_m3,retained_m3,shed_m3\n");
            System.IO.File.AppendAllText(path,FormattableString.Invariant($"{label},{age:F3},{depth*1000:F6},{n},{wet},{peak*1000:F6},{capture:F9},{retained:F9},{shed:F9}\n"));
        }
#endif
        public void Dispose(){
            needles.Dispose();close.Dispose();twigVertices.Dispose();Object.Destroy(twigs);
            forest.Dispose();indices.Dispose();visibility.Dispose();
            ground.Dispose();areas.Dispose();ejected.Dispose();remainder.Dispose();
            vertices.Dispose();rest.Dispose();branch.Dispose();storage.Dispose();
            Object.Destroy(Shape);Object.Destroy(ramp);Object.Destroy(Surface);Object.Destroy(cs);
        }
    }
}
