using UnityEngine;
using UnityEngine.InputSystem;

namespace TianJian.BlizzardV02
{
    [DefaultExecutionOrder(180)]
    public sealed class BlizzardOrbitCamera : MonoBehaviour
    {
        public Transform target;
        [Range(1.2f,14)] public float distance = 5.2f;
        public float yaw = 16, pitch = 14;
        public bool close;
        void LateUpdate()
        {
            if(!target) return;
            var keys=Keyboard.current;
            if(keys!=null && keys.f5Key.wasPressedThisFrame) close=!close;
            var mouse=Mouse.current;
            if(mouse!=null)
            {
                if(mouse.rightButton.isPressed)
                {
                    var delta=mouse.delta.ReadValue();
                    yaw+=delta.x*.17f; pitch=Mathf.Clamp(pitch-delta.y*.15f,3,78);
                }
                distance=Mathf.Clamp(distance-mouse.scroll.ReadValue().y*.003f,1.2f,14f);
            }
            var aim=target.position+Vector3.up*(close?.14f:1.04f);
            if(close) aim-=target.forward*.8f;
            var rot=Quaternion.Euler(close?Mathf.Max(26,pitch):pitch,yaw,0);
            var direction=rot*Vector3.back;
            float boom=close?1.8f:distance;
            if(Physics.Raycast(aim,direction,out var obstacle,boom,~0,QueryTriggerInteraction.Ignore) &&
               !obstacle.transform.IsChildOf(target)) boom=Mathf.Max(.3f,obstacle.distance-.12f);
            transform.SetPositionAndRotation(aim+direction*boom,rot);
        }
    }
}
