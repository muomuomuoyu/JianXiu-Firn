using UnityEngine;
using UnityEngine.InputSystem;

namespace TianJian.BlizzardV02
{
    public enum BlizzardAction { None, Jump, Slide, Kneel, Brace, Roll, Fall, Strike, Brake, Drop, Pulse, Slash, Melt }

    [RequireComponent(typeof(CharacterController))]
    public sealed class BlizzardTestWalker : MonoBehaviour
    {
        public Material clothMaterial, bootMaterial, skinMaterial, powderMaterial;
        public bool ExternalControl { get; set; }
        public static event System.Action<Vector3,Vector3,float> FoliageStrike;
        public int LeftCount => feet[0] ? feet[0].Accepted : 0;
        public int RightCount => feet[1] ? feet[1].Accepted : 0;
        public int LandingCount { get; private set; }
        public int SlideCount { get; private set; }
        public bool Grounded => grounded;
        public Vector3 LeftContact => feet[0] ? feet[0].LastContact : transform.position;
        public Vector3 RightContact => feet[1] ? feet[1].LastContact : transform.position;
        public int Count(SnowStampShape shape) => accepted[(int)shape];
        [SerializeField, HideInInspector] int[] accepted = new int[System.Enum.GetValues(typeof(SnowStampShape)).Length];
        [SerializeField, HideInInspector] SnowInteractionEmitter[] feet = new SnowInteractionEmitter[2];
        [SerializeField, HideInInspector] Transform[] shins = new Transform[2], thighs = new Transform[2], arms = new Transform[2];
        readonly Vector3[] plantedAt = new Vector3[2];
        readonly bool[] planted = new bool[2];
        [SerializeField,HideInInspector] Transform[] boots=new Transform[2];
        SnowInteractionEmitter knee, palm, chest, blade;
        Transform trunk, head, belt, staff;
        CharacterController controller;
        Rigidbody drop;
        Vector2 input;
        bool run, grounded, jumping;
        Vector3 velocity, slideDirection;
        float rise, phase, elapsed, actionLength;
        BlizzardAction action;
        TravellerMantle mantle;
        BlizzardAtmosphere air;
        readonly float[] nextFootSpray=new float[2];
        float nextBodySpray;
        bool landingEmission;

        void Awake()
        {
            controller=GetComponent<CharacterController>();
            // Very short movement updates still need a contact query at high frame rates.
            controller.minMoveDistance=0f;
            controller.height=1.74f; controller.center=Vector3.up*.87f; controller.radius=.26f;
            controller.skinWidth=.018f; controller.stepOffset=.29f; controller.slopeLimit=56;
            for(int i=0;i<2;i++)
            {
                string side=i==0?"Left":"Right";
                feet[i]=Sensor(side+" sole",SnowStampShape.Foot,new Vector2(.142f,.296f));
                shins[i]=Part(side+" leg",PrimitiveType.Capsule,clothMaterial,Vector3.one,transform);
                thighs[i]=Part(side+" thigh",PrimitiveType.Capsule,clothMaterial,Vector3.one,transform);
                arms[i]=Part(side+" sleeve",PrimitiveType.Capsule,clothMaterial,Vector3.one,transform);
            }
            knee=Sensor("Kneecap",SnowStampShape.Knee,new Vector2(.17f,.19f));
            palm=Sensor("Left palm",SnowStampShape.Palm,new Vector2(.118f,.18f));
            Part("Mitten",PrimitiveType.Sphere,bootMaterial,new Vector3(.105f,.073f,.15f),palm.transform).localPosition=Vector3.up*.034f;
            chest=Sensor("Shoulder and back",SnowStampShape.Body,new Vector2(.44f,.83f));
            blade=Sensor("Blade tip",SnowStampShape.Blade,new Vector2(.064f,.29f));
            trunk=Part("Winter coat",PrimitiveType.Capsule,clothMaterial,Vector3.one,transform);
            head=Part("Hood",PrimitiveType.Sphere,clothMaterial,new Vector3(.32f,.37f,.33f),transform);
            var face=Part("Face",PrimitiveType.Sphere,skinMaterial,new Vector3(.65f,.7f,.48f),head);
            face.localPosition=new Vector3(0,-.045f,.32f);
            belt=Part("Sash",PrimitiveType.Capsule,bootMaterial,Vector3.one,transform);
            staff=Part("Survey sword",PrimitiveType.Cube,bootMaterial,Vector3.one,transform);
            mantle=gameObject.AddComponent<TravellerMantle>();
            mantle.Build(clothMaterial,bootMaterial,skinMaterial);
            for(int i=0;i<2;i++) boots[i]=mantle.Boot(feet[i].transform,bootMaterial);
            head.GetComponent<MeshRenderer>().enabled=false;
            face.GetComponent<MeshRenderer>().enabled=false;
            var stone=GameObject.CreatePrimitive(PrimitiveType.Sphere); stone.name="Drop test stone";
            stone.transform.localScale=new Vector3(.42f,.38f,.46f);
            if(bootMaterial) stone.GetComponent<Renderer>().sharedMaterial=bootMaterial;
            drop=stone.AddComponent<Rigidbody>(); drop.mass=4; drop.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
            stone.AddComponent<SnowImpactBody>();
            stone.SetActive(false);
        }
        void OnEnable()
        {
            // Editor hot reload clears delegates. Reattach to the already live bone probes.
            foreach(var sensor in GetComponentsInChildren<SnowInteractionEmitter>(true))
            {
                sensor.Stamped-=OnStamp;
                sensor.Stamped+=OnStamp;
            }
            if(drop && drop.TryGetComponent<SnowImpactBody>(out var stone))
            {
                stone.OnStamped-=OnDropImpact;
                stone.OnStamped+=OnDropImpact;
            }
        }
        void OnDropImpact() => accepted[(int)SnowStampShape.Impact]++;
        void OnDestroy() { if(drop) Destroy(drop.gameObject); }
        SnowInteractionEmitter Sensor(string title,SnowStampShape shape,Vector2 size)
        {
            var socket=new GameObject(title).transform;
            socket.SetParent(transform,false);
            var sensor=socket.gameObject.AddComponent<SnowInteractionEmitter>();
            sensor.ignoreHierarchy=transform; sensor.automatic=false; sensor.shape=shape; sensor.size=size;
            sensor.trailSpacing=Mathf.Max(.035f,size.x*.46f);
            return sensor;
        }
        void OnStamp(SnowInteractionEmitter sensor)
        {
            accepted[(int)sensor.shape]++;
            if(sensor.shape==SnowStampShape.Foot && (action==BlizzardAction.Slide || action==BlizzardAction.Brake)) SlideCount++;
            var weather=WeatherManager.Active;
            if(!weather || (!air && !weather.TryGetComponent(out air))) return;
            Vector3 point=sensor.LastSnowSurface;
            Vector3 heading=velocity.sqrMagnitude>.1f ? velocity.normalized : transform.forward;
            if(sensor.shape==SnowStampShape.Foot)
            {
                int index=sensor==feet[0] ? 0 : 1;
                if(Time.time<nextFootSpray[index] && !landingEmission) return;
                nextFootSpray[index]=Time.time+.085f;
                var outward=transform.right*(index==0?-1f:1f);
                if(landingEmission) air.EmitPowder(point,Vector3.up,.58f,2.75f*outward+Vector3.down*.49f,.095f);
                else if(action==BlizzardAction.Brake) air.EmitPowder(point,Vector3.up,.66f,heading*2.7f+outward*.9f+Vector3.down*.3f,.085f);
                else if(action==BlizzardAction.Slide) air.EmitPowder(point,Vector3.up,.48f,outward*1.8f-heading*.7f+Vector3.down*.34f,.067f);
                else if(action==BlizzardAction.None && run && velocity.sqrMagnitude>2)
                    air.EmitPowder(point,Vector3.up,.46f,outward*.65f-heading*1.75f,.063f);
            }
            else if(sensor==chest && Time.time>=nextBodySpray)
            {
                nextBodySpray=Time.time+.18f;
                var outward=transform.right*(Mathf.Sin(elapsed*12f)>=0?1f:-1f);
                air.EmitPowder(point+outward*.14f,Vector3.up,.46f,outward*2.5f+heading*.75f+Vector3.down*.47f,.14f);
            }
        }
        static Transform Part(string title,PrimitiveType type, Material material, Vector3 scale, Transform parent)
        {
            var part=GameObject.CreatePrimitive(type);
            part.name=title; part.transform.SetParent(parent,false); part.transform.localScale=scale;
            var collision=part.GetComponent<Collider>(); collision.enabled=false; Destroy(collision);
            if (material) part.GetComponent<Renderer>().sharedMaterial=material;
            return part.transform;
        }
        public void Drive(Vector2 direction,bool run=false)
        {
            input=Vector2.ClampMagnitude(direction,1); this.run=run;
        }
        public void Act(BlizzardAction next)
        {
            if(next==BlizzardAction.Drop)
            {
                drop.gameObject.SetActive(true);
                drop.position=transform.TransformPoint(new Vector3(.7f,2.4f,.42f));
                drop.linearVelocity=Vector3.down*.5f; drop.angularVelocity=transform.right*2; drop.WakeUp();
                return;
            }
            if(next==BlizzardAction.Pulse || next==BlizzardAction.Slash || next==BlizzardAction.Melt)
            {
                var forward=transform.forward;
                var aim=transform.position+forward*1.1f;
                if(!SnowContacts.Ground(aim+Vector3.up,2,transform,~0,out var hit)) return;
                if(next==BlizzardAction.Slash)
                {
                    accepted[(int)SnowStampShape.Blade]+=SnowSpellInteraction.Sweep(hit.point,hit.point+forward*1.35f,.14f,1,~0,transform);
                    FoliageStrike?.Invoke(hit.point+Vector3.up*.12f,hit.point+forward*1.35f+Vector3.up*.12f,1.35f);
                }
                else if(SnowSpellInteraction.Impact(hit,2.2f,1,next==BlizzardAction.Melt))
                    accepted[(int)(next==BlizzardAction.Melt?SnowStampShape.Heat:SnowStampShape.Impact)]++;
                if(next==BlizzardAction.Pulse) SnowSpellInteraction.Gust(aim,4,forward*16,1.8f);
                return;
            }
            if(!grounded) return;
            if(next==BlizzardAction.Jump) { rise=4.8f; grounded=false; jumping=true; }
            slideDirection=velocity.sqrMagnitude>.12f?velocity.normalized:transform.forward;
            action=next; elapsed=0;
            actionLength=next==BlizzardAction.Brake?.44f:next==BlizzardAction.Jump?.9f:1.04f;
            knee.Release(); palm.Release(); chest.Release(); blade.Release();
        }
        void PollInput()
        {
            var k=Keyboard.current; if(k==null) return;
            Drive(new Vector2((k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0),
                              (k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0)),k.leftShiftKey.isPressed);
            if(k.qKey.isPressed || k.eKey.isPressed)
                transform.Rotate(0,((k.eKey.isPressed?1:0)-(k.qKey.isPressed?1:0))*115*Time.deltaTime,0);
            if(k.spaceKey.wasPressedThisFrame) Act(BlizzardAction.Jump);
            if(k.cKey.wasPressedThisFrame) Act(BlizzardAction.Slide);
            if(k.xKey.wasPressedThisFrame) Act(BlizzardAction.Brake);
            if(k.kKey.wasPressedThisFrame) Act(BlizzardAction.Kneel);
            if(k.hKey.wasPressedThisFrame) Act(BlizzardAction.Brace);
            if(k.rKey.wasPressedThisFrame) Act(BlizzardAction.Roll);
            if(k.fKey.wasPressedThisFrame) Act(BlizzardAction.Fall);
            if(k.jKey.wasPressedThisFrame) Act(BlizzardAction.Strike);
            if(k.oKey.wasPressedThisFrame) Act(BlizzardAction.Drop);
            if(k.uKey.wasPressedThisFrame) Act(BlizzardAction.Pulse);
            if(k.iKey.wasPressedThisFrame) Act(BlizzardAction.Slash);
            if(k.pKey.wasPressedThisFrame) Act(BlizzardAction.Melt);
        }
        void Update()
        {
            if(!ExternalControl) PollInput();
            float dt=Time.deltaTime;
            if(dt<=0) return;
            elapsed+=dt;
            float t=actionLength>0?Mathf.Clamp01(elapsed/actionLength):1;
            if(t>=1 && action!=BlizzardAction.Jump) action=BlizzardAction.None;
            Vector3 desired=transform.TransformDirection(new Vector3(input.x,0,input.y))*(run?3.9f:1.7f);
            switch(action)
            {
                case BlizzardAction.Brake: desired=slideDirection*Mathf.Lerp(2.4f,0,t); break;
                case BlizzardAction.Slide: desired=slideDirection*Mathf.Lerp(3.2f,.25f,t); break;
                case BlizzardAction.Roll: desired=slideDirection*1.45f; break;
                case BlizzardAction.None: case BlizzardAction.Jump: break;
                default: desired=Vector3.zero; break;
            }
            velocity=Vector3.MoveTowards(velocity,desired,dt*16);
            if(grounded && rise<0) rise=-2.2f;
            rise=Mathf.Max(-24,rise-13*dt);
            Vector3 before=transform.position;
            var flags=controller.Move((velocity+Vector3.up*rise)*dt);
            grounded=(flags&CollisionFlags.Below)!=0;
            if((flags&CollisionFlags.Above)!=0) rise=Mathf.Min(0,rise);
            bool landed=grounded && jumping;
            if(landed) { jumping=false; action=BlizzardAction.None; }
            var localTravel=transform.InverseTransformVector(transform.position-before);
            float planar=new Vector2(localTravel.x,localTravel.z).magnitude;
            phase+=planar*(run?5.15f:7.7f);
            Pose(t,landed,desired);
        }
        // The procedural test rig animates sole sockets at the physical support plus remaining loose snow.
        // Gameplay Animator bindings sample the actual bone/socket locations through SnowFootprintRig instead.
        Vector3 Support(Vector3 local,float lift)
        {
            var p=transform.TransformPoint(local);
            if(!grounded) return p+Vector3.up*(lift+.07f);
            var origin=new Vector3(p.x,transform.position.y+.32f,p.z);
            if(SnowContacts.Ground(origin,.7f,transform,~0,out var hit))
            {
                var receiver=SnowReceiver.For(hit.collider);
                float depth=0;
                if(receiver) receiver.TryDepth(hit.point,hit.normal,out depth);
                p.y=hit.point.y+Mathf.Max(0,depth)*.24f/Mathf.Max(.3f,hit.normal.y)+lift;
            }
            return p;
        }
        static void Link(Transform part,Vector3 a,Vector3 b,float diameter,bool cube=false)
        {
            var delta=b-a;
            part.position=(a+b)*.5f;
            if(delta.sqrMagnitude>.00001f) part.rotation=Quaternion.FromToRotation(Vector3.up,delta);
            part.localScale=new Vector3(diameter,Mathf.Max(.008f,delta.magnitude)*(cube?1:.5f),cube?diameter*.25f:diameter);
        }
        void Pose(float t,bool landed,Vector3 travel)
        {
            bool glide=action==BlizzardAction.Slide || action==BlizzardAction.Brake;
            bool bodyOnSnow=action==BlizzardAction.Fall || action==BlizzardAction.Roll;
            float dip=action==BlizzardAction.None || action==BlizzardAction.Jump?0:Mathf.Clamp01(Mathf.Min(t*5,(1-t)*5));
            bool low=bodyOnSnow || action==BlizzardAction.Kneel || action==BlizzardAction.Brace;
            float pelvis= .83f-(low?.64f:.25f)*dip;
            Vector3 hip=transform.TransformPoint(new Vector3(0,pelvis,0));
            Vector3 shoulder=transform.TransformPoint(new Vector3(0,pelvis+.53f-(bodyOnSnow?.48f:0)*dip,(bodyOnSnow?.52f:.11f)*dip));
            var weather=WeatherManager.Active;
            if(weather)
            {
                var gust=Vector3.ProjectOnPlane(weather.WindAt(shoulder),Vector3.up);
                shoulder+=(Vector3.ClampMagnitude(-gust*.0065f,.14f)+Vector3.ClampMagnitude(velocity*.019f,.07f))*(1-dip);
            }
            Link(trunk,hip-transform.up*.14f,shoulder,.42f);
            Link(belt,hip+transform.up*.06f,hip+transform.up*.16f,.405f);
            head.position=shoulder+Vector3.up*.18f; head.rotation=transform.rotation;
            bool anyLand=false;
            landingEmission=landed;
            if(mantle) mantle.Follow(hip,shoulder,transform,phase,velocity.magnitude,bodyOnSnow?dip:0,run);
            for(int i=0;i<2;i++)
            {
                float side=i==0?-1:1;
                float stride=phase+i*Mathf.PI;
                float moving=glide || low?0:Mathf.Clamp01(velocity.magnitude/.7f);
                Vector3 localMotion=transform.InverseTransformDirection(travel.normalized);
                var local=new Vector3(side*.145f,0,glide?side*.12f:0)+localMotion*(Mathf.Sin(stride)*.26f*moving);
                float lift=Mathf.Max(0,Mathf.Cos(stride))*(run?.17f:.125f)*moving;
                if(landed) lift=0;
                var sensor=feet[i];
                sensor.size=new Vector2(.142f,.296f)*(landed?1.27f:1f);
                var footPos=Support(local,lift);
                bool stance=grounded && moving>.03f && Mathf.Cos(stride)<=0 && !glide && !landed;
                if(stance && planted[i] && (footPos-plantedAt[i]).sqrMagnitude<.95f*.95f)
                    footPos=plantedAt[i];
                else plantedAt[i]=footPos;
                planted[i]=stance;
                sensor.transform.SetPositionAndRotation(footPos,transform.rotation*Quaternion.Euler(0,side*6,0));
                if(grounded)
                {
                    if(lift>.06f) sensor.Release();
                    else
                    {
                        // The action-specific jet already originates at this contact.
                        // Preserve the skin of snow disturbed by ordinary walking.
                        float powderScale=landed || glide?0:bodyOnSnow?.12f:run?.32f:1f;
                        anyLand |= sensor.Sample(landed,landed?1:glide?.9f:run?.94f:.75f,powderScale);
                    }
                }
                else sensor.Release();
                // The socket measures contact against the collider; the visible sole stands on the newly compacted bed.
                Vector3 sole=footPos;
                if(grounded && SnowContacts.Ground(footPos+Vector3.up*.32f,.85f,transform,~0,out var support))
                {
                    var receiver=SnowReceiver.For(support.collider);
                    if(receiver && receiver.TryDepth(support.point,support.normal,out float depth))
                        sole=support.point+Vector3.up*(Mathf.Max(0,depth-.009f)/Mathf.Max(.35f,support.normal.y)+lift);
                }
                float pitch=lift>.012f ? Mathf.Sin(stride)*moving*8f : 0f;
                boots[i].SetPositionAndRotation(sole,sensor.transform.rotation*Quaternion.Euler(pitch,0,0));
                var thighRoot=hip+transform.right*(side*.12f);
                var ankle=sole+Vector3.up*.105f;
                var legKnee=(thighRoot+ankle)*.5f+transform.forward*(.085f+dip*.12f);
                if(action==BlizzardAction.Kneel && i==0)
                    legKnee=Support(new Vector3(-.14f,0,.24f),Mathf.Lerp(.54f,0,dip)) + Vector3.up*.065f;
                Link(shins[i],legKnee,ankle,.143f);
                Link(thighs[i],thighRoot,legKnee,.181f);
            }
            if(landed && anyLand) LandingCount++;
            var kneePos=action==BlizzardAction.Kneel
                ? Support(new Vector3(-.14f,0,.24f),Mathf.Lerp(.54f,0,dip)) : hip;
            var palmPos=action==BlizzardAction.Brace
                ? Support(new Vector3(-.29f,0,.5f),Mathf.Lerp(.89f,0,dip)) : hip-transform.right*.29f+transform.forward*.09f;
            var chestPos=bodyOnSnow
                ? Support(new Vector3(0,0,.31f),Mathf.Lerp(1f,0,dip)) : shoulder;
            var rightHand=hip+transform.right*.29f+transform.forward*.1f;
            var tipPos=transform.TransformPoint(new Vector3(.39f,.39f,.66f));
            if(action==BlizzardAction.Strike) SwordStroke(t,ref rightHand,ref tipPos);
            BodyContact(knee,kneePos,action==BlizzardAction.Kneel);
            BodyContact(palm,palmPos,action==BlizzardAction.Brace);
            BodyContact(chest,chestPos,bodyOnSnow);
            BodyContact(blade,tipPos,action==BlizzardAction.Strike);
            var leftHand=action==BlizzardAction.Brace?palmPos:hip-transform.right*.29f+transform.forward*.09f;
            Link(arms[0],shoulder-transform.right*.19f,leftHand,.13f);
            Link(arms[1],shoulder+transform.right*.19f,rightHand,.13f);
            Link(staff,rightHand,tipPos,.065f,true);
            if(action==BlizzardAction.Strike && t>=.24f && t<.76f)
                FoliageStrike?.Invoke(rightHand,tipPos,1f);
        }
        void SwordStroke(float t,ref Vector3 hand,ref Vector3 tip)
        {
            var restHand=hand; var restTip=tip;
            var windupHand=transform.TransformPoint(new Vector3(.28f,1.20f,.09f));
            var windup=transform.TransformDirection(new Vector3(.85f,.55f,-.12f).normalized);
            var cutHand=transform.TransformPoint(new Vector3(.04f,1.18f,.29f));
            var cut=transform.TransformDirection(new Vector3(-.11f,.065f,1f).normalized);
            var lowHand=transform.TransformPoint(new Vector3(-.075f,.77f,.25f));
            var floor=Support(new Vector3(-.22f,0,Mathf.Lerp(.89f,.65f,Mathf.InverseLerp(.71f,.86f,t))),0);
            if(t<.24f)
            {
                float u=Mathf.SmoothStep(0,1,t/.24f);
                hand=Vector3.Lerp(restHand,windupHand,u);
                tip=hand+Vector3.Slerp((restTip-restHand).normalized,windup,u)*Mathf.Lerp((restTip-restHand).magnitude,.98f,u);
            }
            else if(t<.46f)
            {
                float u=Mathf.SmoothStep(0,1,(t-.24f)/.22f);
                hand=Vector3.Lerp(windupHand,cutHand,u); tip=hand+Vector3.Slerp(windup,cut,u)*.98f;
            }
            else if(t<.86f)
            {
                float u=Mathf.SmoothStep(0,1,Mathf.Clamp01((t-.46f)/.25f));
                hand=Vector3.Lerp(cutHand,lowHand,u);
                var delta=floor-lowHand;
                tip=hand+Vector3.Slerp(cut,delta.normalized,u)*Mathf.Lerp(.98f,delta.magnitude,u);
            }
            else
            {
                float u=Mathf.SmoothStep(0,1,(t-.86f)/.14f);
                hand=Vector3.Lerp(lowHand,restHand,u);tip=Vector3.Lerp(floor,restTip,u);
            }
        }
        void BodyContact(SnowInteractionEmitter emitter,Vector3 position,bool active)
        {
            emitter.transform.SetPositionAndRotation(position,transform.rotation);
            if(active && grounded) emitter.Sample(false,-1,emitter==chest?0:1); else emitter.Release();
        }
    }
}
