using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TianJian.BlizzardV02.Editor
{
    internal static class SnowReceiverTools
    {
        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Add receivers to selected hierarchy")]
        static void Add()
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add snow receivers");
            var targets = new HashSet<GameObject>();
            foreach (var root in Selection.gameObjects)
            {
                if (EditorUtility.IsPersistent(root)) continue;
                foreach (var mesh in root.GetComponentsInChildren<MeshFilter>(true))
                    if (mesh.sharedMesh && mesh.TryGetComponent<MeshRenderer>(out _)) targets.Add(mesh.gameObject);
                foreach (var terrain in root.GetComponentsInChildren<Terrain>(true)) targets.Add(terrain.gameObject);
            }
            int added=0;
            foreach (var obj in targets)
            {
                if (obj.TryGetComponent<SnowReceiver>(out _)) continue;
                Undo.AddComponent<SnowReceiver>(obj);
                PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
                added++;
            }
            Undo.CollapseUndoOperations(group);
            Debug.Log($"Snow adaptation: {added} receivers added to {targets.Count} selected mesh/terrain objects.");
        }
        [MenuItem("Tools/Tian Jian/Blizzard V0.2/Add receivers to selected hierarchy",true)]
        static bool CanAdd() => !EditorApplication.isPlaying && Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject);
    }
}
