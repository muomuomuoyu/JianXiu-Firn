using UnityEngine;

namespace TianJian.BlizzardV02
{
    public struct SnowContact
    {
        public SnowReceiver receiver;
        public RaycastHit hit;
        public float depth;
    }

    // Physics queries always resolve the nearest solid before checking whether it holds snow.
    public static class SnowContacts
    {
        static readonly RaycastHit[] hits = new RaycastHit[32];

        public static bool Ground(Vector3 origin, float distance, Transform ignore,
                                  LayerMask mask, out RaycastHit hit)
        {
            hit = default;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, distance, mask, QueryTriggerInteraction.Ignore);
            if (count == hits.Length) return false;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var test = hits[i];
                if (ignore && test.collider.transform.IsChildOf(ignore)) continue;
                if (test.distance >= closest) continue;
                closest = test.distance;
                hit = test;
            }
            return hit.collider && hit.normal.y > .18f;
        }

        public static bool Probe(Vector3 sole, Transform ignore, LayerMask mask,
                                 float tolerance, out SnowContact contact)
        {
            contact = default;
            var weather = WeatherManager.Active;
            if (!weather || !weather.Profile) return false;
            const float skin = .045f;
            if (!Ground(sole + Vector3.up * skin, skin + tolerance + weather.Profile.thickness * 1.8f,
                        ignore, mask, out var hit)) return false;
            var receiver = SnowReceiver.For(hit.collider);
            if (!receiver || !receiver.TryDepth(hit.point, hit.normal, out var depth) || depth < .002f) return false;
            if (Vector3.Dot(sole - hit.point, hit.normal) > depth + tolerance) return false;
            contact = new SnowContact { hit = hit, depth = depth, receiver = receiver };
            return true;
        }

        public static bool Apply(SnowReceiver receiver, Vector3 point, Vector3 normal, Vector3 direction,
                                 Vector2 size, float pressure, SnowStampShape shape, float powder)
        {
            var weather = WeatherManager.Active;
            if (!weather || !weather.TryGetComponent<SnowSurfaceSystem>(out var surface)) return false;
            direction = Vector3.ProjectOnPlane(direction, normal);
            if (direction.sqrMagnitude < .0001f) direction = Vector3.ProjectOnPlane(Vector3.forward, normal);
            if (!surface.Stamp(receiver, point, normal, direction.normalized, size, Mathf.Clamp01(pressure), shape)) return false;
            if (powder > .01f && weather.TryGetComponent<BlizzardAtmosphere>(out var snow))
            {
                receiver.TryDepth(point,normal,out float remaining);
                snow.EmitPowder(point + normal * (remaining+.012f), normal, Mathf.Clamp01(powder));
            }
            return true;
        }
    }

    [DefaultExecutionOrder(110)]
    public sealed class SnowInteractionEmitter : MonoBehaviour
    {
        public SnowStampShape shape = SnowStampShape.Foot;
        public Vector2 size = new Vector2(.134f, .29f);
        public Vector3 localSole, localForward = Vector3.forward;
        public Transform toe, ignoreHierarchy;
        public LayerMask layers = ~0;
        [Range(.01f,.1f)] public float contactTolerance = .025f;
        [Range(.02f,1f)] public float pressure = .62f;
        [Min(.01f)] public float trailSpacing = .065f;
        public bool automatic = true, continuous = true;
        public int Accepted { get; private set; }
        public Vector3 LastContact { get; private set; }
        public Vector3 LastSnowSurface { get; private set; }
        public bool InContact { get; private set; }
        public System.Action<SnowInteractionEmitter> Stamped;
        SnowReceiver previousSurface;
        Vector3 lastForward, lastSole;
        bool havePose;

        void OnDisable() => Release();
        public void Release() { InContact = false; havePose = false; previousSurface = null; }
        void LateUpdate() { if (automatic) Sample(); }
        public void AnimationContact(float normalizedPressure) => Sample(true, normalizedPressure);

        public bool Sample(bool force = false, float pressureOverride = -1)
            => Sample(force,pressureOverride,1);

        internal bool Sample(bool force,float pressureOverride,float powderScale)
        {
            Vector3 sole = transform.TransformPoint(localSole);
            Vector3 forward = toe ? toe.position - transform.position : transform.TransformDirection(localForward);
            forward = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            float speed = havePose ? Mathf.Min(12, (sole - lastSole).magnitude / Mathf.Max(.006f,Time.deltaTime)) : 0;
            havePose = true;
            lastSole = sole;
            SnowContact contact;
            bool found = SnowContacts.Probe(sole,ignoreHierarchy,layers,contactTolerance,out contact);
            Vector2 stampSize = size;
            if (!found && shape == SnowStampShape.Foot)
            {
                // A tilted foot can first touch through its heel or ball. Sample those physical locations.
                Vector3 axis = toe ? (toe.position-transform.position).normalized : transform.TransformDirection(localForward).normalized;
                found = SnowContacts.Probe(sole-axis*size.y*.32f,ignoreHierarchy,layers,contactTolerance,out contact) ||
                        SnowContacts.Probe(sole+axis*size.y*.32f,ignoreHierarchy,layers,contactTolerance,out contact);
                stampSize.y *= .55f;
            }
            if (!found) { InContact=false; previousSurface=null; return false; }
            bool same = InContact && previousSurface == contact.receiver;
            InContact = true; previousSurface = contact.receiver;
            var point = contact.hit.point;
            float distance = Vector3.Distance(LastContact,point);
            if (same && !force && (!continuous || (distance < trailSpacing && Vector3.Dot(lastForward,forward)>.91f))) return false;
            float strength = pressureOverride >= 0 ? pressureOverride : Mathf.Min(1, pressure + speed*.025f);
            // Re-test intermediate samples against the same physical receiver; never bridge over gaps or steps.
            if (same && continuous && distance > trailSpacing*1.5f && distance < .9f)
            {
                int segments = Mathf.Min(16, Mathf.CeilToInt(distance / Mathf.Max(.015f,trailSpacing)));
                for(int i=1;i<segments;i++)
                {
                    Vector3 between = Vector3.Lerp(LastContact,point,(float)i/segments);
                    if (SnowContacts.Probe(between,ignoreHierarchy,layers,contactTolerance,out var mid) && mid.receiver == contact.receiver)
                        SnowContacts.Apply(mid.receiver,mid.hit.point,mid.hit.normal,forward,stampSize,strength,shape,0);
                }
            }
            float spray=Mathf.Clamp01(strength*(same?.18f:.52f)+speed*.065f)*powderScale;
            bool accepted = SnowContacts.Apply(contact.receiver,point,contact.hit.normal,forward,stampSize,strength,shape,spray);
            if (accepted)
            {
                Accepted++; LastContact = point; lastForward = forward;
                if(Stamped!=null)
                {
                    contact.receiver.TryDepth(point,contact.hit.normal,out float bed);
                    LastSnowSurface=point+contact.hit.normal*bed;
                    Stamped.Invoke(this);
                }
            }
            else InContact=false;
            return accepted;
        }
    }
}
