using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Random = UnityEngine.Random;

namespace TianJian.BlizzardV02
{
    public enum StormKind { Random, CloudToCloud, InCloud, Mountain, Near }

    [DisallowMultipleComponent, RequireComponent(typeof(ThunderAudioSystem))]
    public sealed class StormLightning : MonoBehaviour
    {
        public Material boltMaterial;
        [Min(0)] public float peakLux=9000f;
        public event Action<Vector3,float> Struck;
        public float Flash01 { get; private set; }
        public float LastDistance { get; private set; }
        public int StrikeCount { get; private set; }
        public int BranchCount => used;
        public Vector3 ChannelCenter { get; private set; }
        const int Capacity=17, Segments=33;
        readonly LineRenderer[] lines=new LineRenderer[Capacity];
        readonly Vector3[][] paths=new Vector3[Capacity][];
        readonly float[] pulseStarts=new float[3];
        readonly float[] pulseGains=new float[3];
        GameObject root;
        WeatherManager manager;
        ThunderAudioSystem thunder;
        Light flashLight, airGlow;
        ParticleSystem cloud;
        Material ownBolt, cloudMaterial;
        int used, pulses;
        float start, lastStrike=-100, nextStrike, peak, duration, currentInterval=-1;
        bool running;

        void Start()
        {
            if(root) return;
            manager=GetComponent<WeatherManager>();
            thunder=GetComponent<ThunderAudioSystem>();
            root=new GameObject("Storm discharges");
            root.transform.SetParent(transform,false);
            if(!boltMaterial) boltMaterial=ownBolt=new Material(Resources.Load<Shader>("PassV02/StormBolt"));
            cloudMaterial=new Material(boltMaterial);
            cloudMaterial.SetFloat("_Cloud",1f);
            for(int i=0;i<Capacity;i++)
            {
                var child=new GameObject("Discharge channel "+i);
                child.transform.SetParent(root.transform,false);
                var line=lines[i]=child.AddComponent<LineRenderer>();
                line.enabled=false;
                line.sharedMaterial=boltMaterial;
                line.useWorldSpace=true;
                line.positionCount=0;
                line.numCornerVertices=1;
                line.shadowCastingMode=ShadowCastingMode.Off;
                line.receiveShadows=false;
                line.textureMode=LineTextureMode.Stretch;
                paths[i]=new Vector3[Segments];
            }
            var lamp=new GameObject("Lightning environment light");
            lamp.transform.SetParent(root.transform,false);
            flashLight=lamp.AddComponent<Light>();
            flashLight.type=LightType.Directional;
            flashLight.shadows=LightShadows.None;
            if(!lamp.TryGetComponent<HDAdditionalLightData>(out var hd)) hd=lamp.AddComponent<HDAdditionalLightData>();
            flashLight.lightUnit=LightUnit.Lux;
            hd.volumetricDimmer=.8f;
            flashLight.color=new Color(.73f,.84f,1f);
            flashLight.intensity=0;
            flashLight.enabled=false;
            CreateAirGlow();
            var veil=new GameObject("In-cloud flash");
            veil.transform.SetParent(root.transform,false);
            cloud=veil.AddComponent<ParticleSystem>();
            cloud.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=cloud.main;
            main.startSpeed=0;
            main.startLifetime=1.5f;
            main.maxParticles=12;
            main.simulationSpace=ParticleSystemSimulationSpace.World;
            var emission=cloud.emission;
            emission.enabled=false;
            var shape=cloud.shape;
            shape.enabled=false;
            var renderer=cloud.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial=cloudMaterial;
            renderer.maxParticleSize=.7f;
            cloud.Play();
        }

        void CreateAirGlow()
        {
            var go=new GameObject("Discharge scattering light");
            go.transform.SetParent(root.transform,false);
            airGlow=go.AddComponent<Light>();
            airGlow.type=LightType.Point;
            if(!go.TryGetComponent<HDAdditionalLightData>(out var hd)) hd=go.AddComponent<HDAdditionalLightData>();
            airGlow.lightUnit=LightUnit.Lumen;
            airGlow.color=new Color(.69f,.82f,1f);
            airGlow.shadows=LightShadows.None;
            hd.volumetricDimmer=1;
            airGlow.enabled=false;
        }

        void Update()
        {
            if(!manager || !manager.Profile) return;
            var p=manager.Profile;
            if(!Mathf.Approximately(p.lightningInterval,currentInterval))
            {
                currentInterval=p.lightningInterval;
                ScheduleNext(p);
            }
            if(currentInterval>0 && p.intensity>.01f && Time.time>=nextStrike) Trigger();
            if(!running) return;
            float age=Time.time-start;
            float value=0f;
            for(int i=0;i<pulses;i++)
            {
                float phase=age-pulseStarts[i];
                if(phase<0) continue;
                float rise=p.comfortMode ? .105f : .024f;
                float envelope=phase<rise ? Mathf.SmoothStep(0f,1f,phase/rise) : Mathf.Exp(-(phase-rise)/(p.comfortMode?.20f:.095f));
                value=Mathf.Max(value,envelope*pulseGains[i]);
            }
            ApplyFlash(age < duration ? value*peak : 0f);
            if(age>=duration)
            {
                running=false;
                for(int i=0;i<used;i++) lines[i].enabled=false;
            }
        }

        void ScheduleNext(WeatherProfile p)
        {
            nextStrike=Time.time+Mathf.Max(p.comfortMode ? 8f : 3.5f,
                p.lightningInterval*Random.Range(.60f,1.65f)/Mathf.Max(.20f,p.intensity));
        }

        public void Trigger() => Trigger(StormKind.Random);

        public void Trigger(StormKind kind)
        {
            if(!isActiveAndEnabled || !root || !manager || !manager.Profile) return;
            var p=manager.Profile;
            if(Time.time-lastStrike < (p.comfortMode ? 5f : 2f)) return;
            lastStrike=start=Time.time;
            ScheduleNext(p);
            used=0;
            var cam=Camera.main;
            Transform focus=manager.Focus ? manager.Focus : transform;
            Vector3 position=cam ? cam.transform.position : focus.position;
            Vector3 forward=Vector3.ProjectOnPlane(cam ? cam.transform.forward : focus.forward,Vector3.up).normalized;
            if(forward.sqrMagnitude<.01f) forward=Vector3.forward;
            Vector3 heading=Quaternion.AngleAxis(Random.Range(-24f,24f),Vector3.up)*forward;
            if (kind==StormKind.Random)
            {
                float roll=Random.value;
                if (roll < .18f) kind=StormKind.Near;
                else if (roll <= .55f) kind=StormKind.Mountain;
                else if (roll <= .87f) kind=StormKind.CloudToCloud;
                else kind=StormKind.InCloud;
            }
            bool near=kind==StormKind.Near, cloudOnly=kind==StormKind.InCloud;
            bool horizontal=cloudOnly || kind==StormKind.CloudToCloud;
            float stormDensity=Mathf.Clamp01(p.snowfall*p.intensity);
            float clearReach=Mathf.Lerp(1f,.72f,stormDensity);
            float distance=clearReach*(near ? Random.Range(52f,95f) : Random.Range(125f,255f));
            Vector3 center=position+heading*distance;
            float elevation=Random.Range(.34f,.51f);
            if(cam)
            {
                float pitch=Mathf.Asin(Mathf.Clamp(cam.transform.forward.y,-1,1));
                float skyLimit=Mathf.Tan(pitch+cam.fieldOfView*Mathf.Deg2Rad*.41f);
                elevation=Mathf.Min(elevation,Mathf.Clamp(skyLimit,.21f,.66f));
            }
            Vector3 a=center+Vector3.up*distance*elevation;
            // Probe a bounded number of elevations above physical terrain and foreground roofs.
            // Decorative ridges without colliders still receive the higher initial cloud band.
            for(int lift=0;lift<3 && Physics.Linecast(position,a,~0,QueryTriggerInteraction.Ignore);lift++)
                a+=Vector3.up*distance*.09f;
            Vector3 side=Vector3.Cross(Vector3.up,heading);
            Vector3 b=horizontal ? a+side*distance*Random.Range(.17f,.36f)-Vector3.up*Random.Range(.05f,.16f)*distance
                : center+side*Random.Range(-9f,9f)+Vector3.up*Random.Range(-3f,4f);
            if(!horizontal && Physics.Raycast(b+Vector3.up*50,Vector3.down,out var ground,125f,~0,QueryTriggerInteraction.Ignore))
                b=ground.point;
            if(!cloudOnly)
            {
                float width=distance*Random.Range(.011f,.016f);
                BuildPath(a,b,width,32,1f);
                int offshoots=2+2*Mathf.Clamp(manager.Quality,0,2);
                for(int i=0;i<offshoots;i++)
                {
                    Vector3 origin=paths[0][Random.Range(4,26)];
                    float length=Vector3.Distance(a,b)*Random.Range(.19f,.44f);
                    Vector3 dir=(b-a).normalized+side*Random.Range(-1.5f,1.5f)+Random.insideUnitSphere*.6f;
                    int branch=BuildPath(origin,origin+dir.normalized*length,width*.56f,16,.82f);
                    if(i%2==0 || manager.Quality==2)
                    {
                        Vector3 fork=paths[branch][Random.Range(5,12)];
                        BuildPath(fork,fork+(dir.normalized+Random.insideUnitSphere)*length*.42f,width*.31f,8,.63f);
                    }
                }
            }
            ChannelCenter=cloudOnly ? a : paths[0][horizontal ? 16 : 9];
            cloud.Clear();
            for(int i=0;i<(cloudOnly?7:4);i++)
            {
                var ep=new ParticleSystem.EmitParams();
                ep.position=a+side*Random.Range(-.15f,.15f)*distance+Vector3.up*Random.Range(-.04f,.04f)*distance;
                ep.startSize=distance*Random.Range(.16f,.34f);
                ep.startColor=new Color(1f,1f,1f,cloudOnly?.72f:.40f);
                cloud.Emit(ep,1);
            }
            LastDistance=Vector3.Distance(position,horizontal ? a : b);
            flashLight.transform.rotation=Quaternion.LookRotation((-heading+Vector3.down*1.35f).normalized);
            // HDRP reserves the single directional shadow atlas for the scene's key light.
            flashLight.shadows=LightShadows.None;
            airGlow.transform.position=horizontal ? a : Vector3.Lerp(b,a,.22f);
            airGlow.range=near ? 42f : 65f;
            pulses=p.comfortMode ? 1 : Random.Range(1,4);
            pulseStarts[0]=0;
            pulseGains[0]=1;
            for(int i=1;i<pulses;i++)
            {
                pulseStarts[i]=pulseStarts[i-1]+Random.Range(.19f,.38f);
                pulseGains[i]=Random.Range(.37f,.76f);
            }
            peak=Mathf.Clamp(p.flashStrength,0,3f)*(near?1f:.79f)*(p.comfortMode?.43f:1f);
            duration=pulseStarts[pulses-1]+(p.comfortMode?.98f:.63f);
            running=true;
            StrikeCount++;
            thunder.Schedule(p,horizontal ? a : b,LastDistance);
            Struck?.Invoke(horizontal ? a : b,LastDistance);
        }

        int BuildPath(Vector3 a,Vector3 b,float width,int segments,float alpha)
        {
            int index=used++;
            var points=paths[index];
            points[0]=a;
            points[segments]=b;
            float offset=Vector3.Distance(a,b)*.16f;
            for(int span=segments;span>1;span/=2)
            {
                for(int i=0;i<segments;i+=span)
                    points[i+span/2]=(points[i]+points[i+span])*.5f+Random.insideUnitSphere*offset;
                offset*=.53f;
            }
            var line=lines[index];
            line.positionCount=segments+1;
            for(int i=0;i<=segments;i++) line.SetPosition(i,points[i]);
            line.startWidth=width;
            line.endWidth=width*(index==0?.48f:.28f);
            line.startColor=new Color(1f,1f,1f,alpha);
            line.endColor=new Color(.68f,.78f,1f,alpha*.5f);
            line.enabled=true;
            return index;
        }

        void ApplyFlash(float value)
        {
            Flash01=value;
            Shader.SetGlobalFloat("_TJStormFlash",value);
            if(flashLight)
            {
                flashLight.intensity=peakLux*value;
                flashLight.enabled=value>.001f;
            }
            if(airGlow)
            {
                airGlow.intensity=value*310000f;
                airGlow.enabled=value>.004f && manager && manager.Quality>0;
            }
        }
        void OnEnable()
        {
            if(!Application.isPlaying) return;
            if(!root && transform.Find("Storm discharges") is Transform existing) root=existing.gameObject;
            if(!root) return;
            if(!lines[0] || paths[0]==null)
            {
                manager=GetComponent<WeatherManager>();
                thunder=GetComponent<ThunderAudioSystem>();
                flashLight=root.transform.Find("Lightning environment light").GetComponent<Light>();
                var existingLight=root.transform.Find("Discharge scattering light");
                if(existingLight) airGlow=existingLight.GetComponent<Light>(); else CreateAirGlow();
                cloud=root.transform.Find("In-cloud flash").GetComponent<ParticleSystem>();
                for(int i=0;i<Capacity;i++)
                {
                    lines[i]=root.transform.Find("Discharge channel "+i).GetComponent<LineRenderer>();
                    paths[i]=new Vector3[Segments];
                    lines[i].enabled=false;
                }
                used=0;
                running=false;
                ApplyFlash(0);
            }
            root.SetActive(true);
            if(!cloud.isPlaying) cloud.Play(false);
        }
        void OnDisable()
        {
            ApplyFlash(0f);
            if(root) root.SetActive(false);
            for(int i=0;i<used;i++) if(lines[i]) lines[i].enabled=false;
            running=false;
        }
        void OnDestroy()
        {
            if(ownBolt) Destroy(ownBolt);
            if(cloudMaterial) Destroy(cloudMaterial);
            if(root) Destroy(root);
        }
    }
}
