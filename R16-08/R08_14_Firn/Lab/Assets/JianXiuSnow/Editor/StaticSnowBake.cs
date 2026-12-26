using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JianXiu.Snow.Editor
{
    public static class StaticSnowBake
    {
        const string Menu = "JianXiu/Snow/烘焙所选静态网格";
        static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

        sealed class Batch
        {
            public Mesh mesh;
            public float[] roughness;
            public Material[] finishes;
            public readonly List<Matrix4x4> instances = new List<Matrix4x4>();
        }

        static IEnumerable<Batch> Collect(IEnumerable<GameObject> selected,bool playCapture)
        {
            var filters = selected.SelectMany(g => playCapture && g.GetComponent<SnowRegion>()
                ? g.GetComponents<MeshFilter>() : g.GetComponentsInChildren<MeshFilter>(false)).Distinct();
            var snowShader = playCapture ? Resources.Load<Shader>("ContinuousSnow/Snowpack") : null;
            var batches = new Dictionary<string, Batch>();
            foreach (var f in filters)
            {
                var mesh = f.sharedMesh;
                var renderer = f.GetComponent<MeshRenderer>();
                if (!mesh || !renderer || !renderer.enabled) continue;
                var lod = f.GetComponentInParent<LODGroup>();
                if (lod && lod.enabled)
                {
                    var levels = lod.GetLODs();
                    if (levels.Length > 0 && levels.Skip(1).Any(l => l.renderers.Contains(renderer))
                        && !levels[0].renderers.Contains(renderer)) continue;
                }
                var mats = renderer.sharedMaterials;
                if (playCapture && (f.GetComponent<SnowVolumeSnapshot>() ||
                    (snowShader && mats.Length > 0 && mats.All(m => m && m.shader == snowShader)))) continue;
                var roughness = Enumerable.Repeat(.5f, mesh.subMeshCount).ToArray();
                for (int i = 0; i < roughness.Length && i < mats.Length; i++)
                    if (mats[i] && mats[i].HasProperty("_Smoothness"))
                        roughness[i] = 1f - Mathf.Clamp01(mats[i].GetFloat("_Smoothness"));
                var finishes = new Material[roughness.Length];
                if (mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0))
                    for (int i = 0; i < finishes.Length && i < mats.Length; i++)
                        if (SurfaceFinishExport.Mask(mats[i])) finishes[i] = mats[i];
                string finishKey = string.Join(",", finishes.Select(m => m ? m.GetInstanceID().ToString(Culture) : "-"));
                string key = finishKey + "|" + mesh.GetInstanceID() + "|" + string.Join(",", roughness.Select(Format));
                if (!batches.TryGetValue(key, out var batch))
                {
                    batch = new Batch { mesh = mesh, roughness = roughness, finishes = finishes };
                    batches.Add(key, batch);
                }
                batch.instances.Add(f.transform.localToWorldMatrix);
            }
            return batches.Values;
        }

        static string Format(float v) => v.ToString("R", Culture);

        static void WriteMesh(StreamWriter writer, Batch batch, SurfaceFinishExport maps)
        {
            using var data = MeshUtility.AcquireReadOnlyMeshData(batch.mesh);
            var part = data[0];
            using var positions = new NativeArray<Vector3>(part.vertexCount, Allocator.Temp);
            part.GetVertices(positions);
            writer.Write("{\"vertices\":[");
            for (int i = 0; i < positions.Length; i++)
            {
                if (i != 0) writer.Write(',');
                var p = positions[i];
                writer.Write(Format(p.x) + "," + Format(p.y) + "," + Format(p.z));
            }
            if (part.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal))
            {
                using var authoredNormals = new NativeArray<Vector3>(part.vertexCount, Allocator.Temp);
                part.GetNormals(authoredNormals);
                writer.Write("],\"normals\":[");
                for (int i = 0; i < authoredNormals.Length; i++)
                {
                    if (i != 0) writer.Write(',');
                    var n = authoredNormals[i];
                    writer.Write(Format(n.x) + "," + Format(n.y) + "," + Format(n.z));
                }
            }
            if (batch.finishes.Any(m => m != null))
            {
                using var uv = new NativeArray<Vector2>(part.vertexCount, Allocator.Temp);
                part.GetUVs(0, uv);
                writer.Write("],\"uv0\":[");
                for (int i = 0; i < uv.Length; i++)
                {
                    if (i != 0) writer.Write(',');
                    writer.Write(Format(uv[i].x) + "," + Format(uv[i].y));
                }
            }
            writer.Write("],\"submeshes\":[");
            bool first = true;
            for (int i = 0; i < part.subMeshCount; i++)
            {
                var sub = part.GetSubMesh(i);
                if (sub.topology != MeshTopology.Triangles || sub.indexCount == 0) continue;
                using var ids = new NativeArray<int>(sub.indexCount, Allocator.Temp);
                part.GetIndices(ids, i, true);
                if (!first) writer.Write(',');
                first = false;
                writer.Write('{');
                maps.WriteFinish(writer, batch.finishes[i]);
                writer.Write("\"roughness\":" + Format(batch.roughness[i]) + ",\"indices\":[");
                for (int j = 0; j < ids.Length; j++)
                {
                    if (j != 0) writer.Write(',');
                    writer.Write(ids[j].ToString(Culture));
                }
                writer.Write("]}");
            }
            writer.Write("],\"instances\":[");
            for (int k = 0; k < batch.instances.Count; k++)
            {
                if (k != 0) writer.Write(',');
                writer.Write('[');
                var m = batch.instances[k];
                for (int j = 0; j < 12; j++)
                {
                    if (j != 0) writer.Write(',');
                    writer.Write(Format(m[j / 4, j % 4]));
                }
                writer.Write(']');
            }
            writer.Write("]}");
        }

        static Batch[] Geometry(IEnumerable<GameObject> selected,bool playCapture=false)
        {
            var result = Collect(selected,playCapture).Where(b => Enumerable.Range(0,b.mesh.subMeshCount)
                .Any(i => b.mesh.GetTopology(i) == MeshTopology.Triangles && b.mesh.GetIndexCount(i) > 0)).ToArray();
            if (result.Length == 0) throw new InvalidOperationException("选择中没有可见的静态三角网格。");
            return result;
        }

        static Bounds WorldBounds(Batch[] batches)
        {
            Bounds? combined = null;
            foreach (var batch in batches) foreach (var m in batch.instances)
            {
                var bounds = batch.mesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var sign = new Vector3((corner&1) == 0 ? -1 : 1,(corner&2) == 0 ? -1 : 1,(corner&4) == 0 ? -1 : 1);
                    var point = m.MultiplyPoint3x4(bounds.center + Vector3.Scale(bounds.extents,sign));
                    var b = combined ?? new Bounds(point,Vector3.zero);
                    b.Encapsulate(point); combined = b;
                }
            }
            return combined.Value;
        }

        static void WriteScene(string path,Batch[] batches,Vector3? focus)
        {
            using var w = new StreamWriter(path,false,new UTF8Encoding(false));
            var maps = new SurfaceFinishExport();
            w.Write("{\"version\":1,");
            if (focus.HasValue)
            {
                var p = focus.Value;
                if (!float.IsNaN(p.sqrMagnitude) && !float.IsInfinity(p.sqrMagnitude))
                    w.Write("\"closeupFocus\":[" + Format(p.x) + "," + Format(p.y) + "," + Format(p.z) + "],");
            }
            w.Write("\"meshes\":[");
            for (int i = 0; i < batches.Length; i++)
            {
                if (i != 0) w.Write(',');
                WriteMesh(w,batches[i],maps);
            }
            w.Write(']'); maps.WriteMaps(w); w.Write('}');
        }

        const string VolumeInputMenu = "JianXiu/Snow/导出选区近景雪体输入";

        [MenuItem(VolumeInputMenu,true)]
        static bool CanExportVolumeInput() => EditorApplication.isPlaying && Selection.gameObjects.Any(g => g.scene.IsValid());

        [MenuItem(VolumeInputMenu)]
        public static void ExportVolumeInput()
        {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("请在运行模式下导出实时积雪。");
            var selected = Selection.gameObjects.Where(g => g.scene.IsValid()).ToArray();
            var scenes = selected.Select(g => g.scene).Distinct().ToArray();
            if (scenes.Length != 1) throw new InvalidOperationException("请只选择同一个运行场景中的对象。");
            var explicitRegions = selected.Select(g => g.GetComponent<SnowRegion>()).Where(r => r != null).Distinct().ToArray();
            var regions = explicitRegions.Length > 0 ? explicitRegions :
                scenes[0].GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<SnowRegion>(false))
                    .Where(r => r.isActiveAndEnabled).ToArray();
            if (regions.Length != 1)
                throw new InvalidOperationException("请同时选择建筑网格与唯一一个要读取的 SnowRegion。");
            // A selected region identifies the solver. An actual MeshFilter on that object can also be selected.
            var batches = Geometry(selected,true);
            var bounds = WorldBounds(batches);
            string root = Path.GetFullPath("SnowReview");
            Directory.CreateDirectory(root);
            string name = "VolumeInput-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",Culture) + "-" + Guid.NewGuid().ToString("N");
            string dst = Path.Combine(root,name);
            string pending = dst + ".part";
            Directory.CreateDirectory(pending);
            try
            {
                EditorUtility.DisplayProgressBar("近景雪体输入","读取当前 GPU 近景索引和已成形雪面",.25f);
                // Deserialized cut vertices can lie slightly outside a perfectly flat selected mesh's AABB.
                var broadPhase = bounds;
                broadPhase.Expand(Mathf.Max(.001f,2 * regions[0].meshSpacing));
                int faces = regions[0].WriteFormedPrisms(Path.Combine(pending,"formed.jxpr"),broadPhase);
                EditorUtility.DisplayProgressBar("近景雪体输入","导出已选几何、实例与材质",.65f);
                WriteScene(Path.Combine(pending,"scene.json"),batches,bounds.center);
                Directory.Move(pending,dst);
                UnityEngine.Debug.Log($"雪体输入已导出：{dst}  有效积雪三角形 {faces}");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (Directory.Exists(pending)) Directory.Delete(pending,true);
            }
        }

        [MenuItem(Menu, true)]
        static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            Selection.gameObjects.Any(g => g.scene.IsValid());

        [MenuItem(Menu)]
        static void Run()
        {
            var batches = Geometry(Selection.gameObjects.Where(g => g.scene.IsValid()));
            string root = Path.GetFullPath(Application.streamingAssetsPath);
            string dir = Path.Combine(root,"SnowLayers");
            Directory.CreateDirectory(dir);
            string dst = EditorUtility.SaveFilePanel("保存静态场景积雪数据",dir,"StaticRegion","bin");
            if (string.IsNullOrEmpty(dst)) return;
            dst = Path.GetFullPath(dst);
            string relative = Path.GetRelativePath(root,dst).Replace('\\','/');
            if (Path.IsPathRooted(relative) || relative.StartsWith("../",StringComparison.Ordinal) || relative == "..")
                throw new InvalidOperationException("请选择 StreamingAssets 内的目标。");
            string tmp = Path.Combine(Path.GetTempPath(),"JianXiu-" + Guid.NewGuid().ToString("N") + ".json");
            string tool = Path.GetFullPath(Path.Combine(Application.dataPath,"../Tools/JianXiuSnowTests/BakeStaticSnow.cjs"));
            try
            {
                EditorUtility.DisplayProgressBar("静态积雪烘焙","导出三角形和实例变换",.12f);
                var view = SceneView.lastActiveSceneView;
                WriteScene(tmp,batches,view ? (Vector3?)view.pivot : null);
                EditorUtility.DisplayProgressBar("静态积雪烘焙","计算承托、接缝、方向遮挡和近景数据",.4f);
                string Quote(string s) => "\"" + s.Replace("\"","\\\"") + "\"";
                var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("JX_SNOW_NODE") ?? "node",
                    Quote(tool)+" "+Quote(tmp)+" "+Quote(dst))
                {
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true
                };
                using var job = Process.Start(info);
                var stdout = job.StandardOutput.ReadToEndAsync();
                var stderr = job.StandardError.ReadToEndAsync();
                job.WaitForExit();
                UnityEngine.Debug.Log(stdout.GetAwaiter().GetResult());
                string error = stderr.GetAwaiter().GetResult();
                if (job.ExitCode != 0) throw new InvalidOperationException("积雪烘焙失败\n" + error);
                AssetDatabase.Refresh();
                bool hasBed=File.Exists(dst);
                string facadeName=relative+".facade";
                if(!hasBed && !File.Exists(dst+".facade"))
                    throw new InvalidDataException("缺少烘焙后的雪床或立面数据。");
                var scene = Selection.activeGameObject.scene;
                var region = scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<SnowRegion>(true))
                    .FirstOrDefault(r=>(r.receiverFile==relative ||
                        (string.IsNullOrEmpty(r.receiverFile) && r.facadeFile==facadeName)) &&
                        r.transform.localToWorldMatrix==Matrix4x4.identity);
                bool createdRegion=!region;
                if (!region)
                {
                    var go = new GameObject("积雪 · "+Path.GetFileNameWithoutExtension(dst));
                    SceneManager.MoveGameObjectToScene(go,scene);
                    Undo.RegisterCreatedObjectUndo(go,"新增静态积雪");
                    region=Undo.AddComponent<SnowRegion>(go);
                }
                Undo.RecordObject(region,"关联积雪数据");
                region.receiverFile=hasBed ? relative : string.Empty;
                region.facadeFile=hasBed ? string.Empty : facadeName;
                var inlet=region.GetComponentsInChildren<SnowTracers>(true)
                    .FirstOrDefault(emitter=>emitter.region==region && emitter.fitBakedSelection);
                if(createdRegion)
                {
                    var emitter=new GameObject("可见雪粒");
                    SceneManager.MoveGameObjectToScene(emitter,scene);
                    Undo.RegisterCreatedObjectUndo(emitter,"新增可见雪粒");
                    Undo.SetTransformParent(emitter.transform,region.transform,"关联天气");
                    inlet=Undo.AddComponent<SnowTracers>(emitter);
                    inlet.region=region;
                    inlet.fitBakedSelection=true;
                }
                if(inlet)
                {
                    Undo.RecordObjects(new UnityEngine.Object[]{inlet,inlet.transform},"更新降雪范围");
                    var extent=WorldBounds(batches);
                    inlet.transform.position=extent.center+Vector3.up;
                    inlet.volume=new Vector3(extent.size.x+.2f,extent.size.y+2f,extent.size.z+.2f);
                    inlet.lifetime=Mathf.Max(5,inlet.volume.y/(.80f*region.ReferenceSettlingSpeed)+2);
                    inlet.rate=Mathf.Clamp(inlet.volume.x*inlet.volume.z*18f,10f,2000f);
                    EditorUtility.SetDirty(inlet);
                }
                EditorUtility.SetDirty(region);
                EditorGUIUtility.PingObject(region.gameObject);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
}
