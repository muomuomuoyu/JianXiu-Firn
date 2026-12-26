using UnityEngine;

namespace TianJian.BlizzardV02
{
    // Attach to the Animator object so clip events can reach SnowLeftFoot and SnowRightFoot.
    public sealed class SnowFootprintRig : MonoBehaviour
    {
        public Animator animator;
        public Transform leftAnkle, rightAnkle, leftToe, rightToe;
        public Vector3 leftSoleOffset = new Vector3(0,-.07f,.06f);
        public Vector3 rightSoleOffset = new Vector3(0,-.07f,.06f);
        public Vector2 leftSize = new Vector2(.126f,.275f), rightSize = new Vector2(.126f,.275f);
        public Vector3 leftForward = Vector3.forward, rightForward = Vector3.forward;
        public bool animationEventsOnly;
        SnowInteractionEmitter left, right;

        void Start()
        {
            if (!animator) animator=GetComponentInChildren<Animator>();
            if (animator && animator.isHuman)
            {
                if (!leftAnkle) leftAnkle=animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                if (!rightAnkle) rightAnkle=animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (!leftToe) leftToe=animator.GetBoneTransform(HumanBodyBones.LeftToes);
                if (!rightToe) rightToe=animator.GetBoneTransform(HumanBodyBones.RightToes);
            }
            left=Bind(leftAnkle,leftToe,leftSize,leftSoleOffset,leftForward);
            right=Bind(rightAnkle,rightToe,rightSize,rightSoleOffset,rightForward);
        }
        SnowInteractionEmitter Bind(Transform bone,Transform toe,Vector2 size,Vector3 offset,Vector3 forward)
        {
            if (!bone) return null;
            var socket=new GameObject("Snow sole contact").transform;
            socket.SetParent(bone,false);
            var emitter=socket.gameObject.AddComponent<SnowInteractionEmitter>();
            emitter.size=size; emitter.localSole=offset; emitter.toe=toe; emitter.localForward=forward;
            emitter.ignoreHierarchy=transform; emitter.automatic=!animationEventsOnly;
            return emitter;
        }
        void OnEnable() { if (left) left.enabled=true; if (right) right.enabled=true; }
        void OnDisable() { if (left) left.enabled=false; if (right) right.enabled=false; }
        void OnDestroy() { if (left) Destroy(left.gameObject); if (right) Destroy(right.gameObject); }
        public void SnowLeftFoot(float pressure) { if(left) left.AnimationContact(pressure); }
        public void SnowRightFoot(float pressure) { if(right) right.AnimationContact(pressure); }
    }
}
