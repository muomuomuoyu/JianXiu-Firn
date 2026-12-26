using UnityEngine;

namespace TianJian.BlizzardV02
{
    public sealed class BlizzardVegetation : MonoBehaviour
    {
        [Range(0, 2)] public float flexibility = .55f;
        Quaternion rest;
        void OnEnable() { rest = transform.localRotation; }
        void OnDisable() { transform.localRotation = rest; }
        void LateUpdate()
        {
            var weather = WeatherManager.Active;
            if (!weather) return;
            Vector3 wind = weather.WindAt(transform.position);
            Vector3 localWind = transform.parent ? transform.parent.InverseTransformDirection(wind) : wind;
            Quaternion tilt = Quaternion.Euler(localWind.z * flexibility, 0, -localWind.x * flexibility);
            transform.localRotation = Quaternion.Slerp(transform.localRotation, tilt * rest, 1f - Mathf.Exp(-3f * Time.deltaTime));
        }
    }
}
