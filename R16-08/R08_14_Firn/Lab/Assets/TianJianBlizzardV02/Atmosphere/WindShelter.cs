using System.Collections.Generic;
using UnityEngine;

namespace TianJian.BlizzardV02
{
    [DisallowMultipleComponent]
    public sealed class WindShelter : MonoBehaviour
    {
        public Vector3 size = new Vector3(5, 3, 5);
        public Vector3 center;
        [Range(0, 1)] public float transmission = 0.04f;
        [Tooltip("Downwind wake length in world metres. Use zero for an open canopy.")]
        [Min(0)] public float wakeLength = 3.5f;
        internal static readonly List<WindShelter> Active = new List<WindShelter>();

        void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
        void OnDisable() { Active.Remove(this); }

        internal float Sample(Vector3 world)
        {
            Vector3 p = transform.InverseTransformPoint(world) - center;
            Vector3 edge = size * 0.5f - new Vector3(Mathf.Abs(p.x), Mathf.Abs(p.y), Mathf.Abs(p.z));
            float inside = Mathf.Min(Mathf.Min(edge.x, edge.z)*5f, edge.y*30f);
            return Mathf.Lerp(1f, transmission, Mathf.Clamp01(inside));
        }

        internal float SampleWake(Vector3 world, Vector3 velocity)
        {
            if (wakeLength <= .01f || velocity.sqrMagnitude < .01f) return 1f;
            Vector3 local = transform.InverseTransformPoint(world) - center;
            Vector3 half = size*.5f;
            if (Mathf.Abs(local.y) >= half.y || Mathf.Abs(local.x)<=half.x && Mathf.Abs(local.z)<=half.z) return 1f;
            // Reverse ray through the local box in world-metre parameterization.
            Vector3 dir = transform.InverseTransformVector(-velocity.normalized);
            float enter=0f, exit=wakeLength;
            if (!Slab(local.x,dir.x,half.x,ref enter,ref exit) || !Slab(local.z,dir.z,half.z,ref enter,ref exit)) return 1f;
            float wake = Mathf.Clamp01(1f - enter/wakeLength) * Mathf.Clamp01((exit-enter)*1.5f);
            return 1f -.52f*wake;
        }

        static bool Slab(float p,float d,float extent,ref float enter,ref float exit)
        {
            if(Mathf.Abs(d) < .0001f) return Mathf.Abs(p) <= extent;
            float a=(-extent-p)/d, b=(extent-p)/d;
            enter=Mathf.Max(enter,Mathf.Min(a,b));
            exit=Mathf.Min(exit,Mathf.Max(a,b));
            return enter<=exit;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(.3f, .8f, 1f, .8f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(center, size);
        }
    }
}
