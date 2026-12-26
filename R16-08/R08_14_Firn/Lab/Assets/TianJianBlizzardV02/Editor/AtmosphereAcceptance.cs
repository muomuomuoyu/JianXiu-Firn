using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace TianJian.BlizzardV02.EditorTools
{
    public static class AtmosphereAcceptance
    {
        static readonly string[] Paths = { "Near flakes","Mid flakes","Ground spindrift" };
        static readonly string[] Keys = { "near","mid","ground" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static bool measuring;

        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Measure Active Atmosphere",true)]
        static bool CanMeasure() => Application.isPlaying && WeatherManager.Active && !measuring;

        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Measure Active Atmosphere")]
        static void MeasureActive()
        {
            WeatherManager.Active.StartCoroutine(Measure((key,value)=>Debug.Log($"Atmosphere | {key} | {value}")));
        }

        struct VelocitySample
        {
            public Vector3 sum;
            public int count;
            public Vector3 Mean => count>0 ? sum/count : Vector3.zero;
        }

        public static IEnumerator Measure(Action<string,object> record)
        {
            if (record==null) throw new ArgumentNullException(nameof(record));
            if (measuring) throw new InvalidOperationException("Atmosphere acceptance is already running.");
            var weather=WeatherManager.Active;
            if(!Application.isPlaying || !weather || weather.gameObject.scene.name!="MountainPass")
                throw new InvalidOperationException("Open MountainPass in Play Mode before measuring.");
            var atmosphere=weather.GetComponent<BlizzardAtmosphere>();
            var storm=weather.GetComponent<StormLightning>();
            // Wait for this scene's runtime particle pools if invoked immediately after Enter Play Mode.
            yield return null;
            var profile=weather.Profile;
            var airRoot=atmosphere.transform.Find("Airborne snow field");
            var systems=new ParticleSystem[Paths.Length];
            for(int i=0;i<systems.Length;i++) systems[i]=airRoot.Find(Paths[i]).GetComponent<ParticleSystem>();
            var trunk=storm.transform.Find("Storm discharges/Discharge channel 0").GetComponent<LineRenderer>();
            var focus=weather.focus;
            float previousYaw=profile.windYaw, previousSpeed=profile.windSpeed, previousSnow=profile.snowfall;
            float previousIntensity=profile.intensity, previousInterval=profile.lightningInterval;
            float previousFlash=profile.flashStrength, previousVolume=profile.thunderVolume;
            bool previousComfort=profile.comfortMode;
            float previousScale=Time.timeScale, previousFixed=Time.fixedDeltaTime;
            var previousCull=new ParticleSystemCullingMode[systems.Length];
            for(int i=0;i<systems.Length;i++) previousCull[i]=systems[i].main.cullingMode;
            var probe=new GameObject("Atmosphere acceptance | exposed snowfield");
            var events=new List<string>();
            var signatures=new HashSet<string>();
            float started=0, last=0;
            int withTrunk=0, cloudOnly=0;
            void OnStrike(Vector3 position,float distance)
            {
                float now=Time.time;
                string fingerprint="cloud_only";
                if(storm.BranchCount>0 && trunk.enabled && trunk.positionCount>1)
                {
                    fingerprint=PathFingerprint(trunk);
                    signatures.Add(fingerprint);
                    withTrunk++;
                }
                else cloudOnly++;
                string interval=events.Count==0 ? "initial" : (now-last).ToString("F3",Inv);
                events.Add(string.Format(Inv,"t={0:F3},dt={1},m={2:F1},channels={3},trunk={4}",now-started,interval,distance,storm.BranchCount,fingerprint));
                last=now;
            }

            measuring=true;
            try
            {
                probe.transform.position=new Vector3(0,1.3f,-3.5f);
                weather.focus=probe.transform;
                profile.lightningInterval=0;
                profile.snowfall=1;
                profile.intensity=1;
                profile.windSpeed=18;
                // Manual batch rendering can leave camera-local emitters culled between captures.
                // Keep their native simulation stepping while taking the velocity snapshots.
                for(int i=0;i<systems.Length;i++)
                {
                    var main=systems[i].main;
                    main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
                }
                var totals=new VelocitySample[2,systems.Length];
                var windSums=new Vector3[2];
                var particles=new ParticleSystem.Particle[4096];
                for(int phase=0;phase<2;phase++)
                {
                    profile.windYaw=phase==0 ? 90 : -90;
                    float settle=Time.time+2.2f;
                    while(Time.time<settle) yield return null;
                    const int windows=8;
                    for(int j=0;j<windows;j++)
                    {
                        windSums[phase]+=weather.WindAt(probe.transform.position);
                        for(int i=0;i<systems.Length;i++)
                        {
                            var ps=systems[i];
                            var main=ps.main;
                            Transform parent=main.simulationSpace==ParticleSystemSimulationSpace.Custom
                                ? main.customSimulationSpace : ps.transform;
                            int live=ps.GetParticles(particles);
                            for(int k=0;k<live;k++)
                            {
                                Vector3 velocity=particles[k].totalVelocity;
                                if(main.simulationSpace!=ParticleSystemSimulationSpace.World && parent)
                                    velocity=parent.TransformVector(velocity);
                                totals[phase,i].sum+=velocity;
                                totals[phase,i].count++;
                            }
                        }
                        float next=Time.time+.12f;
                        while(Time.time<next) yield return null;
                    }
                    string direction=phase==0?"east":"west";
                    record("wind_sample_"+direction+"_field_xz_mps",XZ(windSums[phase]/windows));
                    for(int i=0;i<systems.Length;i++)
                    {
                        string key="wind_sample_"+direction+"_"+Keys[i];
                        record(key+"_particle_observations",totals[phase,i].count);
                        record(key+"_mean_xz_mps",XZ(totals[phase,i].Mean));
                    }
                }
                for(int i=0;i<systems.Length;i++)
                {
                    Vector3 east=totals[0,i].Mean, west=totals[1,i].Mean;
                    float cosine=Vector2.Dot(new Vector2(east.x,east.z).normalized,new Vector2(west.x,west.z).normalized);
                    record("wind_sample_"+Keys[i]+"_direction_cosine",cosine);
                    record("wind_sample_"+Keys[i]+"_reversed",totals[0,i].count>0 && totals[1,i].count>0 &&
                        east.x>.5f && west.x<-.5f && cosine<-.65f);
                }

                // Exercise the production random scheduler; avoid playing accelerated flashes or thunder.
                profile.comfortMode=false; profile.flashStrength=0; profile.thunderVolume=0;
                profile.lightningInterval=5.1f;
                Time.timeScale=6;
                Time.fixedDeltaTime=Mathf.Max(.01f,previousFixed)*6f;
                started=Time.time;
                record("auto_lightning_test_settings","20 events; nominal interval 5.1 game s; timeScale 6; light and thunder muted");
                storm.Struck+=OnStrike;
                while(events.Count<20 && Time.time-started<215f) yield return null;
                storm.Struck-=OnStrike;
                record("auto_lightning_observed",events.Count);
                record("auto_lightning_with_channels",withTrunk);
                record("auto_lightning_in_cloud",cloudOnly);
                record("auto_lightning_unique_trunk_shapes",signatures.Count);
                for(int i=0;i<events.Count;i++) record("auto_lightning_event_"+(i+1).ToString("D2",Inv),events[i]);
            }
            finally
            {
                storm.Struck-=OnStrike;
                if(profile)
                {
                    profile.windYaw=previousYaw; profile.windSpeed=previousSpeed; profile.snowfall=previousSnow;
                    profile.intensity=previousIntensity; profile.lightningInterval=previousInterval;
                    profile.flashStrength=previousFlash; profile.thunderVolume=previousVolume;
                    profile.comfortMode=previousComfort;
                }
                for(int i=0;i<systems.Length;i++)
                    if(systems[i]) { var main=systems[i].main; main.cullingMode=previousCull[i]; }
                Time.timeScale=previousScale;
                Time.fixedDeltaTime=previousFixed;
                if(weather) weather.focus=focus;
                UnityEngine.Object.Destroy(probe);
                measuring=false;
            }
        }

        static string XZ(Vector3 value)=>string.Format(Inv,"{0:F3},{1:F3}",value.x,value.z);

        static string PathFingerprint(LineRenderer line)
        {
            Vector3 a=line.GetPosition(0), b=line.GetPosition(line.positionCount-1);
            float length=Mathf.Max(.01f,(b-a).magnitude);
            Vector3 axis=(b-a)/length;
            uint hash=2166136261u;
            // Distances along/across the actual chord give translation-, rotation- and scale-invariant samples.
            for(int i=1;i<line.positionCount-1;i++)
            {
                Vector3 p=(line.GetPosition(i)-a)/length;
                float along=Vector3.Dot(p,axis);
                float offset=(p-axis*along).magnitude;
                unchecked
                {
                    hash=(hash^(uint)Mathf.RoundToInt(along*500f))*16777619u;
                    hash=(hash^(uint)Mathf.RoundToInt(offset*500f))*16777619u;
                }
            }
            return hash.ToString("x8",Inv);
        }
    }
}
