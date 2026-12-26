using UnityEngine;

namespace TianJian.SnowLabV3
{
    // Optional animation-event adapter. Assigned bones, receivers and garment simulation stay owned by the character.
    public sealed class CharacterSnowBinding : MonoBehaviour
    {
        public Animator animator;
        public Transform leftSole,rightSole,bladeRoot,bladeTip;
        public SnowPatch[] receivers;
        public BranchSpecimen[] nearbyBranches;
        public StormSpecimen storm;
        public Vector3 localFootToSole;
        void Awake(){
            if(!animator)animator=GetComponentInParent<Animator>();
            if(!animator||!animator.isHuman)return;
            if(!leftSole)leftSole=animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            if(!rightSole)rightSole=animator.GetBoneTransform(HumanBodyBones.RightFoot);
        }
        SnowPatch Support(Vector3 point){
            SnowPatch nearest=null;float error=.081f;
            if(receivers!=null)foreach(var patch in receivers){
                if(!patch||!patch.isActiveAndEnabled||!patch.Contains(point))continue;
                float gap=Mathf.Abs(patch.Height(point)-point.y);
                if(gap<error){nearest=patch;error=gap;}
            }
            return nearest;
        }
        public bool Step(Transform socket,bool left,float pressure,float skid){
            if(!socket)return false;
            var contact=socket.TransformPoint(localFootToSole);var surface=Support(contact);
            if(!surface)return false;int before=surface.Writes;
            surface.Stamp(contact,transform.forward,left,pressure,skid);return surface.Writes>before;
        }
        public void LeftFootContact(float pressure)=>Step(leftSole,true,pressure,0);
        public void RightFootContact(float pressure)=>Step(rightSole,false,pressure,0);
        public void WeaponContact(float strength){
            if(!bladeRoot||!bladeTip)return;
            if(nearbyBranches!=null)foreach(var tree in nearbyBranches)if(tree)tree.Blade(bladeRoot.position,bladeTip.position,strength);
            var patch=Support(bladeTip.position);if(patch)patch.BodyStamp(bladeTip.position,bladeTip.position-bladeRoot.position,strength,true);
        }
        public void Brush(Vector3 from,Vector3 to,float pressure){
            if(nearbyBranches!=null)foreach(var tree in nearbyBranches)if(tree)tree.Body(from,to,pressure);
        }
        public Vector3 ClothWind(Vector3 worldPosition)=>storm?storm.WindAt(worldPosition):Vector3.zero;
        public void StoryDischarge(){if(storm)storm.Flash(true);}
    }
}
