using UnityEngine;

namespace TianJian.BlizzardV02
{
    [DisallowMultipleComponent]
    public sealed class WindField : MonoBehaviour
    {
        struct Gust { public Vector3 center, velocity; public float radius, end, duration; }
        readonly Gust[] localGusts = new Gust[16];
        int nextSlot;
        WeatherManager manager;
        void Awake() { manager = GetComponent<WeatherManager>(); }

        public float Exposure(Vector3 world)
        {
            float result = 1f;
            foreach (var shelter in WindShelter.Active)
                result = Mathf.Min(result, shelter.Sample(world));
            return result;
        }

        public Vector3 Sample(Vector3 world)
        {
            if (!manager) manager = GetComponent<WeatherManager>();
            var profile = manager ? manager.Profile : null;
            if (!profile) return Vector3.zero;
            float t = Time.time;
            float direction = profile.windYaw + (Mathf.PerlinNoise(t * .038f + 19, .23f) - .5f) * 38f;
            float gust = Mathf.PerlinNoise(world.z * .021f + t * profile.gustFrequency, world.x * .015f + 9.1f);
            float angle = (direction + (gust - .5f) * 20f) * Mathf.Deg2Rad;
            Vector3 velocity = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) *
                (profile.windSpeed * profile.intensity * Mathf.Lerp(.55f, 1.65f, gust));
            for (int i = 0; i < localGusts.Length; i++)
            {
                var g = localGusts[i];
                if (g.end <= t) continue;
                float attenuation = Mathf.Clamp01(1f - (world - g.center).magnitude / g.radius);
                velocity += g.velocity * (attenuation * Mathf.Clamp01((g.end - t) / g.duration));
            }
            float transmission=1f;
            foreach(var shelter in WindShelter.Active)
                transmission=Mathf.Min(transmission,Mathf.Min(shelter.Sample(world),shelter.SampleWake(world,velocity)));
            return velocity * transmission;
        }

        public void AddGust(Vector3 center, float radius, Vector3 velocity, float seconds)
        {
            if (radius <= 0f || seconds <= 0f) return;
            localGusts[nextSlot] = new Gust { center = center, velocity = velocity, radius = radius,
                duration = seconds, end = Time.time + seconds };
            nextSlot = (nextSlot + 1) % localGusts.Length;
        }
    }
}
