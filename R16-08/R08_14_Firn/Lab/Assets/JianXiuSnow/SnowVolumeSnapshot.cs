using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace JianXiu.Snow
{
    // A frozen, metric free surface. Baked coordinates are local to this object.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class SnowVolumeSnapshot : MonoBehaviour
    {
        public TextAsset snapshot;
        public Material materialOverride;
        [Range(0, 1)] public float windCrust;
        Mesh geometry, originalMesh;
        Material[] originalMaterials, appliedMaterials;
        ShadowCastingMode originalShadowMode;
        bool originalReceiveShadows;
        Material snow, contact;
        Texture2D grains;
        bool installed;

        void Start()
        {
            if (!installed && snapshot) Load(snapshot);
        }

        public void Load(TextAsset asset)
        {
            if (!asset) throw new ArgumentNullException(nameof(asset));
            var filter = GetComponent<MeshFilter>();
            var target = GetComponent<MeshRenderer>();
            bool useGenerated = !materialOverride || materialOverride == snow || materialOverride == contact;
            if (useGenerated && !snow)
            {
                var shader = Resources.Load<Shader>("ContinuousSnow/Snowpack");
                var grainData = Resources.Load<TextAsset>("TJSnowV3/sintered-grains");
                if (!shader || !grainData) throw new InvalidOperationException("缺少雪层着色器或冰晶纹理。");
                if (!shader.isSupported)
                    throw new NotSupportedException("当前图形后端不支持雪层着色器。");
                byte[] pixels = grainData.bytes;
                if (pixels.Length != 512 * 512 * 4)
                    throw new InvalidDataException("冰晶纹理数据长度错误。");
                grains = new Texture2D(512, 512, TextureFormat.RGBA32, true, true)
                {
                    anisoLevel = 8, filterMode = FilterMode.Trilinear
                };
                grains.SetPixelData(pixels, 0);
                grains.Apply(true, true);
                snow = new Material(shader) { name = "体积雪 · 冰晶" };
                snow.SetTexture("_Grains", grains);
                snow.SetFloat("_UseState", 1);
                snow.SetFloat("_WorldStream", 0);
                contact = PowderContactMaterial.Create(snow);
            }
            bool split = useGenerated && contact;
            var next = ReadMesh(asset, split);
            if (split) contact.SetFloat("_Crust", Mathf.Clamp01(windCrust));
            if (useGenerated) snow.SetFloat("_Crust", Mathf.Clamp01(windCrust));
            if (!installed)
            {
                originalMesh = filter.sharedMesh;
                originalMaterials = target.sharedMaterials;
                originalShadowMode = target.shadowCastingMode;
                originalReceiveShadows = target.receiveShadows;
            }
            var old = geometry;
            geometry = next;
            filter.sharedMesh = next;
            appliedMaterials = split ? new[]{snow,contact} : new[]{useGenerated ? snow : materialOverride};
            target.sharedMaterials = appliedMaterials;
            if (!useGenerated) ReleaseGenerated();
            target.shadowCastingMode = ShadowCastingMode.On;
            target.receiveShadows = true;
            snapshot = asset;
            installed = true;
            if (old) Destroy(old);
        }

        static Mesh ReadMesh(TextAsset file, bool split)
        {
            using var stream = new MemoryStream(file.bytes, false);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 16 || reader.ReadUInt32() != 0x5653584a || reader.ReadUInt32() != 1)
                throw new InvalidDataException("雪体文件头错误。");
            int vertices = reader.ReadInt32();
            int elements = reader.ReadInt32();
            if (vertices < 0 || elements < 0 || elements % 3 != 0 ||
                stream.Length != 16L + vertices * 32L + elements * 4L)
                throw new InvalidDataException("雪体文件长度错误。");

            var position = new Vector3[vertices];
            var normals = new Vector3[vertices];
            var tangents = new Vector4[vertices];
            var state = new Color[vertices];
            var indices = new int[elements];
            for (int i = 0; i < vertices; i++)
            {
                position[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var normal = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                float depth = reader.ReadSingle();
                reader.ReadSingle(); // Reserved in format version 1.
                if (!Finite(position[i]) || !Finite(normal) || normal.sqrMagnitude < 0.1f ||
                    float.IsNaN(depth) || float.IsInfinity(depth) || depth < -1e-8f)
                    throw new InvalidDataException("雪体顶点无效。");
                normals[i] = normal.normalized;
                var axis = Mathf.Abs(normals[i].y) < 0.85f ? Vector3.up : Vector3.forward;
                Vector3 tangent = Vector3.Cross(axis, normals[i]).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, -1);
                // Barycentric clipping at exact contact may leave a negative roundoff residue.
                state[i] = new Color(0, 0, 0, Mathf.Max(0f, depth));
            }
            for (int i = 0; i < elements; i++)
            {
                indices[i] = reader.ReadInt32();
                if ((uint)indices[i] >= (uint)vertices) throw new InvalidDataException("雪体索引越界。");
            }
            var result = new Mesh { name = file.name, indexFormat = vertices > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            result.vertices = position;
            result.normals = normals;
            result.tangents = tangents;
            result.colors = state;
            if (split)
            {
                const float join = PowderContactMaterial.JoinDepth;
                var bulk = new List<int>(elements);
                var film = new List<int>();
                // A UV seam can assign different indices/normals to the same
                // physical sheet. Keep the first identical oriented contact;
                // two distinct supports or depths remain distinct.
                var contactVertices = new Dictionary<Vector4,int>();
                var contactFaces = new HashSet<Vector3Int>();
                var cornerIds = new int[vertices];
                int ContactId(int i)
                {
                    if (cornerIds[i] != 0) return cornerIds[i];
                    var p = position[i];
                    var key = new Vector4(p.x, p.y, p.z, state[i].a);
                    if (!contactVertices.TryGetValue(key, out int id))
                    {
                        id = contactVertices.Count + 1;
                        contactVertices.Add(key, id);
                    }
                    cornerIds[i] = id;
                    return id;
                }
                for (int i = 0; i < elements; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    float x = state[a].a, y = state[b].a, z = state[c].a;
                    if (Mathf.Max(x, Mathf.Max(y, z)) >= join)
                    {
                        bulk.Add(a); bulk.Add(b); bulk.Add(c);
                    }
                    if (Mathf.Min(x, Mathf.Min(y, z)) < join && Mathf.Max(x, Mathf.Max(y, z)) > 0)
                    {
                        var key = PowderContactMaterial.OrientedFace(ContactId(a), ContactId(b), ContactId(c));
                        if (contactFaces.Add(key))
                        {
                            film.Add(a); film.Add(b); film.Add(c);
                        }
                    }
                }
                result.subMeshCount = 2;
                result.SetIndices(bulk.ToArray(), MeshTopology.Triangles, 0, false);
                result.SetIndices(film.ToArray(), MeshTopology.Triangles, 1, false);
                result.RecalculateBounds();
            }
            else result.SetIndices(indices, MeshTopology.Triangles, 0, true);
            result.UploadMeshData(true);
            return result;
        }

        static bool Finite(Vector3 point) =>
            !float.IsInfinity(point.x) && !float.IsNaN(point.x) &&
            !float.IsInfinity(point.y) && !float.IsNaN(point.y) &&
            !float.IsInfinity(point.z) && !float.IsNaN(point.z);

        void ReleaseGenerated()
        {
            if (contact) Destroy(contact);
            if (snow) Destroy(snow);
            if (grains) Destroy(grains);
            contact = null;
            snow = null;
            grains = null;
        }

        void OnDestroy()
        {
            if (installed)
            {
                var filter = GetComponent<MeshFilter>();
                var renderer = GetComponent<MeshRenderer>();
                if (filter && filter.sharedMesh == geometry) filter.sharedMesh = originalMesh;
                if (renderer)
                {
                    var current = renderer.sharedMaterials;
                    bool stillOwned = current.Length == appliedMaterials.Length;
                    for (int i = 0; stillOwned && i < current.Length; ++i)
                        stillOwned = current[i] == appliedMaterials[i];
                    if (stillOwned)
                    {
                        renderer.sharedMaterials = originalMaterials;
                        renderer.shadowCastingMode = originalShadowMode;
                        renderer.receiveShadows = originalReceiveShadows;
                    }
                }
            }
            if (geometry) Destroy(geometry);
            ReleaseGenerated();
        }
    }
}
