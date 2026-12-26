using UnityEngine;

namespace TianJian.BlizzardV02
{
    [CreateAssetMenu(menuName = "Tian Jian/V0.2 Weather Profile")]
    public sealed class WeatherProfile : ScriptableObject
    {
        [Range(0, 1)] public float intensity = 1, snowfall = .9f, coverage = .85f;
        [Min(0)] public float windSpeed = 14;
        [Range(-180, 180)] public float windYaw = 65;
        [Tooltip("Gust frequency in Hz")] [Range(.01f, 1)] public float gustFrequency = .12f;
        [Min(3)] public float visibility = 72;
        [Tooltip("Average seconds between lightning events. Zero disables automatic strikes.")]
        [Min(0)] public float lightningInterval = 26;
        [Range(0, 2)] public float flashStrength = .8f;
        public bool comfortMode = true;
        [Range(0, 1)] public float thunderVolume = .65f;
        public AudioClip[] nearThunder, farThunder;
        public AudioClip windLoop;
        [Tooltip("Maximum loose snow depth in metres")] [Range(0, .35f)] public float thickness = .105f;
        [Tooltip("Maximum sole depression in metres")] [Range(0, .2f)] public float footprintDepth = .067f;
        [Min(.5f)] public float recoverySeconds = 120;
        [Min(2)] public float interactionRange = 24;
        [Tooltip("Seconds to reach full cover during heavy snowfall")] [Min(1)] public float accumulationSeconds = 65;
    }
}
