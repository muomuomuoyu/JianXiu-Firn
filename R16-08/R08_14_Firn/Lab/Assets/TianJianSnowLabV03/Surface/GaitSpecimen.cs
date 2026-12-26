using UnityEngine;

namespace TianJian.SnowLabV3
{
    // Deterministic motion drives real outsole sockets. Animation integrations may send their own sockets through Contact().
    [DisallowMultipleComponent]
    public sealed class GaitSpecimen : MonoBehaviour
    {
        SnowPatch patch;BootSpray spray;GaitRig rig;
        readonly Vector3[] feet=new Vector3[2],planted=new Vector3[2],previousContact=new Vector3[2];
        readonly bool[] stance=new bool[2];readonly float[] load=new float[2];
        readonly Quaternion[] footRotation=new Quaternion[2],plantedHeading=new Quaternion[2];
        static readonly Vector3 Heel=new Vector3(0,0,-.077f);
        static Vector3 Inner(int i)=>new Vector3(i==0?.037f:-.037f,0,.082f);
        static Vector3 Outer(int i)=>new Vector3(i==0?-.031f:.031f,0,.071f);
        Vector3 lastCenter,face,swordTip;
        float clock=-1,distance,sinceSlide,sinceBody;
        bool airborne,impactMade;
        public Vector3 Focus{get;private set;}
        public Vector3 LastContact{get;private set;}
        public float SoleError{get;private set;}
        public int Contacts{get;private set;}
        public int CoatWrites{get;private set;}
        public int SteelWrites{get;private set;}
        public int Clumps=>spray?spray.Clumps:0;
        public int Grains=>spray?spray.Grains:0;
        public int Dust=>spray?spray.Dust:0;
        public bool Autoplay;
        public float Duration=>15f;
        public Vector3 LeftSole=>rig==null?transform.position:rig.boots[0].position;
        public Vector3 RightSole=>rig==null?transform.position:rig.boots[1].position;
        public string Motion{get;private set;}
        public void Configure(SnowPatch surface)
        {
            patch=surface;
            if(rig==null){rig=new GaitRig(transform);spray=gameObject.AddComponent<BootSpray>();spray.Setup(surface);}
            ResetState();Seek(0);
        }
        void ResetState()
        {
            clock=-1;distance=0;airborne=false;impactMade=false;sinceSlide=sinceBody=0;
            lastCenter=Place(Path(0));face=patch.transform.forward;Focus=lastCenter;
            LastContact=lastCenter;Contacts=CoatWrites=SteelWrites=0;SoleError=0;spray.ResetSpray();
            for(int i=0;i<2;i++){stance[i]=false;load[i]=0;previousContact[i]=lastCenter;}
        }
        void Update(){if(Autoplay&&patch&&clock<Duration)Seek(Mathf.Min(Duration,Mathf.Max(0,clock)+Time.deltaTime));}
        void OnDestroy(){rig?.Dispose();}
        static Vector2 P(float x,float z)=>new Vector2(x,z);
        static Vector2 Path(float t)
        {
            if(t<=3.2f)return Vector2.Lerp(P(-1.3f,-1.7f),P(-1.04f,.05f),t/3.2f);
            if(t<=5.1f)return Vector2.Lerp(P(-1.04f,.05f),P(-.66f,1.42f),(t-3.2f)/1.9f);
            if(t<=6.2f){float u=(t-5.1f)/1.1f;return Vector2.Lerp(P(-.66f,1.42f),P(-.31f,1.68f),1-(1-u)*(1-u));}
            if(t<=8.4f){float u=(t-6.2f)/2.2f;return Vector2.Lerp(P(-.31f,1.68f),P(1.13f,1.19f),u)+P(0,.15f*Mathf.Sin(u*Mathf.PI));}
            if(t<=10.7f)return Vector2.Lerp(P(1.13f,1.19f),P(1.17f,.24f),Mathf.SmoothStep(0,1,(t-8.4f)/2.3f));
            if(t<=12.7f)return Vector2.Lerp(P(1.17f,.24f),P(.81f,-.89f),Mathf.SmoothStep(0,1,(t-10.7f)/2f));
            return Vector2.Lerp(P(.81f,-.89f),P(.77f,-1.04f),Mathf.SmoothStep(0,1,(t-12.7f)/.65f));
        }
        Vector3 Place(Vector2 local)
        {
            var p=patch.transform.TransformPoint(new Vector3(local.x,0,local.y));p.y=patch.Height(p);return p;
        }
        public void Seek(float seconds)
        {
            if(!patch)return;
            float next=Mathf.Clamp(seconds,0,Duration);
            if(clock>=0 && next<clock-.0001f){patch.ResetSurface();ResetState();}
            if(clock<0){clock=0;Pose(0,0);}
            // The same impulse and pressure integration is used at editor and standalone render rates.
            while(clock+.00001f<next){float dt=Mathf.Min(1/48f,next-clock);clock+=dt;Pose(clock,dt);}
            spray.Flush();patch.Flush();
        }
        public bool Contact(Transform soleSocket,bool left,float pressure,float slide,Vector3 velocity)
        {
            if(!soleSocket || !patch || !patch.Contains(soleSocket.position))return false;
            var at=soleSocket.position;float y=patch.Height(at);
            if(at.y>y+.06f||at.y<patch.transform.position.y-.03f)return false;
            int before=patch.Writes;
            patch.Stamp(at,soleSocket.forward,left,pressure,slide);
            if(patch.Writes==before)return false;
            LastContact=new Vector3(at.x,patch.Height(at),at.z);Contacts++;
            spray.Burst(LastContact,velocity,pressure,Mathf.Max(0,y-patch.transform.position.y),slide>.3f?SnowMotion.Skid:SnowMotion.Walk);return true;
        }
        void Write(Vector3 at,int foot,float q,float slip,SnowMotion mode,bool sprayNow)
        {
            float y=patch.Height(at);at.y=y;int before=patch.Writes;
            patch.Stamp(at,plantedHeading[foot]*Vector3.forward,foot==0,q,slip);
            if(patch.Writes==before)return;
            at.y=patch.Height(at);LastContact=at;previousContact[foot]=at;Contacts++;
            if(sprayNow)spray.Burst(at,face,q,Mathf.Max(.014f,y-patch.transform.position.y),mode);
        }
        Vector3 Support(Vector3 origin,Quaternion rotation,Vector3 socket)
        {
            var sample=origin+rotation*socket;sample.y=patch.Height(sample);return sample;
        }
        void FitSupport(int i,bool compress)
        {
            var origin=feet[i];var heading=plantedHeading[i];
            var rot=heading;float hi=0,lo=0;
            // Iteration accounts for the footprint moving slightly in XZ as a rigid boot tips.
            for(int j=0;j<3;j++){
                var heel=Support(origin,rot,Heel);var inner=Support(origin,rot,Inner(i));var outer=Support(origin,rot,Outer(i));
                var normal=Vector3.Cross(inner-heel,outer-heel).normalized;if(normal.y<0)normal=-normal;
                normal=Vector3.RotateTowards(Vector3.up,normal,28*Mathf.Deg2Rad,0);
                rot=Quaternion.LookRotation(Vector3.ProjectOnPlane(heading*Vector3.forward,normal),normal);
            }
            for(int j=0;j<(compress?2:1);j++){
                float a=Support(origin,rot,Heel).y-(rot*Heel).y;
                float b=Support(origin,rot,Inner(i)).y-(rot*Inner(i)).y;
                float c=Support(origin,rot,Outer(i)).y-(rot*Outer(i)).y;
                hi=Mathf.Max(a,b,c);lo=Mathf.Min(a,b,c);
                if(!compress||j!=0||hi-lo<.0055f)break;
                origin.y=lo+.002f;int before=patch.Writes;
                patch.SeatSole(origin,rot,i==0,.82f);
                if(patch.Writes>before){Contacts++;LastContact=origin;}
            }
            // Place on the highest remaining support after the real mesh was compressed.
            origin.y=hi;feet[i]=origin;footRotation[i]=rot;
        }
        void Pose(float t,float dt)
        {
            var center=Place(Path(t));var ahead=Place(Path(Mathf.Min(Duration,t+.028f)));
            var want=Vector3.ProjectOnPlane(ahead-center,Vector3.up);
            if(want.sqrMagnitude>.0000003f)face=Vector3.Slerp(face,want.normalized,dt>0?Mathf.Clamp01(dt*14):1).normalized;
            var across=Vector3.Cross(Vector3.up,face);distance+=Vector3.ProjectOnPlane(center-lastCenter,Vector3.up).magnitude;
            SnowMotion action=t<3.2f?SnowMotion.Walk:t<5.1f?SnowMotion.Run:t<6.2f?SnowMotion.Brake:t<8.4f?SnowMotion.Skid:t<10.7f?SnowMotion.Land:t<12.7f?SnowMotion.Roll:SnowMotion.Blade;
            Motion=action.ToString();bool sliding=action==SnowMotion.Skid||action==SnowMotion.Brake;
            float jump=0;
            if(t>8.67f && t<9.70f) {float u=(t-8.67f)/1.03f;jump=4*.47f*u*(1-u);}
            bool onAir=jump>.008f,land=airborne&&!onAir;
            float roll=action==SnowMotion.Roll?360f*Mathf.SmoothStep(0,1,(t-10.77f)/1.73f):0;
            float rolled=Mathf.Sin(roll*Mathf.Deg2Rad*.5f);
            float crouch=sliding?.32f:action==SnowMotion.Roll?.31f*rolled:
                action==SnowMotion.Land?.5f*Mathf.Exp(-Mathf.Pow((t-9.76f)/.24f,2)):0;
            float stride=action==SnowMotion.Run?.91f:.70f;
            float nominal=distance/stride;
            sinceSlide+=dt;sinceBody+=dt;
            bool newSlide=sliding&&sinceSlide>=.045f;
            if(newSlide)sinceSlide=0;
            for(int i=0;i<2;i++)
            {
                float side=i==0?-1:1, ph=Mathf.Repeat(nominal+i*.50f,1);
                var hipLine=center+across*side*(sliding?.144f:.104f);
                bool walking=action==SnowMotion.Walk||action==SnowMotion.Run;
                bool down=!onAir&&(walking?ph<.61f:rolled<.27f);
                float rise=0;Vector3 at=hipLine;
                var heading=Quaternion.LookRotation(face,Vector3.up)*Quaternion.Euler(0,side*5,0);
                if(walking){
                    if(down){if(!stance[i]){planted[i]=hipLine+face*(stride*.25f);plantedHeading[i]=heading;load[i]=-1;}at=planted[i];}
                    else{float u=Mathf.Clamp01((ph-.61f)/.39f);at=hipLine+face*Mathf.Lerp(-stride*.34f,stride*.25f,Mathf.SmoothStep(0,1,u));rise=Mathf.Sin(Mathf.PI*u)*(action==SnowMotion.Run?.17f:.106f);}
                }else{
                    at+=face*(side*(sliding?.12f:.043f));
                    if(sliding){planted[i]=at;plantedHeading[i]=heading;}
                    else if(down){
                        // Keep a planted boot fixed while the hips advance. Replant at a new reachable support.
                        var travel=Vector3.ProjectOnPlane(at-planted[i],Vector3.up);
                        if(!stance[i]||travel.sqrMagnitude>.029f){
                            stance[i]=false;planted[i]=at;plantedHeading[i]=heading;
                        }
                        at=planted[i];
                    }
                    if(!down)rise=onAir?jump+.06f*Mathf.Sin(Mathf.PI*(t-8.67f)/1.03f):.33f*rolled;
                }
                if(down){
                    if(walking){
                        float q=(.54f+.36f*Mathf.Sin(Mathf.PI*Mathf.Clamp01(ph/.61f)))*(action==SnowMotion.Run?1.12f:.89f);
                        if(q>load[i]+.045f){Write(at,i,q,0,action,!stance[i]);load[i]=q;}
                    }else if(sliding){
                        if(newSlide||!stance[i]){
                            var from=previousContact[i];float travel=Vector3.ProjectOnPlane(at-from,Vector3.up).magnitude;
                            // Short continuous sweeps join successive sole samples; jumps between trajectories start a new contact.
                            if(travel>.025f&&travel<.27f)Write(Vector3.Lerp(from,at,.5f),i,.69f,.88f,action,false);
                            Write(at,i,action==SnowMotion.Brake?.93f:.74f,.95f,action,Mathf.FloorToInt(t*9)%3==0);
                        }
                    }else if(land||!stance[i])Write(at,i,land?1:.66f,0,action,true);
                }
                at.y=patch.Height(at)+rise;
                footRotation[i]=down?plantedHeading[i]:heading*Quaternion.Euler(8*Mathf.Sin(ph*Mathf.PI*2),0,0);
                feet[i]=at;stance[i]=down;
            }
            for(int i=0;i<2;i++)if(stance[i])FitSupport(i,true);
            var tip=center+across*.23f+face*.71f;float solid=patch.Height(tip);
            float swing=action==SnowMotion.Blade?Mathf.Clamp01((t-12.84f)/1.47f):0;
            float bladeWeight=action==SnowMotion.Blade?Mathf.SmoothStep(0,1,Mathf.Clamp01((t-12.72f)/.36f)):0;
            float bladeHeight=swing<.46f?Mathf.Lerp(.54f,1.30f,swing/.46f):Mathf.Lerp(1.30f,-.042f,Mathf.SmoothStep(0,1,(swing-.46f)/.50f));
            tip.y=solid+Mathf.Max(0,bladeHeight);
            swordTip=tip;center.y=.5f*(patch.Height(center+across*.1f)+patch.Height(center-across*.1f))+jump;
            Focus=center+Vector3.up*(.56f-.23f*rolled);rig.Place(center,face,feet,footRotation,crouch,roll,nominal*2*Mathf.PI,bladeWeight,swordTip);
            if(rolled>.42f){
                var body=rig.CoatContact(patch,out float gap);
                // Fit the loaded side of the rolling coat onto the real snow bed. Re-project after the shift.
                if(gap<-.026f){
                    center.y+=-.026f-gap;
                    rig.Place(center,face,feet,footRotation,crouch,roll,nominal*2*Mathf.PI,bladeWeight,swordTip);
                    body=rig.CoatContact(patch,out gap);
                }
                if(gap<=.014f && sinceBody>.065f){
                    float loose=patch.Height(body)-patch.transform.position.y;
                    body.y=patch.Height(body);int before=patch.Writes;patch.BodyStamp(body,face,.70f+.22f*rolled,false);
                    if(patch.Writes>before)CoatWrites++;
                    body.y=patch.Height(body);LastContact=body;spray.Burst(body,face,.56f,loose,SnowMotion.Roll);sinceBody=0;
                }
            }
            var steel=rig.SteelTip;
            if(action==SnowMotion.Blade && bladeHeight<=0 && !impactMade && steel.y<=patch.Height(steel)+.012f){
                steel.y=patch.Height(steel);int before=patch.Writes;patch.BodyStamp(steel,face,1,true);
                if(patch.Writes>before)SteelWrites++;steel.y=patch.Height(steel);LastContact=steel;
                spray.Burst(steel,face,.94f,Mathf.Max(.02f,solid-patch.transform.position.y),action);impactMade=true;
            }
            // Measure actual fitted boot geometry at the heel and both metatarsal heads.
            // Positive clearance above the contact bed indicates visible floating.
            SoleError=0;
            for(int i=0;i<2;i++)if(stance[i]){
                var heel=rig.boots[i].TransformPoint(Heel);
                var inner=rig.boots[i].TransformPoint(Inner(i));
                var outer=rig.boots[i].TransformPoint(Outer(i));
                SoleError=Mathf.Max(SoleError,Mathf.Max(heel.y-patch.Height(heel),Mathf.Max(inner.y-patch.Height(inner),outer.y-patch.Height(outer))));
            }
            airborne=onAir;lastCenter=center;spray.Step(dt);
        }
    }
}
