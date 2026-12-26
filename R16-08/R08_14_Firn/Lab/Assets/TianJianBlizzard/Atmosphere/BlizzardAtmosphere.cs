using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.Blizzard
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
        static readonly float[] Radii = { 7f, 19f, 42f };
        static readonly float[] Rates = { 175, 340, 310 };
        static readonly string[] SnowNames = { "Near flakes","Mid flakes","Distant snowfall" };
        readonly ParticleSystem[] snow = new ParticleSystem[3];
        readonly Matrix4x4[] shelterMatrices = new Matrix4x4[12];
        readonly Vector4[] shelterBounds = new Vector4[12];
        WeatherManager manager;
        GameObject root;
        ParticleSystem drift, haze, powder;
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
            var shader = Resources.Load<Shader>("AirborneSnow");
            if (!flakeMaterial) flakeMaterial = ownFlakes = new Material(shader);
            if (!mistMaterial)
            {
                mistMaterial = ownMist = new Material(shader);
                mistMaterial.SetFloat("_Mist", 1f);
            }
            for (int i = 0; i < snow.Length; i++)
                snow[i] = MakeParticles(SnowNames[i],
                    flakeMaterial, .018f + .024f*i, .055f + .065f*i, 1.6f + i*.6f, .73f, true);
            drift = MakeParticles("Ground spindrift", mistMaterial,.22f,.75f,.63f,.46f,true);
            haze = MakeParticles("Blowing snow veils",mistMaterial,2.4f,5.1f,2.8f,.14f,false);
            powder = MakeParticles("Contact powder",mistMaterial,.055f,.23f,.58f,.78f,false);
            fogVolume = root.AddComponent<Volume>();
            fogVolume.isGlobal = true;
            fogVolume.priority = 12f;
            fogProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            fogVolume.sharedProfile = fogProfile;
            fog = fogProfile.Add<Fog>(false);
            fog.enabled.Override(true);
            fog.colorMode.Override(FogColorMode.SkyColor);
            fog.tint.Override(new Color(.65f,.76f,.9f));
            fog.albedo.Override(new Color(.8f,.88f,.98f));
            windAudio = root.AddComponent<AudioSource>();
            windAudio.loop = true;
            windAudio.playOnAwake = false;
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
            main.maxParticles = stretch ? 1024 : 110;
            var em = ps.emission;
            em.rateOverTime = 0;
            var shape = ps.shape;
            shape.enabled = false;
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = .37f;
            noise.frequency = .35f;
            noise.scrollSpeed = .43f;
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
            float interval = q == 0 ? .2f : q == 1 ? .13f : .095f;
            nextUpdate = Time.time + interval;
            Vector3 wind = manager.WindAt(p);
            float cover = manager.ExposureAt(p);
            LastExposure = cover;
            float force = Mathf.Clamp01(wind.magnitude / 22f);
            float density = Mathf.Clamp01(profile.snowfall * profile.intensity);
            float countScale = .32f + q * .34f;
            float radiusScale = .60f + q * .20f;
            bool jumped = haveFocus && (lastFocus-p).sqrMagnitude > 400;
            haveFocus = true;
            lastFocus = p;
            LiveParticles = 0;
            for (int i=0; i<snow.Length; i++)
            {
                var ps = snow[i];
                if (jumped) ps.Clear(false);
                float radius = Radii[i] * radiusScale;
                ps.transform.position = p + Vector3.up*(i+1) - Vector3.ClampMagnitude(wind*.50f,radius*.65f);
                if (quality != q)
                {
                    var main=ps.main;
                    main.maxParticles=Mathf.CeilToInt(Rates[i]*(3.2f+i)*countScale);
                    var shape=ps.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Box;
                    shape.scale = new Vector3(radius*2,radius*1.35f,radius*2);
                }
                var em = ps.emission;
                em.rateOverTime = Rates[i] * countScale * density * Mathf.Lerp(.65f,1.55f,force)
                    * (i == 0 ? Mathf.Lerp(.28f,1f,cover) : 1f);
                var velocity = ps.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                // Outer snowfall remains visible beyond the overhang while the observer is indoors.
                Vector3 flow = cover < .95f && i > 0 ? manager.WindAt(p + Vector3.up*(radius+6f)) : wind;
                velocity.x = new ParticleSystem.MinMaxCurve(flow.x - .55f, flow.x + .55f);
                velocity.y = new ParticleSystem.MinMaxCurve(-3.1f,-1.05f);
                velocity.z = new ParticleSystem.MinMaxCurve(flow.z - .55f,flow.z + .55f);
                LiveParticles += ps.particleCount;
            }
            UpdateShelters(p, Radii[2]*radiusScale*1.52f);
            FogDistance = Mathf.Lerp(850f, Mathf.Max(9,profile.visibility) * Mathf.Lerp(1f,.74f,force),density);
            fogVolume.weight = Mathf.Max(density,force*.5f);
            fog.meanFreePath.Override(FogDistance);
            fog.baseHeight.Override(p.y - 3f);
            fog.maximumHeight.Override(p.y + 110f);
            fog.enableVolumetricFog.Override(q > 0);
            fog.depthExtent.Override(48f+q*24f);
            if (density > .015f && force > .025f)
                EmitSpindrift(p, wind, density, force, q);
            LiveParticles += drift.particleCount + haze.particleCount + powder.particleCount;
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

        void EmitSpindrift(Vector3 p, Vector3 wind, float density, float force, int q)
        {
            for (int i=0;i<2+q;i++)
            {
                Vector2 offset = Random.insideUnitCircle*(7f+q*2f);
                Vector3 origin=p+new Vector3(offset.x,3.8f,offset.y);
                if (!Physics.Raycast(origin, Vector3.down, out var hit, 12f, groundLayers,QueryTriggerInteraction.Ignore)) continue;
                if (hit.normal.y < .45f || hit.rigidbody || manager.ExposureAt(hit.point+hit.normal*.15f)<.2f) continue;
                Vector3 tangent = Vector3.ProjectOnPlane(manager.WindAt(hit.point+hit.normal*.15f),hit.normal);
                if (tangent.sqrMagnitude < 1f) continue;
                var ep = new ParticleSystem.EmitParams();
                ep.position=hit.point+hit.normal*.09f;
                ep.velocity = tangent * Random.Range(.32f,.59f) + hit.normal * Random.Range(.05f,.24f);
                drift.Emit(ep,Mathf.Max(1,Mathf.RoundToInt(4*density*force)));
                GroundEmissions++;
                if (i==0 && Random.value < .72f*density)
                {
                    ep.position += hit.normal*Random.Range(.2f,1.1f);
                    ep.velocity = tangent * .26f + hit.normal*.13f;
                    haze.Emit(ep,1);
                }
            }
        }

        public void EmitPowder(Vector3 point, Vector3 normal, float strength)
        {
            if (!powder || !manager) return;
            strength = Mathf.Clamp01(strength);
            int count = Mathf.RoundToInt((3+manager.Quality*3)*strength);
            Vector3 wind = manager.WindAt(point);
            for(int i=0;i<count;i++)
            {
                var ep = new ParticleSystem.EmitParams();
                ep.position = point+normal*.05f;
                ep.velocity = wind*.14f + normal*(.6f+strength*.9f) + Random.insideUnitSphere*strength;
                powder.Emit(ep,1);
            }
        }

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (!root && transform.Find("Airborne snow field") is Transform existing) root=existing.gameObject;
            if (!root) return;
            // Editor script reload preserves native objects but not readonly managed arrays.
            if (!snow[0])
            {
                manager=GetComponent<WeatherManager>();
                for(int i=0;i<snow.Length;i++) snow[i]=root.transform.Find(SnowNames[i]).GetComponent<ParticleSystem>();
                drift=root.transform.Find("Ground spindrift").GetComponent<ParticleSystem>();
                haze=root.transform.Find("Blowing snow veils").GetComponent<ParticleSystem>();
                powder=root.transform.Find("Contact powder").GetComponent<ParticleSystem>();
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
            if(!powder.isPlaying) powder.Play(false);
        }
        void OnDisable()
        {
            if(root) root.SetActive(false);
            Shader.SetGlobalInt("_TJShelterCount",0);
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
