using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    [DisallowMultipleComponent]
    public sealed class BranchSpecimen : MonoBehaviour
    {
        [Tooltip("Optional shared HDRP material for the snow surface.")] public Material snowMaterial;
        public Material powderMaterial;
        [Tooltip("Rigid-skin wood and needle sections into two draws. Set before Configure.")]
        public bool BatchFoliage=true;
        public Vector3 prevailingWind=new Vector3(3.6f,0,1.35f);
        public Action<Vector3,float> Deposit;
        public Func<Vector3,float> GroundHeight;
        public Vector3 ContactPoint=>branches.Count>0?branches[0].pivot.TransformPoint(branches[0].mantle.Marker):transform.position+Vector3.up;
        public float Remaining=>capacity>.000001f?Mathf.Clamp01(loaded/capacity):0;
        public float Bend=>branches.Count>0?branches[0].angle:0;
        public int Released {get; private set;}
        public float ReleasedVolume {get; private set;}
        public float RegrownVolume {get; private set;}
        public float DepositedVolume=>fall!=null?fall.DepositedVolume:0;
        public int Fragments=>fall!=null?fall.Fragments:0;
        public int Powder=>fall!=null?fall.Powder:0;
        public int Grains=>fall!=null?fall.Grains:0;
        public int Grounded=>fall!=null?fall.Grounded:0;
        public int Splits=>fall!=null?fall.Splits:0;
        public int BodyContacts {get; private set;}
        public int WeaponContacts {get; private set;}
        public int WindContacts {get; private set;}
        public int TrunkContacts {get; private set;}
        public int DryContacts {get; private set;}
        public float CapacityVolume=>capacity;
        public Vector3 LastReleasePoint {get; private set;}
        public float LastReleaseTime {get; private set;}
        public float LastContactTime {get; private set;}
        public float LastPeakBend {get; private set;}
        sealed class Limb
        {
            public Transform pivot;
            public Quaternion rest;
            public BranchMantle mantle;
            public float angle,velocity,twist,holdUntil,holdAngle,nextHit;
            public bool pending;
            public float impulse,armedAt,peak,lag,unloadRadius;
            public Vector3 strikePoint;
        }
        readonly List<Limb> branches=new List<Limb>();
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        readonly List<GameObject> generated=new List<GameObject>();
        FallingBranchSnow fall;
        Material bark,needle;
        float loaded,capacity,clock,nextWind,recoveryTime,recoveryMetres,canopyHeight;
        Vector3 air;
        bool configured,dwarf;

        void Own(UnityEngine.Object item)=>owned.Add(item);
        static GameObject Draw(Transform parent,string label,Mesh mesh,Material mat)
        {
            var go=new GameObject(label);go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var render=go.AddComponent<MeshRenderer>();render.sharedMaterial=mat;render.receiveShadows=true;
            return go;
        }
        Material Lit(string label,Color color,float smoothness)
        {
            var mat=new Material(Shader.Find("HDRP/Lit")){name=label,enableInstancing=true};
            mat.SetColor("_BaseColor",color);mat.SetFloat("_Smoothness",smoothness);
            Own(mat);return mat;
        }
        void Materials()
        {
            if(!snowMaterial)snowMaterial=SnowLook.Material("loose");
            bark=Lit("Fissured mountain pine bark",Color.white,.20f);
            needle=Lit("Scots pine needle cuticle",new Color(.14f,.22f,.16f),.34f);
            var texture=new Texture2D(128,256,TextureFormat.RGBA32,true){name="Longitudinal pine cork fissures",wrapMode=TextureWrapMode.Repeat,anisoLevel=3};
            var pixels=new Color32[128*256];
            for(int y=0;y<256;y++)for(int x=0;x<128;x++){
                float u=x/128f,v=y/256f;
                float warped=u*26+1.8f*Mathf.PerlinNoise(u*6,v*2.7f)+.72f*Mathf.PerlinNoise(u*12,v*4.8f);
                float ridge=.5f+.5f*Mathf.Cos(2*Mathf.PI*warped);
                float grain=Mathf.PerlinNoise(u*54+32,v*26);
                float dark=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.48f,ridge+.39f*grain-.17f));
                var colour=Color.Lerp(new Color(.115f,.102f,.087f), new Color(.36f,.274f,.190f),dark*(.6f+.4f*grain));
                pixels[y*128+x]=colour;
            }
            texture.SetPixels32(pixels);texture.Apply(true,true);Own(texture);bark.SetTexture("_BaseColorMap",texture);
        }
        /// <summary>Build a pine or ground juniper once, in local metres. The review scene calls this after placement.</summary>
        public void Configure(bool bush)
        {
            if(configured)return;
            configured=true;dwarf=bush;air=prevailingWind;
            Materials();
            canopyHeight=bush?.68f:4.65f;
            var trunk=new Mesh{name="Overwintered trunk"};PineGrowth.Trunk(canopyHeight,bush).Write(trunk);Own(trunk);
            generated.Add(Draw(transform,"Trunk",trunk,bark));
            var rng=new System.Random(bush?5223:7181);
            int n=bush?12:24;
            var mergedWood=BatchFoliage?new PineSkinBatch():null;
            var mergedNeedles=BatchFoliage?new PineSkinBatch():null;
            for(int i=0;i<n;i++){
                float u=(i+.28f)/(n+.1f);
                float level=bush?.22f+.71f*u:.21f+.75f*u+.018f*Mathf.Sin(2.42f*i);
                float az=i*137.508f+(float)rng.NextDouble()*28-14;
                float span=canopyHeight*(bush?1.32f:.48f)*Mathf.Pow(1.05f-u,.66f)*(.77f+.37f*(float)rng.NextDouble());
                if(i==0){az=90;level=bush?.53f:.326f;span=bush?.87f:2.22f;}
                if(!bush && i==1){az=210;level=.245f;}
                if(!bush && i==2){az=-27;level=.37f;}
                if(!bush && i>2 && level<.405f && az%360>46 && az%360<137)az+=87;
                var pivot=new GameObject("Snow-bearing bough "+(i+1)).transform;
                generated.Add(pivot.gameObject);
                pivot.SetParent(transform,false);
                pivot.SetLocalPositionAndRotation(PineGrowth.Heart(level,canopyHeight),Quaternion.Euler(0,az,0));
                var wood=new PineMesh();var sprays=new PineMesh();var supports=new List<Catchment>();
                PineGrowth.Bough(span,bush,i==0||i==1,rng.Next(1,19991),wood,sprays,supports);
                if(BatchFoliage){
                    mergedWood.Append(wood,pivot,transform);mergedNeedles.Append(sprays,pivot,transform);
                }
                else {
                    var woodMesh=new Mesh{name="Branched heartwood"};wood.Write(woodMesh);Own(woodMesh);
                    var leafMesh=new Mesh{name="Needle whorls on real shoots"};sprays.Write(leafMesh);Own(leafMesh);
                    Draw(pivot,"Forks and twigs",woodMesh,bark);
                    Draw(pivot,"Pine needles",leafMesh,needle);
                }
                Attach(pivot,supports,i<3?114:53,170+i*13);
            }
            if(BatchFoliage){
                generated.Add(mergedWood.Create("Batched pine forks",transform,bark,Own,canopyHeight));
                generated.Add(mergedNeedles.Create("Batched pine needles",transform,needle,Own,canopyHeight));
            }
            Settle();
        }
        void Attach(Transform pivot,List<Catchment> supports,float samples,int seed)
        {
            if(supports.Count==0)return;
            var mantle=new BranchMantle(supports,samples,seed);Own(mantle.mesh);
            generated.Add(Draw(pivot,"Snow on supported canopy",mantle.mesh,snowMaterial));
            branches.Add(new Limb{pivot=pivot,rest=pivot.localRotation,mantle=mantle});
        }
        /// <summary>Bind explicit artist-authored branch pivots (+Y up, +Z outward) and readable needle/twig meshes.
        /// Snow is generated on a separate mesh. Existing branch meshes and materials are retained.</summary>
        public void ConfigureImported(Transform[] pivots,MeshFilter[][] supportMeshes,bool bush)
        {
            if(configured)return;
            if(pivots==null || supportMeshes==null || pivots.Length==0 || pivots.Length!=supportMeshes.Length)
                throw new ArgumentException("Supply an array of support meshes for each branch pivot.");
            configured=true;dwarf=bush;air=prevailingWind;canopyHeight=bush?.68f:4.65f;
            if(!snowMaterial)snowMaterial=SnowLook.Material("loose");
            for(int i=0;i<pivots.Length;i++){
                if(!pivots[i] || supportMeshes[i]==null)continue;
                var load=new List<Catchment>();
                foreach(var filter in supportMeshes[i]){
                    if(!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable)continue;
                    var mesh=filter.sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;
                    var local=pivots[i].worldToLocalMatrix*filter.transform.localToWorldMatrix;
                    for(int t=0;t<indices.Length;t+=3){
                        var a=local.MultiplyPoint3x4(vertices[indices[t]]);
                        var b=local.MultiplyPoint3x4(vertices[indices[t+1]]);
                        var c=local.MultiplyPoint3x4(vertices[indices[t+2]]);
                        var edge=b-a;
                        if((c-a).sqrMagnitude>edge.sqrMagnitude){var tmp=b;b=c;c=tmp;edge=b-a;}
                        float radius=Vector3.Cross(edge,c-a).magnitude/Mathf.Max(.0001f,edge.magnitude);
                        load.Add(new Catchment((a+b)*.5f,c,Mathf.Clamp(radius*.61f,.009f,.095f),.9f));
                        load.Add(new Catchment(a,b,Mathf.Clamp(radius*.32f,.007f,.062f),.72f));
                    }
                }
                Attach(pivots[i],load,55,67+i*31);
            }
            if(branches.Count==0)throw new InvalidOperationException("No readable branch support geometry.");
            Settle();
        }
        void Settle()
        {
            var overhead=new Dictionary<Vector2Int,float>();
            foreach(var b in branches)b.mantle.MapCanopy(b.pivot,overhead);
            foreach(var b in branches){
                b.mantle.Fill(b.pivot,overhead,air,dwarf);capacity+=b.mantle.Capacity;
                ApplyPose(b,0);
            }
            loaded=capacity;fall=new FallingBranchSnow(transform,dwarf?311:907,powderMaterial,Own);
        }
        void ApplyPose(Limb b,float gust)
        {
            float ratio=b.mantle.Capacity>1e-8f?b.mantle.Mass/b.mantle.Capacity:0;
            float sag=(dwarf?5.8f:7.6f)*ratio*Mathf.Clamp(b.mantle.Length/(dwarf?.9f:1.75f),.44f,1.3f);
            b.pivot.localRotation=b.rest*Quaternion.Euler(sag+b.angle,gust*.28f,b.twist);
        }
        bool Find(Vector3 from,Vector3 to,float radius,out Limb limb,out Vector3 local)
        {
            limb=null;local=default;float best=radius*radius;
            foreach(var b in branches){
                var a=b.pivot.InverseTransformPoint(from);var z=b.pivot.InverseTransformPoint(to);
                var box=b.mantle.StructuralBounds;box.Expand(Vector3.one*(radius*2+.06f));
                var seg=z-a;
                if(!box.Contains(a)&&!box.Contains(z) && (!box.IntersectRay(new Ray(a,seg.normalized),out float enter)||enter>seg.magnitude))continue;
                if(b.mantle.Nearest(a,z,best,out var p,out var distance)){best=distance;limb=b;local=p;}
            }
            return limb!=null;
        }
        public float LocalLoad01(Vector3 worldPoint)
        {
            if(Find(worldPoint-Vector3.up*.12f,worldPoint+Vector3.up*.12f,.135f,out var b,out var p))return b.mantle.Sample(p);
            return 0;
        }
        void Excite(Limb b,Vector3 point,float strength,float radius,float lag)
        {
            b.velocity+=Mathf.Clamp(strength,0,1.6f)*(dwarf?89:92);
            b.pending=true;b.strikePoint=point;b.impulse=strength;b.peak=0;b.lag=lag;
            b.armedAt=clock;b.unloadRadius=radius;b.nextHit=clock+.40f;
        }
        public void Body(Vector3 from,Vector3 to,float pressure)
        {
            if(pressure<=0 || !Find(from,to,dwarf?.14f:.20f,out var b,out var point))return;
            b.holdUntil=clock+.105f;b.holdAngle=(dwarf?8:9)*Mathf.Clamp01(pressure);
            if(clock<b.nextHit||b.pending)return;
            LastContactTime=clock;BodyContacts++;
            Excite(b,point,Mathf.Clamp(pressure,.15f,1.35f),dwarf?.18f:.29f,.10f);
        }
        public void Blade(Vector3 from,Vector3 to,float strength)
        {
            if(strength<=0 || !Find(from,to,dwarf?.09f:.13f,out var b,out var point)||clock<b.nextHit||b.pending)return;
            LastContactTime=clock;WeaponContacts++;
            Excite(b,point,Mathf.Clamp(strength,.25f,1.55f),dwarf?.25f:.435f,.11f);
        }
        public void TrunkImpact(Vector3 point,float strength)
        {
            var p=transform.InverseTransformPoint(point);
            if(strength<.35f||p.y<-.06f||p.y>canopyHeight*.86f||p.x*p.x+p.z*p.z>Mathf.Pow(dwarf?.17f:.30f,2))return;
            bool hit=false;
            for(int i=0;i<branches.Count;i++){
                var b=branches[i];if(b.pending || clock<b.nextHit)continue;
                float height=Mathf.Abs(b.pivot.localPosition.y-p.y);
                float transfer=Mathf.Clamp(strength,0,1.6f)*Mathf.Exp(-height/(dwarf?.9f:2.4f))*(i%2==0?.93f:.68f);
                if(transfer<.31f)continue;
                Excite(b,b.mantle.Marker,transfer,dwarf?.15f:.27f,.08f+.024f*height);hit=true;
            }
            if(hit){TrunkContacts++;LastContactTime=clock;}
        }
        public void Gust(Vector3 wind)
        {
            air=wind;
            float speed=wind.magnitude;
            if(speed<15 || clock<nextWind)return;
            Limb winner=null;float best=-1;
            for(int i=0;i<branches.Count;i++){
                var b=branches[i];
                if(b.pending||clock<b.nextHit||b.mantle.Mass<.00002f)continue;
                float cross=1-Mathf.Abs(Vector3.Dot(b.pivot.forward,wind.normalized));
                float leverage=b.mantle.Length*(.18f+.82f*cross)*(.8f+.2f*Mathf.Sin(2.4f*i+clock));
                if(leverage>best){best=leverage;winner=b;}
            }
            if(winner==null)return;
            Excite(winner,winner.mantle.Marker,Mathf.Clamp01((speed-11)/13),dwarf?.26f:.44f,.14f);
            WindContacts++;nextWind=clock+1.8f;
        }
        /// <summary>Accumulate fresh snow in metres of loose snow per simulated second.</summary>
        public void Snowfall(float seconds,float rate)
        {
            if(seconds<=0||rate<=0||fall==null)return;
            fall.Snowfall(ContactPoint,air,seconds,rate);
            if(loaded>=capacity-1e-7f)return;
            recoveryMetres+=seconds*rate;recoveryTime+=seconds;
            if(recoveryTime<.16f && recoveryMetres<.015f)return;
            float before=loaded;loaded=0;
            foreach(var b in branches){b.mantle.Snowfall(recoveryMetres);loaded+=b.mantle.Mass;}
            RegrownVolume+=Mathf.Max(0,loaded-before);recoveryTime=0;recoveryMetres=0;
        }
        void Update()=>Advance(Time.deltaTime,true);
        internal void Advance(float delta,bool render)
        {
            if(fall==null)return;
            using var limbsSample=SnowProfiling.Limbs.Auto();
            float dt=Mathf.Max(0,delta);clock+=dt;
            for(int i=0;i<branches.Count;i++){
                var b=branches[i];float h=Mathf.Min(dt,.08f);
                int steps=Mathf.Max(1,Mathf.CeilToInt(h/.012f));
                for(int j=0;j<steps;j++){
                    float target=clock<b.holdUntil?b.holdAngle:0;
                    b.velocity+=(-(b.angle-target)*(dwarf?102:88)-b.velocity*4.5f)*(h/steps);
                    b.angle=Mathf.Clamp(b.angle+b.velocity*(h/steps),-21,23);
                }
                b.twist=Mathf.Clamp(air.magnitude*.19f,0,3.8f)*Mathf.Sin(clock*2.04f+i*1.72f);
                ApplyPose(b,b.twist);
                if(!b.pending)continue;
                b.peak=Mathf.Max(b.peak,b.angle);
                if(clock<b.armedAt+b.lag || clock<b.holdUntil || (b.velocity>-.3f && clock<b.armedAt+.61f))continue;
                b.pending=false;
                float loss=b.mantle.Break(b.strikePoint,b.unloadRadius,b.impulse,out var where);
                LastPeakBend=b.peak;
                loaded=Mathf.Max(0,loaded-loss);ReleasedVolume+=loss;
                if(loss<.000001f){DryContacts++;continue;}
                Released++;
                LastReleaseTime=clock;LastReleasePoint=b.pivot.TransformPoint(where);
                fall.Shed(LastReleasePoint,b.pivot.forward,air,loss);
            }
            fall.Tick(dt,air,Deposit,GroundHeight,render);
        }
        void OnDestroy()
        {
            foreach(var b in branches)if(b.pivot)b.pivot.localRotation=b.rest;
            foreach(var go in generated)if(go)Destroy(go);
            foreach(var item in owned)if(item)Destroy(item);
        }
    }
}
