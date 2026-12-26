using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.BlizzardV02.Editor
{
    internal static class BlizzardLabAssets
    {
        internal const string Root = "Assets/TianJianBlizzardV02";
        internal const string Data = Root + "/Lab/Assets";
        internal const string ScenePath = Root + "/Lab/MountainPass.unity";
        internal static T Save<T>(T obj, string file, string folder=Data) where T : UnityEngine.Object
        {
            string path = folder + "/" + file;
            var old = AssetDatabase.LoadAssetAtPath<T>(path);
            if (old)
            {
                UnityEngine.Object.DestroyImmediate(obj);
                return old;
            }
            obj.name = Path.GetFileNameWithoutExtension(file);
            AssetDatabase.CreateAsset(obj, path);
            return obj;
        }
        internal static Material Lit(string name, Color color, float smoothness)
        {
            var material = new Material(Shader.Find("HDRP/Lit"));
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            return Save(material, name + ".mat");
        }
        static Material Effect(string shader, string name, bool mist = false)
        {
            var material = new Material(Shader.Find(shader));
            if (mist && material.HasProperty("_Mist")) material.SetFloat("_Mist", 1f);
            return Save(material, name + ".mat", Root + "/Materials");
        }
        static WeatherProfile Preset(string name, float intensity, float snow, float wind, float sight, float cover, float depth, float interval)
        {
            var p = ScriptableObject.CreateInstance<WeatherProfile>();
            p.intensity = intensity; p.snowfall = snow; p.windSpeed = wind; p.visibility = sight;
            p.coverage = cover; p.thickness = depth; p.lightningInterval = interval;
            p.windYaw = 68; p.recoverySeconds = Mathf.Lerp(220, 95, intensity);
            AudioClip Preview(string id) => AssetDatabase.LoadAssetAtPath<AudioClip>(Root + "/Audio/Preview_" + id + ".wav");
            p.windLoop = Preview("Wind");
            p.nearThunder = new[] { Preview("Close_1"), Preview("Close_2") };
            p.farThunder = new[] { Preview("Distant_1"), Preview("Distant_2") };
            return Save(p, name + ".asset", Root + "/Profiles");
        }
        static GameObject Prefab()
        {
            const string path = Root + "/DynamicBlizzard.prefab";
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (saved) return saved;
            var root = new GameObject("Dynamic Blizzard");
            var manager = root.AddComponent<WeatherManager>();
            manager.presets = new[] {
                Preset("Snow", .48f, .34f, 2.4f, 210, .48f, .055f, 0),
                Preset("Heavy", .8f, .8f, 6, 125, .74f, .09f, 0),
                Preset("Blizzard", 1, .95f, 17, 74, .91f, .12f, 0),
                Preset("Thunder", .95f, .91f, 13, 98, .87f, .113f, 24)
            };
            manager.preset = manager.presets[3];
            root.AddComponent<WindField>();
            var air = root.AddComponent<BlizzardAtmosphere>();
            air.flakeMaterial = Effect("TianJian/BlizzardV02/AirborneSnow", "Spindrift");
            air.mistMaterial = Effect("TianJian/BlizzardV02/AirborneSnow", "SnowMist", true);
            var storm = root.AddComponent<StormLightning>();
            storm.boltMaterial = Effect("TianJian/BlizzardV02/Lightning", "Lightning");
            root.AddComponent<SnowSurfaceSystem>();
            root.AddComponent<WeatherDebugController>();
            saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }
        static void SetSky()
        {
            var path = Data + "/PassSky.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, path);
                var env = profile.Add<VisualEnvironment>();
                env.skyType.Override((int)SkyType.Gradient);
                var sky = profile.Add<GradientSky>();
                sky.top.Override(new Color(.115f, .17f, .27f));
                sky.middle.Override(new Color(.55f, .66f, .71f));
                sky.bottom.Override(new Color(.18f, .24f, .31f));
                sky.exposure.Override(8f);
                var exposure = profile.Add<Exposure>();
                exposure.mode.Override(ExposureMode.Fixed);
                exposure.fixedExposure.Override(8.7f);
                foreach (var component in profile.components) AssetDatabase.AddObjectToAsset(component, profile);
                EditorUtility.SetDirty(profile);
            }
            var volume = new GameObject("Winter sky and exposure").AddComponent<Volume>();
            volume.isGlobal = true; volume.priority = 2; volume.sharedProfile = profile;
            var light = new GameObject("Overcast light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.gameObject.AddComponent<HDAdditionalLightData>();
            light.intensity = 2100;
            light.color = new Color(.82f, .9f, 1);
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(32, -40, 0);
        }
        internal static void Ensure()
        {
            PrepareRuntimeFolder("Profiles",new[]{"Snow.asset","Heavy.asset","Blizzard.asset","Thunder.asset"});
            PrepareRuntimeFolder("Materials",new[]{"Spindrift.mat","SnowMist.mat","Lightning.mat"});
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath)) return;
            Directory.CreateDirectory(Data);
            AssetDatabase.Refresh();
            const string snowMaterialPath = Root + "/Surface/Resources/PassV02/TJ_SnowLayer.mat";
            if (!AssetDatabase.LoadAssetAtPath<Material>(snowMaterialPath))
                AssetDatabase.CreateAsset(new Material(Shader.Find("TianJian/BlizzardV02/Snow Layer")), snowMaterialPath);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            SetSky();
            var prefab = Prefab();
            var weather = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var site = new PassGeometry();
            site.Build();
            var walker = new GameObject("Pass surveyor").AddComponent<BlizzardTestWalker>();
            walker.transform.position = new Vector3(0, .035f, -4);
            walker.bootMaterial = site.wood;
            walker.skinMaterial = site.skin;
            walker.clothMaterial = site.cloth;
            walker.powderMaterial = weather.GetComponent<BlizzardAtmosphere>().flakeMaterial;
            var manager = weather.GetComponent<WeatherManager>();
            manager.focus = walker.transform;
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
            var camera = new GameObject("Pass camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.fieldOfView = 52; camera.nearClipPlane = .06f; camera.farClipPlane = 1300;
            camera.transform.position = new Vector3(-3.2f, 2.1f, -8.7f);
            camera.transform.LookAt(new Vector3(0, 1.65f, -2));
            camera.gameObject.AddComponent<HDAdditionalCameraData>();
            camera.gameObject.AddComponent<AudioListener>();
            camera.gameObject.AddComponent<BlizzardOrbitCamera>().target = walker.transform;
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }
        static void PrepareRuntimeFolder(string folder, string[] names)
        {
            string destination=Root+"/"+folder;
            if (!AssetDatabase.IsValidFolder(destination)) AssetDatabase.CreateFolder(Root,folder);
            foreach (string file in names)
            {
                string from=Data+"/"+file, to=destination+"/"+file;
                if (!File.Exists(from) || File.Exists(to)) continue;
                string error=AssetDatabase.MoveAsset(from,to);
                if (!string.IsNullOrEmpty(error)) throw new IOException(error);
            }
        }
        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Open Mountain Pass")]
        public static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Ensure();
            EditorSceneManager.OpenScene(ScenePath);
            PassLook.Apply();
            PassFinishes.Apply();
            PassArchitecture.Apply();
        }
    }
}

