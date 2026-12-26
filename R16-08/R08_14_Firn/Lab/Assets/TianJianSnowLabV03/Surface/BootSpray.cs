using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    internal enum SnowMotion { Walk, Run, Brake, Skid, Land, Roll, Blade }

    internal sealed class BootSpray : MonoBehaviour
    {
        struct Item {public Vector3 p,v;public float size,age,life,spin,mass;}
        sealed class Stream
        {
            public Item[] pool=new Item[400]; public ParticleSystem.Particle[] render=new ParticleSystem.Particle[400];
            public ParticleSystem system;public int count;
        }
        readonly Stream[] streams={new Stream(),new Stream(),new Stream()};
        System.Random random=new System.Random(8432);
        SnowPatch patch;Mesh grain;Material dustMaterial;
        public int Clumps{get;private set;} public int Grains{get;private set;} public int Dust{get;private set;}
        float Value()=>(float)random.NextDouble();
        public void Setup(SnowPatch patch)
        {
            this.patch=patch;
            grain=GrainMesh();
            dustMaterial=new Material(Resources.Load<Shader>("TJSnowV3/SuspendedGrains")){name="Suspended dry snow"};
            for(int i=0;i<streams.Length;i++){
                var node=new GameObject(new[]{"Displaced clods","Loose crystals","Wind carried fines"}[i]);
                node.transform.SetParent(transform,false);
                var ps=node.AddComponent<ParticleSystem>();ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                var main=ps.main;main.playOnAwake=false;main.startLifetime=3;main.maxParticles=400;main.simulationSpace=ParticleSystemSimulationSpace.World;
                var emission=ps.emission;emission.enabled=false;
                var renderer=ps.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode=i==2?ParticleSystemRenderMode.Billboard:ParticleSystemRenderMode.Mesh;
                if(i!=2)renderer.mesh=grain;
                renderer.sharedMaterial=i==2?dustMaterial:SnowLook.Material(i==0?"clump":"fresh");
                renderer.shadowCastingMode=i==0?ShadowCastingMode.On:ShadowCastingMode.Off;renderer.receiveShadows=i<2;
                ps.Play();ps.Pause();streams[i].system=ps;
            }
        }
        static Mesh GrainMesh()
        {
            const int bands=7,sides=11;
            var v=new Vector3[(bands+1)*(sides+1)];var t=new int[bands*sides*6];int w=0;
            for(int j=0;j<=bands;j++)for(int i=0;i<=sides;i++){
                float a=i*2*Mathf.PI/sides,b=j*Mathf.PI/bands;
                var pos=new Vector3(Mathf.Cos(a)*Mathf.Sin(b),Mathf.Cos(b),Mathf.Sin(a)*Mathf.Sin(b));
                float crest=.85f+.14f*Mathf.Sin(pos.x*8.6f+pos.z*6.2f)*Mathf.Cos(pos.y*7.3f-.13f);
                int k=j*(sides+1)+i;v[k]=Vector3.Scale(pos,new Vector3(.56f,.44f,.60f))*crest;
                if(j==bands||i==sides)continue;
                t[w++]=k;t[w++]=k+1;t[w++]=k+sides+1;t[w++]=k+1;t[w++]=k+sides+2;t[w++]=k+sides+1;
            }
            var m=new Mesh{name="Fractured granular aggregate",vertices=v,triangles=t};m.RecalculateNormals();m.RecalculateTangents();m.RecalculateBounds();return m;
        }
        public void Burst(Vector3 at,Vector3 velocity,float pressure,float loose,SnowMotion motion)
        {
            if(loose<.004f)return;
            int mode=(int)motion;
            // Scatter fraction and angular bias differ for a shear, a planted heel, and a narrow blade.
            float shove=motion==SnowMotion.Skid||motion==SnowMotion.Brake?1.45f:motion==SnowMotion.Land?1.14f:motion==SnowMotion.Blade?1.7f:.72f;
            float energy=Mathf.Clamp01(pressure)*Mathf.Clamp(loose/.14f,.15f,1.35f);
            int cl=Mathf.CeilToInt(energy*(motion==SnowMotion.Walk?1:motion==SnowMotion.Run?2:motion==SnowMotion.Blade?2:4));
            int gr=Mathf.CeilToInt(energy*(motion==SnowMotion.Walk?8:motion==SnowMotion.Roll?22:14));
            int fin=Mathf.CeilToInt(energy*(motion==SnowMotion.Walk?5:motion==SnowMotion.Blade?8:14));
            var forward=Vector3.ProjectOnPlane(velocity,Vector3.up).normalized;
            if(forward.sqrMagnitude<.1f)forward=Vector3.forward;
            var side=Vector3.Cross(Vector3.up,forward);
            for(int kind=0;kind<3;kind++){
                int count=kind==0?cl:kind==1?gr:fin;var stream=streams[kind];
                for(int n=0;n<count&&stream.count<stream.pool.Length;n++){
                    float a=Value()*2*Mathf.PI;
                    float bias=motion==SnowMotion.Land?.04f:(motion==SnowMotion.Walk||motion==SnowMotion.Run?-.43f:.82f);
                    var planar=forward*(Mathf.Cos(a)*.67f+bias)+side*Mathf.Sin(a)*.9f;
                    var size=kind==0?Mathf.Lerp(.012f,.038f,Value()):kind==1?Mathf.Lerp(.003f,.012f,Value()):Mathf.Lerp(.018f,.063f,Value());
                    var pos=at+side*(Value()-.5f)*.075f+forward*(Value()-.5f)*.065f;
                    var item=new Item{p=pos+Vector3.up*.005f,v=planar*((.22f+.85f*Value())*shove)+Vector3.up*(kind==2?.09f+.23f*Value():.27f+.8f*Value()*energy),
                        size=size,age=0,spin=Value()*5,life=kind==2?.25f+.75f*Value():1.25f,mass=kind==0?size*size*size*60*.5f:0};
                    stream.pool[stream.count++]=item;
                    if(kind==0)Clumps++;else if(kind==1)Grains++;else Dust++;
                }
            }
        }
        public void Step(float dt)
        {
            using var spraySample=SnowProfiling.Spray.Auto();
            for(int kind=0;kind<3;kind++){
                var stream=streams[kind];
                for(int i=0;i<stream.count;){
                    var e=stream.pool[i];e.age+=dt;
                    if(kind==2){
                        var wind=new Vector3(.76f+.17f*Mathf.Sin(2.2f*e.age+e.spin),-.025f,.14f);
                        e.v=Vector3.Lerp(e.v,wind,Mathf.Min(1,dt*2.7f));
                    }else e.v+=Vector3.down*(kind==0?9.81f:6.4f)*dt;
                    e.p+=e.v*dt;
                    float floor=patch.Contains(e.p)?patch.Height(e.p):patch.transform.position.y;
                    bool landed=kind<2&&e.v.y<0&&e.p.y<=floor+e.size*.25f;
                    if(landed&&e.mass>0)patch.Deposit(e.p,e.mass);
                    if(landed||e.age>=e.life){stream.pool[i]=stream.pool[--stream.count];continue;}
                    stream.pool[i]=e;i++;
                }
            }
        }
        public void Flush()
        {
            for(int kind=0;kind<3;kind++){
                var stream=streams[kind];
                for(int i=0;i<stream.count;i++){
                    var e=stream.pool[i];float life=e.age/e.life;
                    var grain=new ParticleSystem.Particle{position=e.p,startLifetime=e.life,remainingLifetime=e.life-e.age,
                        rotation=e.spin+e.age*2,startSize=e.size*(kind==2?1+.7f*life:1),
                        startColor=kind==2?new Color(.72f,.79f,.84f,.19f*(1-life)):Color.white};
                    stream.render[i]=grain;
                }
                stream.system.SetParticles(stream.render,stream.count);
            }
        }
        public void ResetSpray(){random=new System.Random(8432);Clumps=Grains=Dust=0;foreach(var stream in streams)stream.count=0;}
        void OnDestroy(){if(grain)Destroy(grain);if(dustMaterial)Destroy(dustMaterial);}
    }
}
