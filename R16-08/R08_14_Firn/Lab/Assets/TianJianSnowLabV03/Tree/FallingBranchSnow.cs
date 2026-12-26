using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.SnowLabV3
{
    internal sealed class FallingBranchSnow
    {
        struct Piece {internal Vector3 p,v;internal float mass,age,rotation,spin;internal int shape;internal bool split;}
        readonly Piece[] pieces=new Piece[192];
        readonly Matrix4x4[][] poses={new Matrix4x4[192],new Matrix4x4[192],new Matrix4x4[192]};
        readonly int[] counts=new int[3];
        readonly Mesh[] shapes=new Mesh[3];
        readonly System.Random random;
        readonly ParticleSystem powder,grains,settling;
        readonly Transform root;
        readonly Material chunkMaterial;
        readonly Action<UnityEngine.Object> own;
        int live;
        float fallingBudget;
        internal int Fragments {get; private set;}
        internal int Powder {get; private set;}
        internal int Grains {get; private set;}
        internal int Grounded {get; private set;}
        internal int Splits {get; private set;}
        internal float DepositedVolume {get; private set;}
        float Range(float a,float b)=>Mathf.Lerp(a,b,(float)random.NextDouble());

        internal FallingBranchSnow(Transform root,int seed,Material suppliedPowder,Action<UnityEngine.Object> own)
        {
            this.root=root;this.own=own;random=new System.Random(seed);
            chunkMaterial=SnowLook.Material("clump");
            for(int i=0;i<shapes.Length;i++)shapes[i]=Fragment(i);
            if(!suppliedPowder){
                // Reuse the project's HDRP soft-particle pass for fine suspensions.
                var shader=Resources.Load<Shader>("PassV02/AirborneSnow");
                if(!shader)shader=Shader.Find("TianJian/BlizzardV02/AirborneSnow");
                if(shader){
                    suppliedPowder=new Material(shader){name="Loose branch snow dust"};
                    suppliedPowder.SetFloat("_Mist",1);suppliedPowder.SetFloat("_LayerKind",4);own(suppliedPowder);
                }
            }
            powder=ParticlePool("Fine snow in suspension",suppliedPowder,false);
            grains=ParticlePool("Loose falling snow grains",chunkMaterial,true);
            settling=ParticlePool("Fresh crystals settling on the canopy",chunkMaterial,true);
            var fresh=settling.main;fresh.gravityModifier=.042f;fresh.maxParticles=270;
        }
        Mesh Fragment(int variant)
        {
            var g=new PineMesh();
            const int strips=12,rings=8;
            float phase=(variant+.8f)*1.76f;
            for(int k=0;k<=rings;k++)for(int j=0;j<=strips;j++){
                float v=Mathf.PI*k/rings,u=2*Mathf.PI*j/strips;
                var normal=new Vector3(Mathf.Sin(v)*Mathf.Cos(u),Mathf.Cos(v),Mathf.Sin(v)*Mathf.Sin(u));
                float coarse=.86f+.12f*Mathf.Sin(3*u+phase)*Mathf.Sin(v)+.10f*Mathf.Sin(2*v+phase)*Mathf.Cos(2*u);
                float torn=.863f+.22f*Mathf.PerlinNoise(normal.x*6+phase,normal.z*6+normal.y*2+phase);
                Vector3 p=Vector3.Scale(normal,new Vector3(.66f,.32f,.48f))*coarse*torn;
                p.y+=.12f*p.x+.13f*p.z*p.z;
                g.Vertex(p,Vector3.Scale(normal,new Vector3(1,1.9f,1.3f)).normalized,new Vector2(p.x,p.z));
                if(k==0||j==0)continue;
                int i=k*(strips+1)+j;
                g.Quad(i-strips-2,i-strips-1,i,i-1);
            }
            var mesh=new Mesh{name="Fractured granular snow shell "+variant};g.Write(mesh);own(mesh);return mesh;
        }
        ParticleSystem ParticlePool(string name,Material material,bool granular)
        {
            var go=new GameObject(name); go.transform.SetParent(root,false);own(go);
            var ps=go.AddComponent<ParticleSystem>();ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=ps.main;main.loop=true;main.playOnAwake=false;main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.maxParticles=granular?800:420;main.gravityModifier=granular?.82f:.105f;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
            var emission=ps.emission;emission.enabled=false;var shape=ps.shape;shape.enabled=false;
            var renderer=ps.GetComponent<ParticleSystemRenderer>(); renderer.sharedMaterial=material;renderer.maxParticleSize=.10f;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=granular;
            if(granular){renderer.renderMode=ParticleSystemRenderMode.Mesh;renderer.mesh=shapes[1];}
            else{
                var gradient=new Gradient();
                gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                    new[]{new GradientAlphaKey(.60f,0),new GradientAlphaKey(.79f,.13f),new GradientAlphaKey(0,1)});
                var fade=ps.colorOverLifetime;fade.enabled=true;fade.color=gradient;
                var size=ps.sizeOverLifetime;size.enabled=true;
                size.size=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.EaseInOut(0,.52f,1,1.42f));
            }
            ps.Play();
            if(!material)renderer.enabled=false;
            return ps;
        }
        void Scatter(Vector3 p,Vector3 velocity,Vector3 wind,float volume,bool impact)
        {
            int fine=Mathf.Clamp(Mathf.CeilToInt(Mathf.Pow(volume,.55f)*410),1,38);
            int grit=Mathf.Clamp(Mathf.CeilToInt(Mathf.Pow(volume,.57f)*1030),2,85);
            for(int i=0;i<fine+grit;i++){
                bool small=i>=grit;
                Vector3 scatter=new Vector3(Range(-1,1),Range(impact?.11f:-.4f,impact?.76f:.31f),Range(-1,1));
                var ep=new ParticleSystem.EmitParams{
                    position=p+scatter*(impact?.024f:.053f),
                    velocity=velocity*(small?.18f:.52f)+scatter*(small?.29f:.56f)+wind*(small?Range(.047f,.111f):Range(.009f,.023f)),
                    startSize=small?Range(.07f,.17f):Range(.008f,.029f), startLifetime=small?Range(.56f,1.15f):Range(.32f,.70f),
                    startColor=small?new Color(.82f,.89f,.97f,Range(.10f,.26f)):Color.white};
                (small?powder:grains).Emit(ep,1);
            }
            Powder+=fine;Grains+=grit;
        }
        void Spawn(Vector3 p,Vector3 v,float mass,bool split)
        {
            if(live>=pieces.Length || mass<1e-8f)return;
            pieces[live++]=new Piece{p=p,v=v,mass=mass,shape=random.Next(3),spin=Range(-185,185),rotation=Range(0,320),split=split};
            Fragments++;
        }
        internal void Shed(Vector3 point,Vector3 along,Vector3 wind,float volume)
        {
            if(volume<=0)return;
            Vector3 baseVelocity=along*Range(.14f,.38f)+Vector3.up*Range(-.21f,.14f)+wind*.014f;
            int n=Mathf.Clamp(Mathf.CeilToInt(volume/.0011f),1,6);
            for(int i=0;i<n;i++){
                var off=new Vector3(Range(-.069f,.069f),Range(-.018f,.031f),Range(-.075f,.075f));
                Spawn(point+off,baseVelocity+off*2.7f,volume*.76f/n,true);
            }
            Scatter(point,baseVelocity,wind,volume*.24f,false);
        }
        internal void Snowfall(Vector3 branch,Vector3 wind,float dt,float rate)
        {
            fallingBudget+=Mathf.Min(.25f,dt)*Mathf.Lerp(14,86,Mathf.Clamp01(rate/.026f));
            int count=Mathf.FloorToInt(fallingBudget);fallingBudget-=count;
            for(int i=0;i<count;i++){
                float drop=Range(.18f,1.30f), down=Range(.34f,.65f);
                float lifetime=(Mathf.Sqrt(down*down+.824f*drop)-down)/.412f;
                var motion=Vector3.down*down+Vector3.ProjectOnPlane(wind,Vector3.up)*.032f;
                var end=branch+new Vector3(Range(-1,1),Range(-.16f,.18f),Range(-.54f,.56f));
                var ep=new ParticleSystem.EmitParams{position=end+Vector3.up*drop-Vector3.ProjectOnPlane(motion,Vector3.up)*lifetime,
                    velocity=motion,startSize=Range(.0055f,.0145f),startLifetime=lifetime,startColor=Color.white};
                settling.Emit(ep,1);
            }
        }
        internal void Tick(float dt,Vector3 wind,Action<Vector3,float> deposit,Func<Vector3,float> groundHeight,bool render)
        {
            using var fallSample=SnowProfiling.Fall.Auto();
            Array.Clear(counts,0,counts.Length);
            for(int i=live-1;i>=0;i--){
                var a=pieces[i];a.age+=dt;
                Vector3 previous=a.p;
                a.v+=Vector3.down*(9.81f*dt);a.v+=Vector3.ProjectOnPlane(wind*.056f-a.v,Vector3.up)*(.54f*dt);
                a.p+=a.v*dt;a.rotation+=a.spin*dt;
                float radius=Mathf.Pow(a.mass,1f/3f)*.38f;
                bool hit=false;Vector3 at=default;
                if(a.v.y<0){
                    Vector3 delta=a.p-previous;
                    if(Physics.Raycast(previous+Vector3.up*radius,delta.normalized,out var contact,delta.magnitude+2*radius,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) && contact.normal.y>.35f){
                        at=contact.point;hit=true;
                    }
                    else if(groundHeight!=null){
                        float y=groundHeight(a.p);if(a.p.y-radius<=y && previous.y+radius>=y){at=new Vector3(a.p.x,y,a.p.z);hit=true;}
                    }
                }
                if(hit){
                    Grounded++;float caught=a.mass*.965f;DepositedVolume+=caught;
                    deposit?.Invoke(at,caught);Scatter(at+Vector3.up*.015f,Vector3.up*.2f,wind,a.mass-caught,true);
                    pieces[i]=pieces[--live];continue;
                }
                if(a.split && a.mass>.00019f && a.age>.14f && live<pieces.Length){
                    a.split=false;float child=a.mass*Range(.28f,.47f);a.mass-=child;Splits++;
                    Spawn(a.p+Vector3.right*.013f,a.v+new Vector3(Range(.16f,.48f),Range(-.21f,.02f),Range(-.32f,.32f)),child*.945f,false);
                    Scatter(a.p,a.v,wind,child*.055f,false);
                }
                if(a.age>4){pieces[i]=pieces[--live];continue;}
                pieces[i]=a;
                float size=Mathf.Pow(a.mass*4.6f,1f/3f);
                poses[a.shape][counts[a.shape]++]=Matrix4x4.TRS(a.p,Quaternion.Euler(a.rotation*.61f,a.rotation,a.rotation*.54f),Vector3.one*size);
            }
            if(!render||!SystemInfo.supportsInstancing)return;
            var draw=new RenderParams(chunkMaterial){shadowCastingMode=ShadowCastingMode.On,receiveShadows=true,
                layer=root.gameObject.layer,worldBounds=new Bounds(root.position+Vector3.up,Vector3.one*32)};
            for(int i=0;i<3;i++)if(counts[i]>0)Graphics.RenderMeshInstanced(draw,shapes[i],0,poses[i],counts[i]);
        }
    }
}
