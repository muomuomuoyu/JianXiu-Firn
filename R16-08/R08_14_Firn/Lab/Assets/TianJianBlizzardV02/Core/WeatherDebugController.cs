using UnityEngine;
using UnityEngine.InputSystem;

namespace TianJian.BlizzardV02
{
    public sealed class WeatherDebugController : MonoBehaviour
    {
        public bool visible;
        WeatherManager manager;
        StormLightning storm;
        SnowSurfaceSystem surface;
        Vector2 scroll;
        void Awake()
        {
            manager = GetComponent<WeatherManager>();
            storm = GetComponent<StormLightning>();
            surface = GetComponent<SnowSurfaceSystem>();
        }
        void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) visible = !visible;
        }
        static float Slider(string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110));
            float result = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.Label(result.ToString("0.##"), GUILayout.Width(40));
            GUILayout.EndHorizontal();
            return result;
        }
        void OnGUI()
        {
            if (!visible || !manager || !manager.Profile) return;
            GUILayout.BeginArea(new Rect(12, 12, 355, Mathf.Min(700, Screen.height - 24)), GUI.skin.box);
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label("TIAN JIAN    /    BLIZZARD FIELD LAB    [F1]");
            GUILayout.BeginHorizontal();
            if (manager.presets != null)
                foreach (var p in manager.presets)
                    if (p && GUILayout.Button(p.name)) manager.ApplyPreset(p);
            GUILayout.EndHorizontal();
            manager.quality = GUILayout.Toolbar(manager.Quality, QualityNames);
            var profile = manager.Profile;
            profile.intensity = Slider("Weather", profile.intensity, 0, 1);
            profile.snowfall = Slider("Snowfall", profile.snowfall, 0, 1);
            profile.windSpeed = Slider("Wind m/s", profile.windSpeed, 0, 40);
            profile.windYaw = Slider("Bearing deg", profile.windYaw, -180, 180);
            profile.gustFrequency = Slider("Gust Hz", profile.gustFrequency, .01f, 1);
            profile.visibility = Slider("Visibility m", profile.visibility, 5, 400);
            profile.lightningInterval = Slider("Strike interval s", profile.lightningInterval, 0, 120);
            profile.flashStrength = Slider("Flash strength", profile.flashStrength, 0, 2);
            profile.comfortMode = GUILayout.Toggle(profile.comfortMode, "Reduced flash");
            profile.thunderVolume = Slider("Thunder gain", profile.thunderVolume, 0, 1);
            var cover = Slider("Snow cover", profile.coverage, 0, 1);
            if (!Mathf.Approximately(cover, profile.coverage)) { profile.coverage = cover; manager.SetAccumulation(cover); }
            profile.thickness = Slider("Snow depth m", profile.thickness, 0, .35f);
            profile.footprintDepth = Slider("Print depth m", profile.footprintDepth, 0, .2f);
            profile.recoverySeconds = Slider("Recovery s", profile.recoverySeconds, .5f, 360);
            profile.interactionRange = Slider("Active radius m", profile.interactionRange, 2, 60);
            if (surface)
            {
                surface.pauseRecovery = GUILayout.Toggle(surface.pauseRecovery, "Pause recovery");
                if (surface.DebugTexture) GUILayout.Label(surface.DebugTexture, GUILayout.Width(110), GUILayout.Height(110));
                if (GUILayout.Button("Clear tracks")) surface.ClearState();
            }
            if (GUILayout.Button("Trigger lightning") && storm) storm.Trigger();
            if (GUILayout.Button("Reset preset")) manager.ApplyPreset(manager.preset, true);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        static readonly string[] QualityNames = { "Low", "Medium", "High" };
    }
}
