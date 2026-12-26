using UnityEngine;
namespace JianXiu.Snow
{
    // Display tracers share the precipitation velocity. Mass is accounted for once by SnowDomain.
    public sealed class SnowTracers : MonoBehaviour
    {
        public SnowRegion region;
        [HideInInspector] public bool fitBakedSelection;
        public Vector3 volume=new Vector3(12,.12f,9);
        public float lifetime=5,rate=1320,minScreenSize=.00035f;
        public int maximum=6200;
        [Min(.000001f)] public float referenceInputRate=.0075f;
        [Tooltip("可见粒子的取样体积（立方厘米等效新雪）。设为零使用原有的强降雪标定。")]
        [Min(0f)] public float parcelVolumeCm3=32f;
        float shownRate=-1f;
        [System.NonSerialized] public bool turbulentDisplay;
        float baseArea,inletArea,flightFloor,flightDepth;
        Matrix4x4 inletTransform;
        Vector3 inletVolume;
        float inletFloor;
        ParticleSystem systemFx;
        Material flakes;
        Vector2 lastDrift=new Vector2(float.NaN,float.NaN);
        ParticleSystem.Particle[] particles;
        void Start(){
            if(!region)region=GetComponentInParent<SnowRegion>();
            if(!region){enabled=false;return;}
            particles=new ParticleSystem.Particle[Mathf.Max(1,maximum)];
            systemFx=GetComponent<ParticleSystem>();
            if(!systemFx)systemFx=gameObject.AddComponent<ParticleSystem>();
            systemFx.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=systemFx.main;main.simulationSpace=ParticleSystemSimulationSpace.World;main.simulationSpeed=1f;main.useUnscaledTime=false;
            main.startSize=new ParticleSystem.MinMaxCurve(.006f,.021f);
            main.startLifetime=lifetime;main.startSpeed=0;main.maxParticles=particles.Length;main.startColor=new Color(.93f,.97f,1,.75f);
            var shape=systemFx.shape;shape.shapeType=ParticleSystemShapeType.Box;
            SetInlet();
            var emission=systemFx.emission;emission.rateOverTime=0;
            var motion=systemFx.velocityOverLifetime;motion.enabled=false;
            // All particle motion is published in p.velocity so the previous point of
            // the completed fixed-wind trajectory is recoverable for collision.
            var noise=systemFx.noise;noise.enabled=false;
            var collision=systemFx.collision;collision.enabled=string.IsNullOrEmpty(region.receiverFile);collision.type=ParticleSystemCollisionType.World;
            collision.mode=ParticleSystemCollisionMode.Collision3D;collision.quality=ParticleSystemCollisionQuality.Medium;
            collision.lifetimeLoss=1;collision.radiusScale=.5f;
            flakes=new Material(Resources.Load<Shader>("TJSnowV3/SuspendedGrains"));
            var r=systemFx.GetComponent<ParticleSystemRenderer>();r.sharedMaterial=flakes;
            r.minParticleSize=minScreenSize;r.maxParticleSize=.013f;
        }
        Vector3 advectedPhase;
        // Wave vectors in world radians per metre. Move the gust pattern
        // continuously through wind changes, with bounded argument size.
        public static Vector3 AdvancePhase(Vector3 phase,Vector2 velocity,float dt){
            float dx=velocity.x*dt,dz=velocity.y*dt;
            var p=phase+new Vector3(.42f*dx+.17f*dz,.91f*dx+.44f*dz,1.31f*dz);
            const float cycle=6.28318530718f;
            return new Vector3(p.x%cycle,p.y%cycle,p.z%cycle);
        }
        internal void ClearFlight(){
            advectedPhase=Vector3.zero;
            if(systemFx)systemFx.Clear(true);
        }
        internal void SetSourceVolume(Vector3 worldCentre,Vector3 dimensions){
            transform.position=worldCentre;
            volume=dimensions;
            if(systemFx)SetInlet();
        }
        void SetInlet(){
            // In the world frame, falling through depth H moves by drift * H.
            // The upper source must cover the upstream origins at all altitudes.
            float inlet=Mathf.Min(.10f,volume.y);
            var top=Vector3.up*((volume.y-inlet)*.5f);
            var frame=transform.localToWorldMatrix;
            var ex=frame.MultiplyVector(new Vector3(volume.x,0,0));
            var ez=frame.MultiplyVector(new Vector3(0,0,volume.z));
            var ey=frame.MultiplyVector(new Vector3(0,volume.y,0));
            float centre=frame.MultiplyPoint3x4(Vector3.zero).y;
            float halfSpan=(Mathf.Abs(ex.y)+Mathf.Abs(ey.y)+Mathf.Abs(ez.y))*.5f;
            inletFloor=region.FlightFloor;
            flightFloor=Mathf.Min(centre-halfSpan,inletFloor);
            float depth=Mathf.Max(0,centre+halfSpan-flightFloor);
            baseArea=Mathf.Abs(Vector3.Cross(ex,ez).y);
            // Size changes settling, not the equilibrium horizontal wind.
            var upstream=transform.InverseTransformVector(new Vector3(-region.drift.x*depth,0,-region.drift.y*depth))/.80f;
            var shape=systemFx.shape;
            shape.position=top+upstream*.5f;
            shape.scale=new Vector3(volume.x+Mathf.Abs(upstream.x),inlet,volume.z+Mathf.Abs(upstream.z));
            var sourceX=frame.MultiplyVector(new Vector3(shape.scale.x,0,0));
            var sourceZ=frame.MultiplyVector(new Vector3(0,0,shape.scale.z));
            inletArea=Mathf.Abs(Vector3.Cross(sourceX,sourceZ).y);
            var sourceY=frame.MultiplyVector(new Vector3(0,inlet,0));
            float sourceTop=frame.MultiplyPoint3x4(shape.position).y+
                .5f*(Mathf.Abs(sourceX.y)+Mathf.Abs(sourceY.y)+Mathf.Abs(sourceZ.y));
            flightDepth=Mathf.Max(0,sourceTop-flightFloor);
            inletTransform=frame;inletVolume=volume;lastDrift=region.drift;
        }
        public double Cost; void LateUpdate(){Cost=0;double t=Time.realtimeSinceStartupAsDouble;
            if(!region||!region.isActiveAndEnabled||!region.Visible){if(!systemFx.isStopped)systemFx.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);return;}
            if(region.paused){if(systemFx.isPlaying)systemFx.Pause(true);return;}
            if(region.drift!=lastDrift||volume!=inletVolume||transform.localToWorldMatrix!=inletTransform||
                region.FlightFloor!=inletFloor)SetInlet();
            float referenceSpeed=(float)(region.Domain?.Wind.SettlingSpeed??region.ReferenceSettlingSpeed);
            float displayRate=turbulentDisplay?Mathf.Min(region.metresPerSecond,.03f/3600f):region.metresPerSecond;
            float nextRate=SnowTracerEmission.PerSecond(displayRate,rate,referenceInputRate,
                turbulentDisplay?2.45f:parcelVolumeCm3,baseArea,inletArea,flightDepth,.80f*referenceSpeed,lifetime,particles.Length);
            if(nextRate!=shownRate){var emission=systemFx.emission;emission.rateOverTime=nextRate;shownRate=nextRate;}
            if(!systemFx.isPlaying)systemFx.Play();
            // A stopped source admits no new mass, while previously airborne flakes finish their flight.
            int count=systemFx.GetParticles(particles);
            float dt=Time.deltaTime;
            // A coherent, advected perturbation gives small crystals more flutter.
            // This changes only the display trajectories, never the material ledger.
            bool flutter=turbulentDisplay;
            float seconds=systemFx.time;
            if(flutter)advectedPhase=AdvancePhase(advectedPhase,region.drift*(referenceSpeed*.74f),dt);
            Vector3 advect=advectedPhase;
            // Each particle has a disjoint slot. The published wind is immutable until Update.

            int lanes=count<4000?1:4;
            void Simulate(int lane){
            for(int i=lane*count/lanes,end=(lane+1)*count/lanes;i<end;i++){
                var p=particles[i];
                float elapsed=Mathf.Min(dt,Mathf.Max(0,p.startLifetime-p.remainingLifetime));
                var before=p.position-p.velocity*elapsed;
                var air=region.LocalDrift(before);
                // Linear drag under gravity, integrated exactly for the local
                // airflow during this step. LocalDrift is travel per metre of fall.
                float size=Mathf.Clamp01((p.startSize-.006f)/.015f);
                if(flutter){
                    // Independent, repeatable grain diameter and projected area.
                    // A long thin tail of larger aggregates, many more fine grains.
                    float q=((p.randomSeed>>10)&4095u)*(1f/4095f);
                    float facet=((p.randomSeed>>22)&1023u)*(1f/1023f);
                    size=.72f*q*q+.28f*q;
                    float flutterArea=.82f+.18f*Mathf.Sin(3.2f*seconds+facet*46.1f+q*seconds*2.7f);
                    particles[i].startSize=(.0025f+.0127f*size*size)*flutterArea;
                    particles[i].startColor=new Color(.83f+.13f*facet,.89f+.09f*facet,.955f+.045f*facet,
                        (.49f+.37f*facet)*(.57f+.43f*q)*flutterArea);
                }
                float fallSpeed=referenceSpeed*Mathf.Lerp(.80f,1.22f,size);
                float tau=fallSpeed/9.81f;
                float response=1-Mathf.Exp(-elapsed/tau);
                var equilibrium=new Vector3(air.x*referenceSpeed,-fallSpeed,air.y*referenceSpeed);
                if(flutter){
                    float phase=(p.randomSeed&1023)*.006135923f;
                    float moving=before.x*.42f+before.z*.17f-advect.x;
                    float u=before.x*.91f+before.z*.44f-advect.y+.42f*Mathf.Sin(moving);
                    float v=before.z*1.31f-before.y*.79f-advect.z;
                    // Periodic arguments also at the wrap of each phase.
                    float front=Mathf.Sin(v+.48f*Mathf.Sin(moving)+.55f*Mathf.Cos(u));
                    float pulse=.91f+.34f*Mathf.Sin(moving+before.y*.54f)+.23f*front;
                    float gust=Mathf.Min(1.26f,.11f+air.magnitude*.32f)*(1.14f-size*.51f)*pulse;
                    equilibrium.x+=gust*(Mathf.Sin(v)+.37f*Mathf.Cos(phase+seconds*4.8f));
                    equilibrium.z+=gust*(Mathf.Cos(u)+.39f*Mathf.Sin(phase+seconds*5.2f));
                    float eddy=Mathf.Sin(2f*u-v+before.y*.67f-seconds*.55f);
                    float rotation=Mathf.Cos(phase+seconds*(3.25f+2.6f*size));
                    // Perpendicular gradient of a travelling wave train.
                    // Flakes on opposite sides of its crest curl apart.
                    equilibrium.x+=gust*(.43f*eddy+.17f*rotation);
                    equilibrium.z+=gust*(.72f*eddy-.13f*rotation);
                    equilibrium.y+=gust*(.41f*Mathf.Sin(u+v)+.16f*eddy)+.12f*rotation;
                    float lift=Mathf.Max(0,1-(before.y-flightFloor)*1.75f)*Mathf.Max(0,front);
                    equilibrium.y+=lift*gust*(1.8f-.83f*size);
                    float wake=Mathf.Clamp01(air.magnitude*.42f);
                    equilibrium.x+=.17f*front*equilibrium.x*wake;
                    equilibrium.z+=.17f*front*equilibrium.z*wake;
                    if(p.startLifetime-p.remainingLifetime<=dt+.00001f)p.velocity=equilibrium;
                }
                var after=before+equilibrium*elapsed+(p.velocity-equilibrium)*(tau*response);
                if((parcelVolumeCm3>0 && after.y<flightFloor-.01f)||region.CrossedRoof(before,after)){particles[i].remainingLifetime=0;continue;}
                particles[i].position=after;
                particles[i].velocity=Vector3.LerpUnclamped(p.velocity,equilibrium,response);
            }
            }
            if(lanes==1)Simulate(0);else System.Threading.Tasks.Parallel.For(0,lanes,Simulate);
            systemFx.SetParticles(particles,count);Cost=(Time.realtimeSinceStartupAsDouble-t)*1000;
        }
        void OnDisable(){if(systemFx)systemFx.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);}
        void OnDestroy(){if(flakes)Destroy(flakes);}
    }
}