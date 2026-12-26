using UnityEngine;

namespace TianJian.BlizzardV02
{
    [DefaultExecutionOrder(-800)]
    [DisallowMultipleComponent]
    public sealed class WeatherManager : MonoBehaviour
    {
        public static WeatherManager Active { get; private set; }
        public WeatherProfile preset;
        public WeatherProfile[] presets;
        public Transform focus;
        [Range(0, 2)] public int quality = 1;
        [Tooltip("Start with snow already settled when the scene opens.")]
        [Range(0, 1)] public float initialFraction = 1;
        public WeatherProfile Profile { get; private set; }
        public float Accumulation { get; private set; }
        public Transform Focus => focus ? focus : transform;
        public int Quality => Mathf.Clamp(quality, 0, 2);
        WindField wind;

        void OnEnable()
        {
            if (Active && Active != this)
            {
                Debug.LogWarning("A second weather manager was disabled in this scene.", this);
                enabled = false;
                return;
            }
            Active = this;
            wind = GetComponent<WindField>();
            ApplyPreset(preset, true);
            if (!focus && Camera.main) focus = Camera.main.transform;
        }

        public void ApplyPreset(WeatherProfile source, bool resetSnow = false)
        {
            if (Profile) Destroy(Profile);
            preset = source;
            Profile = source ? Instantiate(source) : ScriptableObject.CreateInstance<WeatherProfile>();
            Profile.hideFlags = HideFlags.DontSave;
            if (resetSnow) Accumulation = Profile.coverage * initialFraction;
        }

        public void SetAccumulation(float amount) => Accumulation = Mathf.Clamp01(amount);
        public Vector3 WindAt(Vector3 position) => wind ? wind.Sample(position) : Vector3.zero;
        public float ExposureAt(Vector3 position) => wind ? wind.Exposure(position) : 1f;

        void Update()
        {
            float rate = Profile.snowfall * Profile.intensity / Mathf.Max(1f, Profile.accumulationSeconds);
            Accumulation = Mathf.MoveTowards(Accumulation, Profile.coverage, Time.deltaTime * rate);
        }
        void OnDisable()
        {
            if (Active == this) Active = null;
            if (Profile) Destroy(Profile);
            Profile = null;
        }
    }
}
