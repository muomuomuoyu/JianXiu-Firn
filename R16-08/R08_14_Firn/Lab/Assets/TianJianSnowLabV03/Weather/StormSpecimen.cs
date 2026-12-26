using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.SnowLabV3
{
    [DisallowMultipleComponent]
    public sealed class StormSpecimen : MonoBehaviour
    {
        [SerializeField, Range(0, 1)] float force = .86f;
        public float Force => force;
        public float Gust { get; private set; }
        public float FogDistance { get; private set; }
        public float Flash01 => arc == null ? 0 : arc.Intensity;
        public int NaturalFlashes => arc == null ? 0 : arc.NaturalEvents;
        public int TrialFlashes => arc == null ? 0 : arc.TrialEvents;
        public int BranchCount => arc == null ? 0 : arc.Branches;
        public float ThunderDelay => arc == null ? 0 : arc.ThunderDelay;
        public int GrainCapacity => 7584;
        public int LocalFogVolumes => banks == null ? 0 : banks.Length;
        public float ClothDeflection => basin == null ? 0 : basin.Deflection;
        public Vector3 DischargePosition => arc == null ? transform.position : arc.Focus;
        public bool AutomaticLightning = true;
        public Vector3 RockOpenProbe => transform.TransformPoint(new Vector3(-3.2f, .8f, 3.4f));
        public Vector3 RockLeeProbe => transform.TransformPoint(new Vector3(3.2f, .8f, 3.4f));
        internal static readonly Vector3 PavilionLocation = new Vector3(4.72f,0,7.15f);
        internal static readonly Vector3 PavilionHalf = new Vector3(1.48f,1.90f,1.04f);
        internal Vector3 PavilionBase { get; private set; }
        public Vector3 OpenWindProbe => transform.TransformPoint(PavilionBase+new Vector3(-PavilionHalf.x-.91f,1.1f,0));
        public Vector3 LeeWindProbe => transform.TransformPoint(PavilionBase+new Vector3(PavilionHalf.x+.12f,1.1f,.2f));

        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        GameObject rig;
        Camera view;
        WeatherBasin basin;
        ValleyLightning arc;
        LocalVolumetricFog[] banks;
        Fog fog;
        AudioSource windAudio;
        Material grains, ceiling, drift;
        float clock, travel, untilNext = 8.7f;
        bool ready;
        readonly Vector3 shelter = new Vector3(.45f, .95f, 3.4f);

        public void Configure(Camera camera)
        {
            if (camera) view = camera;
            if (ready) return;
            ready = true;
            if (!view) view = Camera.main;
            rig = new GameObject("Windward pass");
            rig.transform.SetParent(transform, false);
            PavilionBase = new Vector3(PavilionLocation.x,WeatherBasin.Height(PavilionLocation.x,PavilionLocation.z),PavilionLocation.z);
            basin = new WeatherBasin(this);
            grains = AssetMaterial("V3Valley/Grains");
            var geometry = basin.GrainCloud(GrainCapacity);
            Surface("Three airborne depth fields and saltating grains", geometry, grains, false);
            ceiling = AssetMaterial("V3Valley/CloudDeck");
            Surface("Low storm cloud base", basin.CloudCeiling(), ceiling, false);
            BuildAtmosphere();
            var skyBounce=NewObject("Snowfield diffuse sky fill").AddComponent<Light>();
            skyBounce.type=LightType.Directional;
            if(!skyBounce.TryGetComponent<HDAdditionalLightData>(out var bounceData)) bounceData=skyBounce.gameObject.AddComponent<HDAdditionalLightData>();
            skyBounce.lightUnit=LightUnit.Lux;
            skyBounce.intensity=6300f;
            skyBounce.color=new Color(.83f,.89f,1f);
            skyBounce.shadows=LightShadows.None;
            skyBounce.transform.localRotation=Quaternion.Euler(61,-27,0);
            bounceData.volumetricDimmer=.24f;
            arc = new ValleyLightning(this);
            windAudio = NewObject("Wind crossing the pass").AddComponent<AudioSource>();
            windAudio.clip = Own(ValleyLightning.MakeWeatherAudio(false));
            windAudio.loop = true;
            windAudio.spatialBlend = .04f;
            windAudio.playOnAwake = false;
            if (isActiveAndEnabled) windAudio.Play();
            Tick(0);
        }

        public void SetForce(float amount) { force = Mathf.Clamp01(amount); }

        public void Flash(bool scriptedTrial)
        {
            Configure(view);
            if (!view) view = Camera.main;
            if (view) { arc.Strike(view, scriptedTrial); untilNext = clock + 10f; }
        }

        public float ExposureAt(Vector3 position)
        {
            Vector3 p = transform.InverseTransformPoint(position) - shelter;
            float lee = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-1.5f, .9f, p.x)) *
                        (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2, 8, p.x)));
            float width = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.7f, 2.45f, Mathf.Abs(p.z - p.x*.13f)));
            float roof = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.85f, 2.7f, p.y));
            Vector3 q=transform.InverseTransformPoint(position)-PavilionBase;
            float screen=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-PavilionHalf.x-.26f,-PavilionHalf.x+.49f,q.x))*
                (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(PavilionHalf.x+.30f,PavilionHalf.x+5.0f,q.x)));
            float lane=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(PavilionHalf.z*.66f,PavilionHalf.z+1.23f,Mathf.Abs(q.z-.13f*q.x)));
            float top=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(PavilionHalf.y-.36f,PavilionHalf.y+.75f,q.y));
            return (1f-.80f*lee*width*roof)*(1f-.78f*screen*lane*top);
        }

        public Vector3 WindAt(Vector3 position)
        {
            Vector3 p = transform.InverseTransformPoint(position);
            float e = ExposureAt(position);
            float curl = Mathf.Sin(p.z * .37f + clock * .77f) + .43f*Mathf.Sin(p.x * .64f - clock * 1.12f);
            float speed = Mathf.Lerp(.85f, 14.8f, force) * (.77f + .47f*Gust);
            return transform.TransformDirection(new Vector3(speed*e, curl*(1-e)*.9f, speed*.13f*e + curl*.64f));
        }

        internal T Own<T>(T asset) where T : UnityEngine.Object { owned.Add(asset); return asset; }

        internal GameObject NewObject(string label)
        {
            var o = new GameObject(label);
            o.transform.SetParent(rig.transform, false);
            return o;
        }

        internal Material AssetMaterial(string name)
        {
            var shader = Resources.Load<Shader>(name);
            if (!shader) throw new InvalidOperationException("Missing snow laboratory shader " + name);
            return Own(new Material(shader) { name = name });
        }

        internal MeshRenderer Surface(string name, Mesh mesh, Material material, bool shadow)
        {
            var obj = NewObject(name);
            obj.AddComponent<MeshFilter>().sharedMesh = Own(mesh);
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return renderer;
        }

        void BuildAtmosphere()
        {
            var volume = NewObject("Atmosphere inside the weather study").AddComponent<Volume>();
            volume.gameObject.layer = view ? FirstLayer(view) : 0;
            volume.isGlobal = true;
            volume.priority = 650;
            var profile = Own(ScriptableObject.CreateInstance<VolumeProfile>());
            volume.sharedProfile = profile;
            fog = Own(profile.Add<Fog>(false));
            fog.enabled.Override(true);
            fog.colorMode.Override(FogColorMode.ConstantColor);
            fog.color.Override(new Color(.41f,.49f,.59f));
            fog.albedo.Override(new Color(.81f,.86f,.91f));
            fog.enableVolumetricFog.Override(true);
            fog.baseHeight.Override(transform.position.y + 1);
            fog.maximumHeight.Override(transform.position.y + 66);
            fog.depthExtent.Override(72);
            fog.anisotropy.Override(.22f);
            var density = Own(CloudNoise());
            drift = AssetMaterial("V3Valley/GroundDrift");
            drift.SetTexture("_DensityTex",density);
            Surface("Low snow rotors drifting downwind",basin.DriftBounds(),drift,false);
            banks = new[] {
                AddBank("Wind-scoured snow streaming over the slope",new Vector3(-2,.69f,4),new Vector3(34,2.1f,21),density,new Vector3(2,1.2f,2.7f)),
                AddBank("Suspended snow behind the first ridge",new Vector3(0,5.8f,24),new Vector3(78,13,22),density,new Vector3(2.4f,1.4f,1)),
                AddBank("Cloud bellies above the valley",new Vector3(0,15,34),new Vector3(105,17,46),density,new Vector3(2.6f,1.1f,1.6f))
            };
        }

        static int FirstLayer(Camera camera)
        {
            if (!camera.TryGetComponent<HDAdditionalCameraData>(out var data)) return 0;
            var mask = data.volumeLayerMask.value;
            for (int i=0; i<32; i++) if ((mask & (1<<i)) != 0) return i;
            return 0;
        }

        LocalVolumetricFog AddBank(string name, Vector3 pos, Vector3 size, Texture3D mask, Vector3 tile)
        {
            var v = NewObject(name).AddComponent<LocalVolumetricFog>();
            v.transform.localPosition = pos;
            v.parameters.size = size;
            v.parameters.albedo = new Color(.83f,.88f,.94f);
            v.parameters.volumeMask = mask;
            v.parameters.textureTiling = tile;
            v.parameters.positiveFade = new Vector3(.28f,.42f,.29f);
            v.parameters.negativeFade = new Vector3(.30f,.24f,.32f);
            v.parameters.distanceFadeStart = 90;
            v.parameters.distanceFadeEnd = 120;
            return v;
        }

        static Texture3D CloudNoise()
        {
            const int n=32;
            var pixels = new Color32[n*n*n];
            for (int z=0;z<n;z++) for (int y=0;y<n;y++) for (int x=0;x<n;x++)
            {
                float a=x*Mathf.PI*2/n,b=y*Mathf.PI*2/n,c=z*Mathf.PI*2/n;
                float eddy = Mathf.Sin(a + 1.55f*Mathf.Sin(c)) + .66f*Mathf.Cos(2*c+b+1.4f*Mathf.Sin(a))
                    + .49f*Mathf.Sin(3*a+2*b-2*c) + .31f*Mathf.Cos(4*c+2*b+a) + .18f*Mathf.Sin(5*a-b+3*c);
                float d=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-1.03f,1.43f,eddy));
                byte u=(byte)Mathf.RoundToInt(d*255);
                pixels[x+n*(y+n*z)] = new Color32(u,u,u,u);
            }
            var tex = new Texture3D(n,n,n,TextureFormat.RGBA32,false) { wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Bilinear, name="Advected turbulent snow density" };
            tex.SetPixels32(pixels); tex.Apply(false,true);
            return tex;
        }

        void Start() { Configure(view); }
        void OnEnable() { if (windAudio && !windAudio.isPlaying) windAudio.Play(); }
        void Update() { if (ready) Tick(Time.deltaTime); }

        void Tick(float dt)
        {
            clock += dt;
            Gust = Mathf.Clamp01(.49f + .31f*Mathf.Sin(clock*1.04f-.7f) + .20f*Mathf.Sin(clock*.53f+.3f));
            var wind = WindAt(OpenWindProbe);
            travel += dt * transform.InverseTransformDirection(wind).x;
            FogDistance = 1f/Mathf.Lerp(1f/238f,1f/Mathf.Lerp(17.2f,10.8f,Gust),force*force);
            fog.meanFreePath.Override(FogDistance);
            float density = Mathf.Max(.018f,force*force);
            for (int i=0; i<banks.Length; i++)
            {
                var b = banks[i];
                b.parameters.meanFreePath = (i==0 ? 2.9f : i==1 ? 8.5f : 5.3f)/(density*(.72f+.47f*Gust));
                b.parameters.textureScrollingSpeed = new Vector3((i==0?.097f:.016f)*wind.magnitude/11, i==0?.041f:.007f,.014f);
            }
            if (AutomaticLightning && force>.7f && clock>untilNext && view)
            {
                arc.Strike(view,false);
                untilNext=clock+Mathf.Lerp(9,18,Mathf.Repeat(clock*.3781f,1));
            }
            arc.Step(dt);
            grains.SetVector("_Weather",new Vector4(clock,travel,force,Gust));
            grains.SetVector("_Arc",new Vector4(arc.Intensity,arc.Trial?1:0,1f/FogDistance,0));
            grains.SetVector("_Lee",shelter);
            grains.SetVector("_Pavilion",PavilionBase);
            grains.SetVector("_PavilionHalf",PavilionHalf);
            drift.SetVector("_Weather",new Vector4(clock,travel,force,Gust));
            drift.SetVector("_Arc",new Vector4(arc.Intensity,arc.Trial?1:0,1f/FogDistance,0));
            drift.SetVector("_Lee",shelter);
            drift.SetVector("_Pavilion",PavilionBase);
            drift.SetVector("_PavilionHalf",PavilionHalf);
            ceiling.SetVector("_Weather",new Vector4(clock,travel,force,Gust));
            Vector3 focus=transform.InverseTransformPoint(arc.Focus);
            ceiling.SetVector("_Center",new Vector4(focus.x,focus.y,focus.z,arc.Intensity));
            ceiling.SetFloat("_Trial",arc.Trial?1:0);
            basin.Animate(clock,force,wind);
            windAudio.volume = Mathf.Lerp(.056f,.31f,force)*(.7f+.3f*Gust);
        }

        void OnDestroy()
        {
            for (int i=owned.Count-1;i>=0;i--)
                if (owned[i]) { if (Application.isPlaying) Destroy(owned[i]); else DestroyImmediate(owned[i]); }
        }
    }
}
