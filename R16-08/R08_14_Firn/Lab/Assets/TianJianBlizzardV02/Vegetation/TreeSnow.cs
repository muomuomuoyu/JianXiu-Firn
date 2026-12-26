using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02
{
    [DisallowMultipleComponent]
    public sealed class TreeSnow : MonoBehaviour
    {
        public bool dwarfJuniper;
        public int seed=7181;
        [Min(.5f)] public float height=4.8f;
        [Tooltip("Body that can brush the branches. Defaults to the weather focus.")]
        public Transform actor;
        public int BodyReleases { get; private set; }
        public int WeaponReleases { get; private set; }
        public int WindReleases { get; private set; }
        public int ClumpsEmitted { get; private set; }
        public int PowderEmitted { get; private set; }
        public Vector3 LastReleasePosition { get; private set; }
        public Vector3 ContactPoint { get; private set; }
        public float RemainingSnow01 => supportingCapacity>.01f ? Mathf.Clamp01(1-totalMissing/supportingCapacity) : 0;
        public float LastReleasedMass { get; private set; }
        sealed class Branch
        {
            public Transform hinge;
            public Quaternion rest;
            public TreeSnowGeometry.Pillow[] pillows;
            public Vector3[] source, working;
            public Mesh snow;
            public float[] load, capacity, refillAfter;
            public float bend, speed;
        }
        readonly List<Mesh> ownedMeshes=new List<Mesh>();
        Branch[] branches;
        TreeSnowGrove grove;
        float nextBody,nextWeapon,nextWind,nextRecovery,totalMissing,supportingCapacity;
        Vector3 lastActor;
        bool haveActorPosition;
        System.Random random;
        void Start()
        {
            grove=TreeSnowGrove.In(gameObject.scene);
            random=new System.Random(seed);
            var limbs=TreeSnowGeometry.Limbs(height,dwarfJuniper,true,random);
            branches=new Branch[limbs.Length];
            var trunk=TreeSnowGeometry.Trunk(height,dwarfJuniper).Mesh("Fissured trunk");
            ownedMeshes.Add(trunk);
            TreeSnowGrove.Draw("Twisted heartwood",transform,trunk,new[]{grove.Bark});
            for(int i=0;i<limbs.Length;i++) {
                var b=limbs[i];
                var hinge=new GameObject("Snow-bearing bough "+(i+1)).transform;
                hinge.SetParent(transform,false);
                hinge.SetLocalPositionAndRotation(b.root,b.rotation);
                TreeSnowGeometry.Bough(b,true,random,out var crown,out var pads);
                var needles=crown.Mesh("Bark and needle sprays");
                var snow=pads.Mesh("Wind-packed branch shelves");
                snow.MarkDynamic(); ownedMeshes.Add(needles); ownedMeshes.Add(snow);
                TreeSnowGrove.Draw("Wood and needles",hinge,needles,grove.WoodAndNeedles);
                TreeSnowGrove.Draw("Supported snow",hinge,snow,new[]{grove.Snow});
                var branch=new Branch { hinge=hinge,rest=b.rotation,snow=snow,pillows=pads.pillows.ToArray(),
                    source=pads.vertices.ToArray(),working=pads.vertices.ToArray(),load=new float[pads.pillows.Count],capacity=new float[pads.pillows.Count],
                    refillAfter=new float[pads.pillows.Count] };
                branches[i]=branch;
                if(i==0) {
                    float nearest=float.MaxValue;
                    foreach(var patch in branch.pillows) {
                        float delta=Mathf.Abs(patch.seat.z-b.span*.73f)+Mathf.Abs(patch.seat.x)*.5f;
                        if(delta<nearest) {nearest=delta;ContactPoint=hinge.TransformPoint(patch.seat);}
                    }
                }
            }
            SettleInitialSnow();
            nextWind=Time.time+8f+(float)random.NextDouble()*4;
        }
        void SettleInitialSnow()
        {
            var weather=WeatherManager.Active;
            var wind=weather ? Vector3.ProjectOnPlane(weather.WindAt(transform.position),Vector3.up).normalized : Vector3.zero;
            float settled=weather ? Mathf.Clamp01(weather.Accumulation*1.14f) : 1f;
            // Deposit on actual supporting forks. The upper canopy intercepts snowfall before
            // it reaches lower inner shoots; the outer leeward shelves retain a deeper lip.
            var locations=new Vector3[branches.Length][];
            for(int j=0;j<branches.Length;j++) {
                var b=branches[j];locations[j]=new Vector3[b.pillows.Length];
                for(int i=0;i<b.pillows.Length;i++) locations[j][i]=b.hinge.TransformPoint(b.pillows[i].seat);
            }
            float influence=dwarfJuniper?.22f:.41f;
            for(int j=0;j<branches.Length;j++) {
                var b=branches[j];
                for(int i=0;i<b.pillows.Length;i++) {
                    Vector3 p=locations[j][i];
                    float sky=1;
                    for(int k=0;k<branches.Length;k++) {
                        if(k==j)continue;
                        foreach(var overhead in locations[k]) {
                            Vector3 d=overhead-p;
                            if(d.y<=influence*.42f || d.y>2.7f)continue;
                            float coverage=1-(d.x*d.x+d.z*d.z)/(influence*influence);
                            if(coverage>0)sky=Mathf.Min(sky,1-.86f*coverage);
                        }
                    }
                    float lee=Vector3.Dot(wind,Vector3.ProjectOnPlane(p-transform.position,Vector3.up).normalized);
                    float exposure=weather?weather.ExposureAt(p):1;
                    float cap=Mathf.Clamp01((.55f+.4f*sky+.10f*lee)*exposure);
                    b.capacity[i]=cap;b.load[i]=cap*settled;
                    supportingCapacity+=cap;totalMissing+=cap-b.load[i];
                    SetShape(b,i);
                }
                b.snow.vertices=b.working;
            }
        }
        void OnEnable() => BlizzardTestWalker.FoliageStrike+=WeaponSweep;
        void OnDisable() => BlizzardTestWalker.FoliageStrike-=WeaponSweep;

        void LateUpdate()
        {
            if(branches==null || !WeatherManager.Active) return;
            var weather=WeatherManager.Active;
            var probe=actor ? actor : weather.Focus;
            float t=Time.time,dt=Time.deltaTime;
            Vector3 wind=weather.WindAt(transform.position);
            for(int i=0;i<branches.Length;i++) {
                var b=branches[i];
                float slow=t*1.41f+i*.41f+seed*.013f;
                float sway=Mathf.Min(4.2f,wind.magnitude*.13f)*
                    (.7f*Mathf.Sin(slow)+.3f*Mathf.Sin(slow*2.37f));
                float d=Mathf.Min(.04f,dt);
                b.speed+=(-b.bend*77f-b.speed*6.9f)*d;
                b.bend+=b.speed*d;
                b.hinge.localRotation=b.rest*Quaternion.Euler(b.bend+sway,0,sway*.46f);
            }
            if(probe) {
                Vector3 p=probe.position;
                if(haveActorPosition && t>=nextBody && (p-transform.position).sqrMagnitude<20f &&
                    (p-lastActor).sqrMagnitude>.000006f && (p-lastActor).sqrMagnitude<1f) {
                    var lower=p+Vector3.up*.21f; var upper=p+Vector3.up*1.74f;
                    if(Touch(lower,upper,.49f, .52f, true)) { BodyReleases++; nextBody=t+.36f; }
                }
                lastActor=p; haveActorPosition=true;
            }
            if(t>=nextWind) {
                nextWind=t+1.6f+(float)random.NextDouble()*1.7f;
                if(wind.sqrMagnitude>Mathf.Pow(17.5f+(float)random.NextDouble()*5,2)) {
                    int branch=random.Next(2,branches.Length);
                    var b=branches[branch];int pad=random.Next(b.pillows.Length);
                    if(b.load[pad]>.68f) {
                        Release(b,pad,.38f,wind); WindReleases++;
                        nextWind=t+5.5f+(float)random.NextDouble()*4f;
                    }
                }
            }
            if(t>=nextRecovery) {
                nextRecovery=t+.45f;
                float snowRate=weather.Profile ? weather.Profile.snowfall*weather.Profile.intensity : 0;
                if(snowRate>.01f) Refill(t,snowRate*.45f*.023f);
            }
        }
        public void WeaponSweep(Vector3 from,Vector3 to,float strength)
        {
            if(branches==null || Time.time<nextWeapon || (to-transform.position).sqrMagnitude>32f) return;
            // The input is the actual swept blade; allow for the width of the loaded spray.
            if(Touch(from,to,dwarfJuniper?.22f:.30f,Mathf.Clamp(strength,.75f,1.3f),false)) {
                WeaponReleases++; nextWeapon=Time.time+.34f;
            }
        }
        bool Touch(Vector3 from,Vector3 to,float radius,float impulse,bool overhead)
        {
            Vector3 segment=to-from;
            float denom=Mathf.Max(.00001f,segment.sqrMagnitude);
            float best=radius*radius;
            Branch branch=null;int selected=0;
            foreach(var b in branches) {
                for(int i=0;i<b.pillows.Length;i++) {
                    if(b.load[i]<.36f) continue;
                    Vector3 pos=b.hinge.TransformPoint(b.pillows[i].seat);
                    Vector3 near=from+segment*Mathf.Clamp01(Vector3.Dot(pos-from,segment)/denom);
                    Vector3 v=pos-near;
                    // Passing directly under a laden limb shakes loose projecting tips at head height.
                    if(overhead && v.y>0 && v.y<.63f) v.y*=.63f;
                    if(v.sqrMagnitude>=best) continue;
                    best=v.sqrMagnitude;branch=b;selected=i;
                }
            }
            if(branch==null) return false;
            Vector3 wind=WeatherManager.Active?WeatherManager.Active.WindAt(to):Vector3.zero;
            Release(branch,selected,impulse,wind);
            if(!overhead) {
                // A hard blow also unloads the closest overlapping fork. Nearby, unconnected
                // parts of the canopy retain their loads for a visible before/after comparison.
                Vector3 seat=branch.hinge.TransformPoint(branch.pillows[selected].seat);
                float limit=dwarfJuniper?.28f:.48f;
                float nearest=limit*limit;Branch neighbor=null;int other=0;
                foreach(var b in branches) {
                    if(b==branch)continue;
                    for(int i=0;i<b.pillows.Length;i++) {
                        if(b.load[i]<.55f)continue;
                        float delta=(b.hinge.TransformPoint(b.pillows[i].seat)-seat).sqrMagnitude;
                        if(delta>=nearest)continue;
                        nearest=delta;neighbor=b;other=i;
                    }
                }
                if(neighbor!=null) {
                    float first=LastReleasedMass;
                    Release(neighbor,other,impulse*.69f,wind);
                    LastReleasedMass+=first;LastReleasePosition=seat;
                }
            }
            return true;
        }
        void Release(Branch b,int selected,float strength,Vector3 wind)
        {
            Vector3 epicenter=b.pillows[selected].seat;
            float neighborhood=Mathf.Lerp(.28f,1.24f,Mathf.Clamp01(strength))*(dwarfJuniper?.67f:1f);
            float total=0; int pieces=0;
            for(int i=0;i<b.load.Length;i++) {
                float distance=Vector3.Distance(epicenter,b.pillows[i].seat);
                if(distance>neighborhood || b.load[i]<.12f) continue;
                float removed=Mathf.Min(b.load[i],(1-.33f*distance/neighborhood)*Mathf.Min(1,strength*1.54f));
                b.load[i]-=removed; totalMissing+=removed;total+=removed;
                b.refillAfter[i]=Time.time+12f+(float)random.NextDouble()*22f;
                SetShape(b,i);
                Vector3 seat=b.hinge.TransformPoint(b.pillows[i].seat);
                int chunks=Mathf.Max(1,Mathf.RoundToInt((dwarfJuniper?4:6)*removed));
                int dust=Mathf.Max(2,Mathf.RoundToInt((dwarfJuniper?10:17)*removed));
                grove.Shed(seat,b.hinge.forward,wind,removed,chunks,dust);
                ClumpsEmitted+=chunks;PowderEmitted+=dust;pieces++;
            }
            if(pieces==0) return;
            b.snow.vertices=b.working;
            b.speed-=Mathf.Lerp(48f,110f,Mathf.Clamp01(strength));
            LastReleasePosition=b.hinge.TransformPoint(epicenter);LastReleasedMass=total;
        }
        void Refill(float t,float increment)
        {
            foreach(var b in branches) {
                bool changed=false;
                for(int i=0;i<b.load.Length;i++) {
                    if(b.load[i]>=b.capacity[i] || t<b.refillAfter[i]) continue;
                    float previous=b.load[i]; b.load[i]=Mathf.Min(b.capacity[i],previous+increment);
                    totalMissing=Mathf.Max(0,totalMissing-(b.load[i]-previous));
                    SetShape(b,i);changed=true;
                }
                if(changed) b.snow.vertices=b.working;
            }
        }
        static void SetShape(Branch b,int i)
        {
            var pad=b.pillows[i];float f=b.load[i];
            float span=Mathf.Sqrt(f);
            for(int v=pad.firstVertex;v<pad.firstVertex+pad.vertexCount;v++) {
                Vector3 delta=b.source[v]-pad.seat;
                b.working[v]=pad.seat+new Vector3(delta.x*span,delta.y*f,delta.z*span);
            }
        }
        void OnDestroy() { foreach(var mesh in ownedMeshes) if(mesh) Destroy(mesh); }
    }

    internal sealed class TreeSnowGrove : MonoBehaviour
    {
        public Material Bark,Needle,NewNeedle,Snow;
        public Material[] WoodAndNeedles;
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        readonly System.Random rng=new System.Random(301);
        ParticleSystem clods,powder;
        public static TreeSnowGrove In(Scene scene)
        {
            foreach(var root in scene.GetRootGameObjects()) if(root.TryGetComponent<TreeSnowGrove>(out var existing)) return existing;
            var holder=new GameObject("Loaded mountain pine materials and snow");
            SceneManager.MoveGameObjectToScene(holder,scene);
            var g=holder.AddComponent<TreeSnowGrove>(); g.Initialize();
            return g;
        }
        Material Lit(string label,Color c,float smooth)
        {
            var m=new Material(Shader.Find("HDRP/Lit")){name=label,enableInstancing=true};
            m.SetColor("_BaseColor",c);m.SetFloat("_Smoothness",smooth);
            owned.Add(m);return m;
        }
        void Initialize()
        {
            Bark=Lit("Red cedar bark",new Color(.19f,.113f,.076f),.21f);
            Needle=Lit("Weathered blue-green needles",new Color(.087f,.172f,.126f),.24f);
            NewNeedle=Lit("Pine shoot tips",new Color(.157f,.274f,.179f),.29f);
            Snow=Lit("Fine-grained branch snow",new Color(.83f,.89f,.925f),.31f);
            WoodAndNeedles=new[]{Bark,Needle,NewNeedle};
            clods=Pool("Falling branch loads",true);
            var geo=new TreeSnowGeometry.Geometry(1);
            // A broken piece of cornice with one fractured edge and an uneven crown.
            Vector3[] v={new(-.60f,-.21f,-.30f),new(.39f,-.39f,-.45f),new(.67f,-.26f,.12f),new(.35f,-.12f,.53f),
                new(-.46f,-.23f,.32f),new(-.40f,.25f,-.22f),new(.31f,.30f,-.27f),new(.43f,.16f,.32f),new(-.33f,.34f,.23f),new(.05f,.43f,-.02f)};
            geo.vertices.AddRange(v);
            geo.faces[0].AddRange(new[]{0,1,2,0,2,3,0,3,4,0,5,6,0,6,1,1,6,7,1,7,2,2,7,3,3,7,8,3,8,4,4,8,5,4,5,0,5,8,9,8,7,9,7,6,9,6,5,9});
            var chunk=geo.Mesh("Detached wind-packed snow fragment");owned.Add(chunk);
            var cr=clods.GetComponent<ParticleSystemRenderer>();cr.renderMode=ParticleSystemRenderMode.Mesh;
            cr.mesh=chunk; cr.sharedMaterial=Snow;cr.shadowCastingMode=ShadowCastingMode.On;
            var collision=clods.collision;collision.enabled=true;collision.type=ParticleSystemCollisionType.World;
            collision.mode=ParticleSystemCollisionMode.Collision3D;collision.quality=ParticleSystemCollisionQuality.Low;
            collision.dampen=.75f;collision.bounce=.14f;collision.lifetimeLoss=.76f;collision.radiusScale=.26f;
            powder=Pool("Airborne branch powder",false);
            var air=WeatherManager.Active ? WeatherManager.Active.GetComponent<BlizzardAtmosphere>() : null;
            var mist=air ? air.mistMaterial : null;
            if(!mist) {
                mist=new Material(Shader.Find("TianJian/BlizzardV02/AirborneSnow"));mist.SetFloat("_Mist",1);owned.Add(mist);
            }
            powder.GetComponent<ParticleSystemRenderer>().sharedMaterial=mist;
            var color=powder.colorOverLifetime;color.enabled=true;
            var fade=new Gradient();
            fade.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(.54f,0),new GradientAlphaKey(.8f,.14f),new GradientAlphaKey(0,1)});
            color.color=fade;
            var size=powder.sizeOverLifetime;size.enabled=true;
            size.size=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.EaseInOut(0,.35f,1,1.6f));
            var spin=clods.rotationOverLifetime;spin.enabled=true;spin.separateAxes=true;
            spin.x=new ParticleSystem.MinMaxCurve(-1.6f,1.6f);spin.z=new ParticleSystem.MinMaxCurve(-2.2f,2.2f);
            clods.Play();powder.Play();
        }
        ParticleSystem Pool(string label,bool heavy)
        {
            var go=new GameObject(label);go.transform.SetParent(transform,false);
            var p=go.AddComponent<ParticleSystem>();p.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=p.main;main.playOnAwake=false;main.loop=true;main.maxParticles=heavy?320:1300;
            main.simulationSpace=ParticleSystemSimulationSpace.World;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
            main.gravityModifier=heavy?.95f:.19f;main.startRotation3D=heavy;
            var emit=p.emission;emit.enabled=false;var shape=p.shape;shape.enabled=false;
            p.GetComponent<ParticleSystemRenderer>().maxParticleSize=.18f;
            return p;
        }
        float R(float a,float b) => Mathf.Lerp(a,b,(float)rng.NextDouble());
        public void Shed(Vector3 seat,Vector3 radial,Vector3 wind,float strength,int count,int dust)
        {
            for(int i=0;i<count+dust;i++) {
                bool heavy=i<count;
                var offset=new Vector3(R(-.13f,.13f),R(-.025f,.055f),R(-.12f,.12f));
                var ep=new ParticleSystem.EmitParams {
                    position=seat+offset,velocity=wind*(heavy?R(.015f,.052f):R(.05f,.14f))+
                        (radial*R(.12f,.58f)+offset*3f)*strength+Vector3.up*(heavy?R(-.68f,.18f):R(-.62f,.34f)),
                    startSize=heavy?R(.068f,.19f)*Mathf.Lerp(.72f,1.24f,strength):R(.15f,.4f),
                    startLifetime=heavy?R(.85f,1.7f):R(.65f,1.55f),
                    startColor=heavy?Color.white:new Color(.83f,.90f,.96f,R(.24f,.61f)) };
                if(heavy) ep.rotation3D=new Vector3(R(0,320),R(0,320),R(0,320));
                (heavy?clods:powder).Emit(ep,1);
            }
        }
        public static GameObject Draw(string name,Transform parent,Mesh mesh,Material[] materials)
        {
            var node=new GameObject(name);node.transform.SetParent(parent,false);
            node.AddComponent<MeshFilter>().sharedMesh=mesh;
            node.AddComponent<MeshRenderer>().sharedMaterials=materials;
            return node;
        }
        internal void Own(Mesh mesh) => owned.Add(mesh);
        void OnDestroy() { foreach(var obj in owned) if(obj) Destroy(obj); }
    }
}
