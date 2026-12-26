using UnityEngine;

namespace TianJian.BlizzardV02
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class SnowImpactBody : MonoBehaviour
    {
        public Vector2 contactSize = new Vector2(.4f,.42f);
        public float minimumSpeed = .55f;
        public int Accepted { get; private set; }
        public System.Action OnStamped;
        void OnCollisionEnter(Collision collision)
        {
            float speed = collision.relativeVelocity.magnitude;
            if (speed < minimumSpeed) return;
            for (int i=0;i<collision.contactCount;i++)
            {
                var hit=collision.GetContact(i);
                if (hit.normal.y<.2f) continue;
                var receiver=SnowReceiver.For(hit.otherCollider);
                if (!receiver || !receiver.TryDepth(hit.point,hit.normal,out var depth) || depth<.002f) continue;
                float pressure=Mathf.Clamp01(.22f+speed*.13f);
                if (SnowContacts.Apply(receiver,hit.point,hit.normal,transform.forward,contactSize,pressure,SnowStampShape.Impact,pressure))
                {
                    Accepted++; OnStamped?.Invoke(); break;
                }
            }
        }
    }
}
