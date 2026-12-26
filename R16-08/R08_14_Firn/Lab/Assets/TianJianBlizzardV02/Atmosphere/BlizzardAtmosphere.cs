using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.BlizzardV02
{
    [DisallowMultipleComponent]
    public sealed class BlizzardAtmosphere : MonoBehaviour
    {
        public Material flakeMaterial, mistMaterial;
        public LayerMask groundLayers = ~0;
        public int LiveParticles { get; private set; }
        public float FogDistance { get; private set; }
        public float LastExposure { get; private set; }
        public int GroundEmissions { get; private set; }
        public int PowderBursts { get; private set; }
        public int PowderParticlesEmitted { get; private set; }
        public int SnowCurtains => curtain ? curtain.particleCount : 0;
        static readonly float[] Radii = { 5.7f, 14f, 33f };
        static readonly float[] Rates = { 600, 1450, 1650 };
        static readonly string[] SnowNames = { "Near flakes","Mid flakes","Distant snowfall" };
        readonly ParticleSystem[] snow = new ParticleSystem[3];
        readonly Matrix4x4[] shelterMatrices = new Matrix4x4[12];
        readonly Vector4[] shelterBounds = new Vector4[12];
        WeatherManager manager;
        GameObject root;
        ParticleSystem drift, haze, curtain, powder, grains;
        Camera observer;
        AudioSource windAudio;
        Volume fogVolume;
        VolumeProfile fogProfile;
        Fog fog;
        Material ownFlakes, ownMist;
        float nextUpdate;
        int quality = -1;
        Vector3 lastFocus;
        bool haveFocus;

        void Start()
        {
            if (root) return;
            manager = GetComponent<WeatherManager>();
            root = new GameObject("Airborne snow field");
            root.transform.SetParent(transform, false);
            var shader = Resources.Load<Shader>("PassV02/AirborneSnow");
            if (!flakeMaterial) flakeMaterial = ownFlakes = new Material(shader);
            if (!mistMaterial)
            {
                mistMaterial = ownMist = new Material(shader);
                mistMaterial.SetFloat("_Mist", 1f);
            }
            observer=Camera.main;
            snow[0]=MakeParticles(SnowNames[0],flakeMaterial,.020f,.089f,.78f,.94f,true);
            snow[1]=MakeParticles(SnowNames[1],flakeMaterial,.031f,.086f,1.35f,.83f,true);
            snow[2]=MakeParticles(SnowNames[2],flakeMaterial,.046f,.134f,2.55f,.60f,true);
            drift = MakeParticles("Ground spindrift",mistMaterial,.24f,.68f,1.18f,.76f,true);
            haze = MakeParticles("Blowing snow veils",mistMaterial,1.3f,3.8f,1.72f,.37f,false);
            curtain = MakeParticles("Windward snow curtains",mistMaterial,6.6f,12f,2.8f,.43f,false);
            powder = MakeParticles("Contact powder",mistMaterial,.10f,.27f,.85f,.88f,false);
            grains = MakeParticles("Dislodged snow grains",flakeMaterial,.014f,.043f,.56f,.92f,true);
            var grainMain=grains.main;
            grainMain.gravityModifier=.72f;
            var powderMain=powder.main;
            powderMain.maxParticles=680;
            var powderSize=powder.sizeOverLifetime;
            powderSize.enabled=true;
            powderSize.size=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.EaseInOut(0,.44f,1,1.75f));
            Style(snow[0],-1,.85f,.012f,.020f);
            Style(snow[1],0,1.15f,.015f,.019f);
            Style(snow[2],0,.95f,.010f,.012f);
            Style(drift,1,2.15f,.12f,.18f);
            Style(haze,2,1,0,.29f);
            Style(curtain,3,1,0,.39f);
            Style(powder,4,1,0,.16f);
            Style(grains,0,.80f,.004f,.025f);
            SetAspect(haze,2.0f,.62f,.35f);
            SetAspect(curtain,1.65f,.82f,.42f);
            fogVolume = root.AddComponent<Volume>();
            fogVolume.isGlobal = true;
            fogVolume.priority = 12f;
            fogProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            fogVolume.sharedProfile = fogProfile;
            fog = fogProfile.Add<Fog>(false);
            fog.enabled.Override(true);
            fog.colorMode.Override(FogColorMode.SkyColor);
            fog.tint.Override(new Color(.62f,.74f,.85f));
            fog.albedo.Override(new Color(.72f,.82f,.91f));
            windAudio = root.AddComponent<AudioSource>();
            windAudio.loop = true;
            windAudio.playOnAwake = false;
        }

        static void SetAspect(ParticleSystem ps,float width,float height,float minimum)
        {
            var main=ps.main;
            var original=main.startSize;
            main.startSize3D=true;
            main.startSizeX=new ParticleSystem.MinMaxCurve(original.constantMin*width,original.constantMax*width);
            main.startSizeY=new ParticleSystem.MinMaxCurve(original.constantMin*height,original.constantMax*height);
            main.startSizeZ=1;
            var size=ps.sizeOverLifetime;
            size.enabled=true;
            size.size=new ParticleSystem.MinMaxCurve(1,AnimationCurve.EaseInOut(0,minimum,1,1.25f));
        }

        static void Style(ParticleSystem ps,float kind,float length,float streak,float maximum)
        {
            var renderer=ps.GetComponent<ParticleSystemRenderer>();
            renderer.lengthScale=length;
            renderer.velocityScale=streak;
            renderer.maxParticleSize=maximum;
            var block=new MaterialPropertyBlock();
            block.SetFloat("_LayerKind",kind);
            renderer.SetPropertyBlock(block);
        }

        ParticleSystem MakeParticles(string label, Material material, float minSize, float maxSize,
            float lifetime, float alpha, bool stretch)
        {
            var go = new GameObject(label);
            go.transform.SetParent(root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.startSpeed = 0;
            main.startSize = new ParticleSystem.MinMaxCurve(minSize,maxSize);
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime*.7f,lifetime*1.25f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(.54f,.66f,.81f,alpha*.65f),new Color(.92f,.96f,1f,alpha));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
            main.maxParticles = stretch ? 1024 : 110;
            var em = ps.emission;
            em.rateOverTime = 0;
            var shape = ps.shape;
            shape.enabled = false;
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = stretch ? .52f : .27f;
            noise.frequency = .46f;
            noise.scrollSpeed = .57f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            var colors = ps.colorOverLifetime;
            colors.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] {new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[] {new GradientAlphaKey(0f,0f),new GradientAlphaKey(1f,.12f),new GradientAlphaKey(.84f,.72f),new GradientAlphaKey(0f,1f)});
            colors.color = fade;
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            renderer.velocityScale = .018f;
            renderer.lengthScale = 1.05f;
            renderer.maxParticleSize = .20f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            ps.Play(false);
            return ps;
        }

        void Update()
        {
            if (!manager || !manager.Profile || Time.time < nextUpdate) return;
            var profile = manager.Profile;
            Vector3 p = manager.Focus ? manager.Focus.position : transform.position;
            int q = Mathf.Clamp(manager.Quality,0,2);
            float interval = q == 0 ? .17f : q == 1 ? .12f : .085f;
            nextUpdate = Time.time + interval;
            Vector3 wind = manager.WindAt(p);
            float cover = manager.ExposureAt(p);
            LastExposure = cover;
            float force = Mathf.Clamp01(wind.magnitude / 22f);
            float density = Mathf.Clamp01(profile.snowfall * profile.intensity);
            float countScale = q==0 ? .32f : q==1 ? .65f : 1f;
            float radiusScale = .60f + q * .20f;
            if(!observer || !observer.isActiveAndEnabled) observer=Camera.main;
            Vector3 eye=observer ? observer.transform.position : p+Vector3.up*1.6f;
            Vector3 forward=observer ? Vector3.ProjectOnPlane(observer.transform.forward,Vector3.up).normalized : transform.forward;
            if (forward.sqrMagnitude < .01f) forward=Vector3.forward;
            // Particle bands cover the space in front of the lens, including the third-person camera boom.
            Vector3 fieldCenter=(eye-p).sqrMagnitude<225f ? eye : p;
            float squall=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(6,23,wind.magnitude));
            float whiteout=density*density*squall;
            bool jumped = haveFocus && (lastFocus-p).sqrMagnitude > 400;
            haveFocus = true;
            lastFocus = p;
            LiveParticles = 0;
            for (int i=0; i<snow.Length; i++)
            {
                var ps = snow[i];
                if (jumped) ps.Clear(false);
                float radius = Radii[i] * radiusScale;
                ps.transform.position = fieldCenter + forward*(radius*.57f)+Vector3.up*(i*.7f)
                    -Vector3.ClampMagnitude(wind*(.32f+i*.21f),radius*1.05f);
                if (quality != q)
                {
                    var main=ps.main;
                    main.maxParticles=Mathf.CeilToInt(Rates[i]*(2f+i)*countScale);
                    var shape=ps.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(radius*2,radius*(.94f+i*.09f),radius*2);
                }
                var em = ps.emission;
                em.rateOverTime = Rates[i] * countScale * density * Mathf.Lerp(.58f,1.60f,squall)
                    * (i == 0 ? Mathf.Lerp(.28f,1f,cover) : 1f);
                var velocity = ps.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                // Outer snowfall remains visible beyond the overhang while the observer is indoors.
                Vector3 flow = cover < .95f && i > 0 ? manager.WindAt(p + Vector3.up*(radius+6f)) : wind;
                velocity.x = new ParticleSystem.MinMaxCurve(flow.x - .55f, flow.x + .55f);
                velocity.y = new ParticleSystem.MinMaxCurve(-3.3f,-.89f);
                velocity.z = new ParticleSystem.MinMaxCurve(flow.z - .55f,flow.z + .55f);
                if (!haveSeeded || jumped)
                {
                    // Enter a populated storm, including when a camera cut teleports the observer.
                    ps.Simulate(.74f+i*.36f,false,false,false);
                    ps.Play(false);
                }
                LiveParticles += ps.particleCount;
            }
            UpdateShelters(p, Radii[2]*radiusScale*1.52f);
            haveSeeded=true;
            // Mix extinction coefficients, so a nearly full storm cannot borrow hundreds of
            // metres of clear-air visibility from a small unfilled fraction of the intensity slider.
            float stormPath=Mathf.Max(8f,profile.visibility*Mathf.Lerp(1.48f,.65f,squall));
            FogDistance = 1f/Mathf.Lerp(1f/850f,1f/stormPath,density*density);
            fogVolume.weight = Mathf.SmoothStep(0f,1f,Mathf.Min(1f,density*6f));
            fog.meanFreePath.Override(FogDistance);
            fog.baseHeight.Override(p.y - 3f);
            fog.maximumHeight.Override(p.y + 110f);
            fog.enableVolumetricFog.Override(q > 0);
            fog.depthExtent.Override(48f+q*24f);
            Shader.SetGlobalVector("_TJBlizzardAir",new Vector4(1f/FogDistance,wind.x,wind.z,whiteout));
            if (jumped)
            {
                drift.Clear(false); haze.Clear(false); curtain.Clear(false);
            }
            if (density > .015f && force > .025f)
            {
                EmitSpindrift(p,forward,wind,density,force,q);
                if(whiteout>.12f) EmitCurtain(fieldCenter,forward,wind,whiteout,q);
            }
            LiveParticles += drift.particleCount + haze.particleCount + curtain.particleCount + powder.particleCount + grains.particleCount;
            if (windAudio.clip != profile.windLoop)
            {
                windAudio.Stop();
                windAudio.clip = profile.windLoop;
            }
            if (windAudio.clip && !windAudio.isPlaying) windAudio.Play();
            windAudio.volume = Mathf.Lerp(.018f,.62f,force)*profile.intensity*Mathf.Lerp(.34f,1f,cover);
            windAudio.pitch = Mathf.Lerp(.75f,1.17f,force);
            quality = q;
        }

        void UpdateShelters(Vector3 focus, float radius)
        {
            int count=0;
            foreach(var shelter in WindShelter.Active)
            {
                var tr = shelter.transform;
                Vector3 center = tr.TransformPoint(shelter.center);
                if ((center-focus).magnitude > radius + Vector3.Scale(tr.lossyScale,shelter.size).magnitude) continue;
                shelterMatrices[count] = Matrix4x4.Translate(-shelter.center)*tr.worldToLocalMatrix;
                shelterBounds[count] = new Vector4(shelter.size.x*.5f,shelter.size.y*.5f,shelter.size.z*.5f,shelter.transmission);
                if (++count == shelterMatrices.Length) break;
            }
            if(count>0)
            {
                Shader.SetGlobalMatrixArray("_TJShelterMatrices", shelterMatrices);
                Shader.SetGlobalVectorArray("_TJShelterBounds", shelterBounds);
            }
            Shader.SetGlobalInt("_TJShelterCount",count);
            Shader.SetGlobalVector("_TJWeatherFocus",new Vector4(focus.x,focus.y,focus.z,radius));
        }

        bool haveSeeded;

        void EmitCurtain(Vector3 eye,Vector3 forward,Vector3 wind,float whiteout,int qualityLevel)
        {
            if(Random.value>Mathf.Lerp(.30f,.93f,whiteout)) return;
            Vector3 right=Vector3.Cross(Vector3.up,forward);
            float range=Random.Range(15f,31f+qualityLevel*4);
            var ep=new ParticleSystem.EmitParams();
            ep.position=eye+forward*range+right*Random.Range(-range*.72f,range*.72f)+Vector3.up*Random.Range(-1.5f,6f)-wind*.47f;
            ep.velocity=wind*Random.Range(.32f,.54f)+Vector3.up*Random.Range(-.13f,.19f);
            curtain.Emit(ep,1);
        }

        void EmitSpindrift(Vector3 p,Vector3 forward,Vector3 wind,float density,float force,int q)
        {
            Vector3 right=Vector3.Cross(Vector3.up,forward);
            for (int i=0;i<3+q;i++)
            {
                float depth=i==0 ? Random.Range(0f,4f) : Random.Range(-2f,13f);
                Vector3 origin=p+forward*depth+right*Random.Range(-5f,5f)-wind*.22f+Vector3.up*3.8f;
                if (!Physics.Raycast(origin, Vector3.down, out var hit, 12f, groundLayers,QueryTriggerInteraction.Ignore)) continue;
                if (hit.normal.y < .45f || hit.rigidbody || manager.ExposureAt(hit.point+hit.normal*.15f)<.2f) continue;
                Vector3 tangent = Vector3.ProjectOnPlane(manager.WindAt(hit.point+hit.normal*.15f),hit.normal);
                if (tangent.sqrMagnitude < 1f) continue;
                var ep = new ParticleSystem.EmitParams();
                int streaks=1+Mathf.RoundToInt(3*density*force);
                for(int s=0;s<streaks;s++)
                {
                    ep.position=hit.point+hit.normal*Random.Range(.07f,.20f)+Vector3.ProjectOnPlane(Random.insideUnitSphere*.22f,hit.normal);
                    ep.velocity = tangent * Random.Range(.34f,.65f) + hit.normal * Random.Range(.03f,.25f);
                    drift.Emit(ep,1);
                }
                GroundEmissions++;
                if (i<2 && Random.value < .70f*density)
                {
                    ep.position=hit.point+hit.normal*Random.Range(.27f,.78f);
                    ep.velocity = tangent * Random.Range(.25f,.40f) + hit.normal*.09f;
                    haze.Emit(ep,1);
                }
            }
        }

        public void EmitPowder(Vector3 point, Vector3 normal, float strength)
        {
            EmitPowder(point,normal,strength,Vector3.zero,.06f);
        }
        public void EmitPowder(Vector3 point,Vector3 normal,float strength,Vector3 impulse)
        {
            EmitPowder(point,normal,strength,impulse,.10f);
        }
        public void EmitPowder(Vector3 point,Vector3 normal,float strength,Vector3 throwVelocity,float radius)
        {
            if (!powder || !manager || strength<=0) return;
            strength = Mathf.Clamp01(strength);
            int count = Mathf.Max(1,Mathf.RoundToInt((10+manager.Quality*5)*strength));
            Vector3 wind = manager.WindAt(point);
            Vector3 carried=wind*.075f+Vector3.ClampMagnitude(throwVelocity,7f)*.52f;
            radius=Mathf.Clamp(radius,.02f,1.5f);
            for(int i=0;i<count;i++)
            {
                var ep = new ParticleSystem.EmitParams();
                Vector3 radial=Vector3.ProjectOnPlane(Random.insideUnitSphere,normal);
                ep.position = point+normal*.055f+radial*radius;
                ep.velocity = carried + radial*(.58f+strength*.94f) + normal*Random.Range(.28f,.8f+strength*1.16f);
                ep.startSize=Random.Range(.10f,.22f)*(.66f+strength*1.4f);
                powder.Emit(ep,1);
                if((i&1)==0 && strength>.26f)
                {
                    ep.startSize=Random.Range(.013f,.046f)*(.65f+strength);
                    ep.velocity=radial*Random.Range(1.3f,3.2f)*strength+throwVelocity*.5f+normal*Random.Range(1.0f,2.7f);
                    grains.Emit(ep,1);
                }
            }
            PowderBursts++;
            PowderParticlesEmitted+=count;
        }

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (!root && transform.Find("Airborne snow field") is Transform existing) root=existing.gameObject;
            if (!root) return;
            if (!root.transform.Find("Windward snow curtains"))
            {
                var previousVolume=root.GetComponent<Volume>();
                if(previousVolume && previousVolume.sharedProfile)
                {
                    if(previousVolume.sharedProfile.TryGet<Fog>(out var previousFog)) Destroy(previousFog);
                    Destroy(previousVolume.sharedProfile);
                }
                root.SetActive(false);
                Destroy(root);
                root=null;
                Start();
                return;
            }
            // Editor script reload preserves native objects but not readonly managed arrays.
            if (!snow[0])
            {
                manager=GetComponent<WeatherManager>();
                for(int i=0;i<snow.Length;i++) snow[i]=root.transform.Find(SnowNames[i]).GetComponent<ParticleSystem>();
                drift=root.transform.Find("Ground spindrift").GetComponent<ParticleSystem>();
                haze=root.transform.Find("Blowing snow veils").GetComponent<ParticleSystem>();
                powder=root.transform.Find("Contact powder").GetComponent<ParticleSystem>();
                grains=root.transform.Find("Dislodged snow grains").GetComponent<ParticleSystem>();
                curtain=root.transform.Find("Windward snow curtains").GetComponent<ParticleSystem>();
                windAudio=root.GetComponent<AudioSource>();
                fogVolume=root.GetComponent<Volume>();
                fogProfile=fogVolume.sharedProfile;
                fogProfile.TryGet<Fog>(out fog);
                quality=-1;
            }
            root.SetActive(true);
            foreach(var layer in snow) if(!layer.isPlaying) layer.Play(false);
            if(!drift.isPlaying) drift.Play(false);
            if(!haze.isPlaying) haze.Play(false);
            if(!curtain.isPlaying) curtain.Play(false);
            if(!grains.isPlaying) grains.Play(false);
            if(!powder.isPlaying) powder.Play(false);
        }
        void OnDisable()
        {
            if(root) root.SetActive(false);
            Shader.SetGlobalInt("_TJShelterCount",0);
            Shader.SetGlobalVector("_TJBlizzardAir",Vector4.zero);
        }
        void OnDestroy()
        {
            if(ownMist) Destroy(ownMist);
            if(ownFlakes) Destroy(ownFlakes);
            if(fog) Destroy(fog);
            if(fogProfile) Destroy(fogProfile);
            if(root) Destroy(root);
        }
    }
}
