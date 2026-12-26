using UnityEngine;
using UnityEngine.InputSystem;

namespace TianJian.Blizzard
{
    public enum BlizzardAction { None, Jump, Slide, Kneel, Brace, Roll, Fall, Strike, Brake, Drop, Pulse, Slash, Melt }

    [RequireComponent(typeof(CharacterController))]
    public sealed class BlizzardTestWalker : MonoBehaviour
    {
        public Material clothMaterial, bootMaterial, skinMaterial, powderMaterial;
        public bool ExternalControl { get; set; }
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
        SnowInteractionEmitter knee, palm, chest, blade;
        Transform trunk, head, belt, staff;
        CharacterController controller;
        Rigidbody drop;
        Vector2 input;
        bool run, grounded, jumping;
        Vector3 velocity, slideDirection;
        float rise, phase, elapsed, actionLength;
        BlizzardAction action;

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
                var shoe=Part(side+" boot",PrimitiveType.Cube,bootMaterial,new Vector3(.144f,.12f,.29f),feet[i].transform);
                shoe.localPosition=new Vector3(0,.06f,0);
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
                    accepted[(int)SnowStampShape.Blade]+=SnowSpellInteraction.Sweep(hit.point,hit.point+forward*1.35f,.14f,1,~0,transform);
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
            Link(trunk,hip-transform.up*.14f,shoulder,.42f);
            Link(belt,hip+transform.up*.06f,hip+transform.up*.16f,.405f);
            head.position=shoulder+Vector3.up*.18f; head.rotation=transform.rotation;
            bool anyLand=false;
            for(int i=0;i<2;i++)
            {
                float side=i==0?-1:1;
                float stride=phase+i*Mathf.PI;
                float moving=glide || low?0:Mathf.Clamp01(velocity.magnitude/.7f);
                Vector3 localMotion=transform.InverseTransformDirection(travel.normalized);
                var local=new Vector3(side*.145f,0,glide?side*.12f:0)+localMotion*(Mathf.Sin(stride)*.26f*moving);
                float lift=Mathf.Max(0,Mathf.Cos(stride))*(run?.25f:.19f)*moving;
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
                var thighRoot=hip+transform.right*(side*.12f);
                var ankle=footPos+Vector3.up*.09f;
                var legKnee=(thighRoot+ankle)*.5f+transform.forward*(.085f+dip*.12f);
                if(action==BlizzardAction.Kneel && i==0)
                    legKnee=Support(new Vector3(-.14f,0,.24f),Mathf.Lerp(.54f,0,dip)) + Vector3.up*.065f;
                Link(shins[i],legKnee,ankle,.143f);
                Link(thighs[i],thighRoot,legKnee,.181f);
                if(grounded)
                {
                    if(lift>.06f) sensor.Release();
                    else anyLand |= sensor.Sample(landed,landed?1:run?.8f:glide?.69f:.54f);
                }
                else sensor.Release();
            }
            if(landed && anyLand) LandingCount++;
            var kneePos=action==BlizzardAction.Kneel
                ? Support(new Vector3(-.14f,0,.24f),Mathf.Lerp(.54f,0,dip)) : hip;
            var palmPos=action==BlizzardAction.Brace
                ? Support(new Vector3(-.29f,0,.5f),Mathf.Lerp(.89f,0,dip)) : hip-transform.right*.29f+transform.forward*.09f;
            var chestPos=bodyOnSnow
                ? Support(new Vector3(0,0,.31f),Mathf.Lerp(1f,0,dip)) : shoulder;
            var tipPos=action==BlizzardAction.Strike
                ? Support(new Vector3(.43f,0,Mathf.Lerp(.68f,.27f,t)),Mathf.Lerp(.85f,0,dip))
                : transform.TransformPoint(new Vector3(.39f,.39f,.66f));
            BodyContact(knee,kneePos,action==BlizzardAction.Kneel);
            BodyContact(palm,palmPos,action==BlizzardAction.Brace);
            BodyContact(chest,chestPos,bodyOnSnow);
            BodyContact(blade,tipPos,action==BlizzardAction.Strike);
            var leftHand=action==BlizzardAction.Brace?palmPos:hip-transform.right*.29f+transform.forward*.09f;
            var rightHand=hip+transform.right*.29f+transform.forward*.1f;
            Link(arms[0],shoulder-transform.right*.19f,leftHand,.13f);
            Link(arms[1],shoulder+transform.right*.19f,rightHand,.13f);
            Link(staff,rightHand,tipPos,.065f,true);
        }
        void BodyContact(SnowInteractionEmitter emitter,Vector3 position,bool active)
        {
            emitter.transform.SetPositionAndRotation(position,transform.rotation);
            if(active && grounded) emitter.Sample(); else emitter.Release();
        }
    }
}
