using System;
using UnityEngine.Rendering.RendererUtils;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Experimental.Rendering;
using Object=UnityEngine.Object;

namespace JianXiu.Snow
{
    // Call only for a camera whose scene contract excludes mesh and projector
    // decals. Shared views keep the HDRP defaults. Restore on scene teardown.
    internal sealed class OpaqueDepthPolicy : IDisposable
    {
        readonly HDAdditionalCameraData data;
        readonly bool custom;
        readonly FrameSettings saved;
        readonly FrameSettingsOverrideMask mask;
        public OpaqueDepthPolicy(Camera camera,bool exclusiveDecalFreeView){
            if(!exclusiveDecalFreeView||Object.FindObjectsByType<DecalProjector>(FindObjectsInactive.Include,FindObjectsSortMode.None).Length!=0)return;
            data=camera.GetComponent<HDAdditionalCameraData>();
            if(!data)return;
            custom=data.customRenderingSettings;
            saved=data.renderingPathCustomFrameSettings;
            mask=data.renderingPathCustomFrameSettingsOverrideMask;
            var active=mask;
            data.customRenderingSettings=true;
            foreach(var flag in new[]{FrameSettingsField.DepthPrepassWithDeferredRendering,FrameSettingsField.Decals}){
                active.mask[(uint)flag]=true;
                data.renderingPathCustomFrameSettings.SetEnabled(flag,false);
            }
            // This fixed demo camera has no distortion materials, glass
            // prepasses or smooth screen-space reflectors. Keep AO, volumetric
            // light, native output, TAA history and directional shadows.
            foreach(var flag in new[]{FrameSettingsField.Distortion,FrameSettingsField.TransparentPrepass,
                FrameSettingsField.TransparentPostpass,FrameSettingsField.TransparentSSR,FrameSettingsField.SSR,
                FrameSettingsField.TransparentsWriteMotionVector}){
                active.mask[(uint)flag]=true;
                data.renderingPathCustomFrameSettings.SetEnabled(flag,false);
            }
            if(data.antialiasing!=HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing){
                // FXAA needs no velocity target on this forward-moving inspection camera.
                foreach(var field in new[]{FrameSettingsField.MotionVectors,FrameSettingsField.ObjectMotionVectors}){
                    active.mask[(uint)field]=true;
                    data.renderingPathCustomFrameSettings.SetEnabled(field,false);
                }
            }
            data.renderingPathCustomFrameSettingsOverrideMask=active;
        }
        public void Dispose(){
            if(!data)return;
            data.renderingPathCustomFrameSettings=saved;
            data.renderingPathCustomFrameSettingsOverrideMask=mask;
            data.customRenderingSettings=custom;
        }
    }

    // Optional per-view cache for rigid HDRP/Lit geometry under fixed exposure and
    // ambient light. Stores depth and material attributes only, never shaded color.
    // Directional shadows, dynamic occluders, fog, reflections and lighting stay live.
    internal sealed class OpaqueMaterialCache : IDisposable
    {
        readonly int layer;
        readonly Camera eye;
        readonly Transform root;
        readonly GameObject handle;
        readonly Material restore;
        readonly Mesh cover;
        readonly RenderTexture[] mrt=new RenderTexture[5];
        RenderTexture depth;
        readonly RenderTargetIdentifier[] ids=new RenderTargetIdentifier[5];
        readonly List<(Renderer renderer,Material mat,int sub,int depth,int g)> parts=new();
        readonly List<(Renderer renderer,int layer,ShadowCastingMode mode)> originals=new();
        Matrix4x4 view,lens;
        bool valid,logged,blocked;
        int stable;
        bool hidden;
        [Serializable] sealed class Capture:CustomPass
        {
            [NonSerialized] public OpaqueMaterialCache owner;
            protected override void Execute(CustomPassContext ctx){owner?.Bake(ctx);}
        }
        public OpaqueMaterialCache(Camera camera,Transform geometry,int layer){
            this.layer=layer;eye=camera;root=geometry;
            foreach(var r in root.GetComponentsInChildren<MeshRenderer>()){
                if(r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                originals.Add((r,r.gameObject.layer,r.shadowCastingMode));
                r.gameObject.layer=layer;int i=0;
                foreach(var m in r.sharedMaterials){
                    int z=m.FindPass("DepthOnly"),g=m.FindPass("GBuffer");
                    if(z<0||g<0)blocked=true;
                    parts.Add((r,m,i++,z,g));
                }
            }
            restore=new Material(Resources.Load<Shader>("ContinuousSnow/SurfaceCache"));
            cover=new Mesh{name="Opaque depth and BRDF"};
            cover.vertices=new[]{Vector3.zero,Vector3.right,Vector3.up};cover.triangles=new[]{0,1,2};
            cover.bounds=new Bounds(Vector3.zero,Vector3.one*5000);
            handle=new GameObject("Opaque material capture"){hideFlags=HideFlags.HideAndDontSave};
            var volume=handle.AddComponent<CustomPassVolume>();volume.isGlobal=true;
            volume.injectionPoint=CustomPassInjectionPoint.AfterOpaqueAndSky;
            volume.customPasses.Add(new Capture{owner=this,name="Rigid surfaces · material attributes",
                targetColorBuffer=CustomPass.TargetBuffer.None,targetDepthBuffer=CustomPass.TargetBuffer.None});
        }
        public void Invalidate(){stable=0;valid=false;}
        public bool Update(){
            if(!view.Equals(eye.worldToCameraMatrix)||!lens.Equals(eye.projectionMatrix)||!root.gameObject.activeInHierarchy||
                (depth&&(depth.width!=eye.pixelWidth||depth.height!=eye.pixelHeight))){
                view=eye.worldToCameraMatrix;lens=eye.projectionMatrix;Invalidate();
            }else stable++;
            bool reuse=valid&&!blocked;
            if(hidden!=reuse){
                foreach(var b in originals)b.renderer.shadowCastingMode=reuse?ShadowCastingMode.ShadowsOnly:b.mode;
                hidden=reuse;
            }
            if(reuse){
                var rp=new RenderParams(restore){camera=eye,shadowCastingMode=ShadowCastingMode.Off,
                    motionVectorMode=MotionVectorGenerationMode.Camera,worldBounds=cover.bounds};
                Graphics.RenderMesh(rp,cover,0,Matrix4x4.identity);
            }
            return reuse;
        }
        void Bake(CustomPassContext ctx){
            var hd=ctx.hdCamera;if(hd.camera!=eye||valid||stable<5)return;
            if(!logged){
                Debug.Log($"Surface cache {hd.frameSettings.litShaderMode} {hd.actualWidth} × {hd.actualHeight} layers={hd.frameSettings.IsEnabled(FrameSettingsField.LightLayers)} unsupported={blocked} parts={parts.Count}");
                logged=true;
            }
            if(blocked||!hd.frameSettings.IsEnabled(FrameSettingsField.LightLayers)||hd.frameSettings.litShaderMode.ToString()!="Deferred"||hd.actualWidth!=eye.pixelWidth||
                hd.actualHeight!=eye.pixelHeight||!SystemInfo.usesReversedZBuffer)return;
            int w=hd.actualWidth,h=hd.actualHeight;
            if(!depth||depth.width!=w||depth.height!=h){
                Release();
                depth=new RenderTexture(w,h,32,RenderTextureFormat.Depth);depth.Create();
                restore.SetTexture("_EyeZ",depth,RenderTextureSubElement.Depth);
                for(int i=0;i<5;i++){
                    var fmt=i==0?GraphicsFormat.R8G8B8A8_SRGB:i==3?GraphicsFormat.B10G11R11_UFloatPack32:GraphicsFormat.R8G8B8A8_UNorm;
                    mrt[i]=new RenderTexture(w,h,0,fmt);mrt[i].Create();ids[i]=mrt[i];
                    restore.SetTexture("_Surface"+i,mrt[i]);
                }
            }
            var cmd=ctx.cmd;
            cmd.SetRenderTarget(ids,depth);cmd.SetViewport(new Rect(0,0,w,h));
            cmd.ClearRenderTarget(true,true,Color.clear);
            for(int j=0;j<2;j++){
                var desc=new RendererListDesc(new ShaderTagId(j==0?"DepthOnly":"GBuffer"),ctx.cameraCullingResults,eye){
                    layerMask=1<<layer,renderQueueRange=RenderQueueRange.opaque,sortingCriteria=SortingCriteria.CommonOpaque,
                    rendererConfiguration=PerObjectData.Lightmaps|PerObjectData.LightProbe|PerObjectData.LightProbeProxyVolume};
                var list=ctx.renderContext.CreateRendererList(desc);
                cmd.DrawRendererList(list);
            }
            valid=true;
        }
        void Release(){
            foreach(var t in mrt)if(t){t.Release();Object.Destroy(t);}
            if(depth){depth.Release();Object.Destroy(depth);}
        }
        public void Dispose(){
            foreach(var b in originals)if(b.renderer){b.renderer.shadowCastingMode=b.mode;b.renderer.gameObject.layer=b.layer;}
            Release();Object.Destroy(handle);Object.Destroy(restore);Object.Destroy(cover);
        }
    }
}
