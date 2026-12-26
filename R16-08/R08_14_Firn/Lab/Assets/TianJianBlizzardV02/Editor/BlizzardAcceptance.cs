using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TianJian.BlizzardV02.Editor
{
    [InitializeOnLoad]
    public static class BlizzardAcceptance
    {
        const string Output = "TianJian.BlizzardV02.AcceptanceOutput";
        static bool Supplemental => Array.IndexOf(Environment.GetCommandLineArgs(), "-blizzardSupplement") >= 0;
        static IEnumerator MeasureSupplement(Action<string, object> record)
        {
            yield return EditorTools.ContactAcceptance.Measure(record);
            yield return EditorTools.AtmosphereAcceptance.Measure(record);
        }
        static BlizzardAcceptance()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                string output = SessionState.GetString(Output, "");
                if (state != PlayModeStateChange.EnteredPlayMode || output.Length == 0) return;
                EditorApplication.delayCall += () =>
                {
                    if (!Application.isPlaying) return;
                    // This batch owns the editor. Package define updates can request a second
                    // domain reload during Play Mode and invalidate an in-flight coroutine.
                    EditorApplication.LockReloadAssemblies();
                    var trial = new GameObject("Blizzard acceptance recorder").AddComponent<BlizzardTrial>();
                    void Finish(int code)
                    {
                        SessionState.EraseString(Output);
                        EditorApplication.UnlockReloadAssemblies();
                        EditorApplication.Exit(code);
                    }
                    if (Supplemental) trial.BeginSupplement(output, Finish, MeasureSupplement);
                    else trial.Begin(output, Finish);
                };
            };
        }
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-blizzardOutput");
            if (i < 0 || i + 1 == args.Length) throw new ArgumentException("Missing -blizzardOutput directory");
            string output = Path.GetFullPath(args[i+1]);
            Directory.CreateDirectory(output);
            if (!Supplemental) BlizzardLabAssets.Ensure();
            EditorSceneManager.OpenScene(BlizzardLabAssets.ScenePath);
            if (!Supplemental) PassLook.Apply();
            foreach (var id in AssetDatabase.FindAssets("t:Shader", new[]{BlizzardLabAssets.Root}))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(id));
                if (ShaderUtil.ShaderHasError(shader)) Debug.LogError("Shader import error in " + shader.name);
            }
            SessionState.SetString(Output, output);
            EditorApplication.EnterPlaymode();
        }
    }
}
