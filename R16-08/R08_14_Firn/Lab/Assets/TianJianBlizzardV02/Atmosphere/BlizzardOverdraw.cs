#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TianJian.BlizzardV02
{
    // Explicit, synchronous instrumentation. Call after warmup and outside the frame-time sample.
    public static class BlizzardOverdraw
    {
        public static string Estimate(Camera cam, BlizzardAtmosphere air)
        {
            if (!cam || !air || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat) ||
                !SystemInfo.SupportsTextureFormat(TextureFormat.RFloat)) return "unavailable: RFloat or input";
            var shader = Resources.Load<Shader>("PassV02/BlizzardOverdrawCount");
            if (!shader || !shader.isSupported) return "unavailable: count shader";
            int width = Mathf.Max(1, cam.pixelWidth);
            int height = Mathf.Max(1, cam.pixelHeight);
            float scale = Mathf.Min(1f, 1920f/width, 1080f/height);
            width = Mathf.Max(1,Mathf.RoundToInt(width*scale));
            height = Mathf.Max(1,Mathf.RoundToInt(height*scale));
            var target = RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.RFloat,RenderTextureReadWrite.Linear,1);
            var read = new Texture2D(width,height,TextureFormat.RFloat,false,true);
            var mat = new Material(shader);
            var renderers = air.GetComponentsInChildren<ParticleSystemRenderer>();
            var meshes = new Mesh[renderers.Length];
            var buffer = CommandBufferPool.Get("Blizzard transparent geometry overlap");
            var prev = RenderTexture.active;
            try
            {
                mat.SetMatrix("_ProbeVP",GL.GetGPUProjectionMatrix(cam.projectionMatrix,true)*cam.worldToCameraMatrix);
                buffer.SetRenderTarget(target);
                buffer.ClearRenderTarget(false,true,Color.clear);
                int layers=0, particles=0, triangles=0;
                foreach (var renderer in renderers)
                {
                    if (!renderer.enabled || (cam.cullingMask & (1 << renderer.gameObject.layer)) == 0) continue;
                    if (renderer.sharedMaterial != air.flakeMaterial && renderer.sharedMaterial != air.mistMaterial) continue;
                    var ps = renderer.GetComponent<ParticleSystem>();
                    if (!ps || ps.particleCount==0) continue;
                    var mesh = new Mesh();
                    meshes[layers++] = mesh;
                    // BakeMesh uses Unity's live camera-facing and velocity-stretched billboard geometry.
                    renderer.BakeMesh(mesh,cam,ParticleSystemBakeMeshOptions.BakePosition |
                        ParticleSystemBakeMeshOptions.BakeRotationAndScale);
                    particles += ps.particleCount;
                    if(mesh.vertexCount==0 || mesh.subMeshCount==0) continue;
                    triangles += (int)mesh.GetIndexCount(0)/3;
                    buffer.DrawMesh(mesh,Matrix4x4.identity,mat,0,0);
                }
                Graphics.ExecuteCommandBuffer(buffer);
                RenderTexture.active=target;
                read.ReadPixels(new Rect(0,0,width,height),0,0,false);
                read.Apply(false);
                var values=read.GetRawTextureData<float>();
                int covered=0, overlap=0, max=0;
                long total=0;
                for(int i=0;i<values.Length;i++)
                {
                    int count=Mathf.RoundToInt(values[i]);
                    if(count==0) continue;
                    covered++; total+=count;
                    if(count>1) overlap++;
                    if(count>max) max=count;
                }
                return string.Format(CultureInfo.InvariantCulture,
                    "gpu_projected_geometry_no_depth_or_alpha; pixels={0}x{1}; layers={2}; live={3}; triangles={4}; mean_layers_screen={5:F4}; covered_pct={6:F3}; overlap_screen_pct={7:F3}; peak_layers={8}",
                    width,height,layers,particles,triangles,total/(double)values.Length,100d*covered/values.Length,
                    100d*overlap/values.Length,max);
            }
            finally
            {
                RenderTexture.active=prev;
                CommandBufferPool.Release(buffer);
                RenderTexture.ReleaseTemporary(target);
                foreach(var mesh in meshes) if(mesh) Object.Destroy(mesh);
                Object.Destroy(mat);
                Object.Destroy(read);
            }
        }
    }
}
#endif
