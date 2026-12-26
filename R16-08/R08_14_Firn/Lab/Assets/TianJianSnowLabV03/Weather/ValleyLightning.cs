using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.SnowLabV3
{
    internal sealed class ValleyLightning
    {
        internal float Intensity { get; private set; }
        internal float ThunderDelay { get; private set; }
        internal int NaturalEvents { get; private set; }
        internal int TrialEvents { get; private set; }
        internal int Branches { get; private set; }
        internal bool Trial { get; private set; }
        internal Vector3 Focus { get; private set; }
        readonly StormSpecimen storm;
        readonly System.Random random = new System.Random(55073);
        readonly LineRenderer[] lines = new LineRenderer[10];
        readonly Vector3[][] points = new Vector3[10][];
        readonly float[] starts = new float[4], gains = new float[4];
        readonly Light wash, boltLight, slopeLight;
        readonly AudioSource source;
        readonly Material mat;
        int pulses;
        float elapsed=20, untilThunder=-1;

        internal ValleyLightning(StormSpecimen owner)
        {
            storm=owner;
            mat=storm.AssetMaterial("V3Valley/Discharge");
            for (int i=0;i<lines.Length;i++)
            {
                var line=storm.NewObject("Cloud channel "+i).AddComponent<LineRenderer>();
                lines[i]=line;
                points[i]=new Vector3[33];
                line.useWorldSpace=true; line.sharedMaterial=mat; line.positionCount=0; line.enabled=false;
                line.shadowCastingMode=ShadowCastingMode.Off; line.receiveShadows=false; line.textureMode=LineTextureMode.Stretch;
                line.numCornerVertices=1;
            }
            wash=Lamp("Diffuse cloud bounce",true,false);
            boltLight=Lamp("Lightning in the snow curtain",false,false);
            slopeLight=Lamp("Near-bank snow and figure illumination",false,true);
            source=storm.NewObject("Delayed valley thunder").AddComponent<AudioSource>();
            source.clip=storm.Own(MakeWeatherAudio(true));
            source.playOnAwake=false; source.spatialBlend=.78f; source.rolloffMode=AudioRolloffMode.Logarithmic;
            source.minDistance=24; source.maxDistance=160; source.spread=85;
        }

        Light Lamp(string name,bool sun,bool shadows)
        {
            var o=storm.NewObject(name);
            var light=o.AddComponent<Light>();
            light.type=sun?LightType.Directional:LightType.Point;
            if (!o.TryGetComponent<HDAdditionalLightData>(out var hd)) hd=o.AddComponent<HDAdditionalLightData>();
            light.lightUnit=sun?LightUnit.Lux:LightUnit.Lumen;
            light.range=53;
            light.shadows=shadows?LightShadows.Soft:LightShadows.None;
            hd.volumetricDimmer=sun?.34f:1;
            light.enabled=false;
            return light;
        }

        float Range(float a,float b) => Mathf.Lerp(a,b,(float)random.NextDouble());

        internal void Strike(Camera cam,bool trial)
        {
            Trial=trial;
            if (trial) TrialEvents++; else NaturalEvents++;
            var forward=Vector3.ProjectOnPlane(cam.transform.forward,Vector3.up).normalized;
            if (forward.sqrMagnitude<.1f) forward=storm.transform.forward;
            var side=Vector3.Cross(Vector3.up,forward);
            float distance=trial?Range(23,31):Range(33,41);
            var ground=cam.transform.position+forward*distance+side*(trial?-.025f:Range(-.16f,.12f))*distance;
            var local=storm.transform.InverseTransformPoint(ground);
            ground.y=storm.transform.TransformPoint(new Vector3(local.x,WeatherBasin.Height(local.x,local.z),local.z)).y;
            float top=Mathf.Min(.48f,Mathf.Max(.20f,Mathf.Tan((cam.fieldOfView*.37f+Mathf.Asin(cam.transform.forward.y)*Mathf.Rad2Deg)*Mathf.Deg2Rad)));
            Focus=ground;
            Focus=new Vector3(ground.x,cam.transform.position.y+distance*top,ground.z);
            var end=trial?ground+side*Range(-.65f,.65f):Focus+side*distance*Range(.18f,.31f)-Vector3.up*distance*Range(.11f,.23f);
            var start=trial?Focus+side*Range(-2,1.1f):Focus-side*distance*.16f;
            Branches=0;
            Segment(start,end,32,trial?.51f:.40f,1f);
            int count=trial?8:5;
            for (int i=0;i<count;i++)
            {
                var p=points[0][random.Next(8,29)];
                Vector3 v=side*Range(-1,1)*distance*.15f-forward*Range(-2,2)-Vector3.up*Range(.6f,3.8f);
                Segment(p,p+v,8,Range(.13f,.24f),Range(.26f,.71f));
            }
            for (int i=Branches;i<lines.Length;i++) lines[i].enabled=false;
            var tint=trial?new Color(.82f,.72f,1):new Color(.72f,.84f,1);
            wash.color=boltLight.color=slopeLight.color=tint;
            wash.transform.rotation=Quaternion.LookRotation((-forward*.58f+side*.36f-Vector3.up).normalized);
            boltLight.transform.position=Focus-forward*2;
            // A broad source inside the field provides real distance falloff on snow and clothing.
            slopeLight.transform.position=cam.transform.position+forward*11-side*(trial?6:8)+Vector3.up*(trial?4.8f:7.5f);
            pulses=trial?4:random.Next(2,4);
            starts[0]=0; gains[0]=trial?.45f:1f;
            for (int i=1;i<pulses;i++)
            {
                starts[i]=starts[i-1]+(trial?.275f:Range(.095f,.27f));
                gains[i]=trial?Mathf.Lerp(.48f,1f,(float)i/(pulses-1)):Range(.31f,.68f);
            }
            elapsed=0;
            ThunderDelay=Vector3.Distance(cam.transform.position,trial?ground:Focus)/343f;
            source.transform.position=trial?ground:Focus;
            source.pitch=trial?.82f:Range(.87f,1.07f);
            source.volume=trial?.89f:.74f;
            untilThunder=ThunderDelay;
            Step(0);
        }

        void Segment(Vector3 a,Vector3 b,int steps,float width,float alpha)
        {
            int i=Branches++;
            var path=points[i]; path[0]=a; path[steps]=b;
            float offset=Vector3.Distance(a,b)*.16f;
            for (int span=steps;span>1;span/=2)
            {
                for (int j=0;j<steps;j+=span)
                    path[j+span/2]=(path[j]+path[j+span])*.5f+new Vector3(Range(-1,1),Range(-1,1),Range(-1,1))*offset;
                offset*=.53f;
            }
            var line=lines[i]; line.positionCount=steps+1;
            for (int j=0;j<=steps;j++) line.SetPosition(j,path[j]);
            line.startWidth=width; line.endWidth=width*(i==0?.64f:.25f);
            line.startColor=new Color(1,1,1,alpha); line.endColor=new Color(1,1,1,alpha*.67f); line.enabled=true;
        }

        internal void Step(float dt)
        {
            if (untilThunder>=0 && (untilThunder-=dt)<=0) { source.Play(); untilThunder=-1; }
            elapsed+=dt;
            float energy=0;
            for (int i=0;i<pulses;i++)
            {
                float t=elapsed-starts[i];
                if (t>=0) energy += gains[i]*Mathf.Exp(-t/(Trial?.102f:.079f))*Mathf.Clamp01(t/.010f+.18f);
            }
            Intensity=Mathf.Clamp01(energy);
            bool lit=Intensity>.004f;
            if (!lit && !wash.enabled && elapsed>2) return;
            wash.enabled=boltLight.enabled=slopeLight.enabled=lit;
            wash.intensity=Intensity*(Trial?6900:4300);
            boltLight.intensity=Intensity*(Trial?5600000:3600000);
            slopeLight.intensity=Intensity*(Trial?2500000:1670000);
            mat.SetVector("_Pulse",new Vector4(Intensity,Trial?1:0,NaturalEvents+TrialEvents,0));
            if (!lit && elapsed>1.3f) for(int i=0;i<Branches;i++) lines[i].enabled=false;
        }

        internal static AudioClip MakeWeatherAudio(bool thunder)
        {
            const int rate=24000;
            int count=(thunder?5:7)*rate;
            var data=new float[count]; var rng=new System.Random(thunder?713:404);
            float low=0,body=0,bright=0,peak=0;
            for (int i=0;i<count;i++)
            {
                float t=i/(float)rate,noise=(float)(rng.NextDouble()*2-1);
                low+=(noise-low)*.017f; body+=(noise-body)*.062f; bright+=(noise-bright)*.21f;
                if(thunder)
                {
                    float envelope=Mathf.Min(1,t*69)*Mathf.Exp(-t*.88f);
                    float echo=Mathf.Exp(-Mathf.Pow((t-.72f)/.22f,2))+.55f*Mathf.Exp(-Mathf.Pow((t-1.42f)/.31f,2));
                    data[i]=(low*2.9f+Mathf.Sin(t*(208-t*18)+low*1.35f)*.075f)*(envelope+echo*.56f)
                            + bright*.48f*Mathf.Exp(-t*14)*Mathf.Min(1,t*100);
                }
                else
                {
                    float breeze=.53f+.26f*Mathf.Sin(2*Mathf.PI*t/7)+.12f*Mathf.Cos(4*Mathf.PI*t/7);
                    data[i]=(low*1.45f+(body-low)*.82f+(bright-body)*.17f)*breeze;
                }
                peak=Mathf.Max(peak,Mathf.Abs(data[i]));
            }
            int seam=rate/20;
            for (int i=0;i<count;i++)
                data[i]=data[i]/Mathf.Max(.01f,peak)*.83f*Mathf.Min(1,Mathf.Min(i,count-i-1)/(float)(thunder?80:seam));
            var clip=AudioClip.Create(thunder?"Valley rolling thunder":"Wind over ice and grain",count,1,rate,false);
            clip.SetData(data,0); return clip;
        }
    }
}
