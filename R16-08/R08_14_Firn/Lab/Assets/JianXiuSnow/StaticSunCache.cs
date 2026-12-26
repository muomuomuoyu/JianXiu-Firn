using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.Snow
{
    // The caller owns an immutable set of renderers. A dynamic caster is never cached.
    // One camera per directional shadow atlas. Use uncached rendering for shared views.
    internal sealed class StaticSunCache : IDisposable
    {
        readonly Camera eye;
        public Light Sun=>light?light.GetComponent<Light>():null;
        readonly HDAdditionalLightData light;
        readonly HDRenderPipelineAsset prior,copy;
        readonly ShadowUpdateMode oldMode;
        readonly bool oldDynamic;
        readonly Renderer[] fixedParts;
        readonly bool[] wasStatic;
        Matrix4x4 view,projection;
        Quaternion orientation;
        int width,height,warmup=6,settled,splitCount;
        readonly Vector3[] anchors=new Vector3[4];
        readonly float[] ranges=new float[4];
        bool pending;
        double nextShadow;
        int refreshSlice;
        public bool SnowAtlas;
        readonly bool unified;
        // The same persistent renderer must survive both camera and shadow culls.
        // Keep mesh/material sharing and HDRP instancing, including offscreen views.
        public static void Register(Transform root,IReadOnlyList<(Mesh mesh,Material mat,Matrix4x4[] matrices)> batches){
            foreach(var b in batches)foreach(var m in b.matrices){
                var obj=new GameObject(b.mesh.name){hideFlags=HideFlags.HideAndDontSave};
                obj.transform.SetParent(root,false);
                obj.transform.SetPositionAndRotation(m.GetColumn(3),Quaternion.LookRotation(m.GetColumn(2),m.GetColumn(1)));
                obj.transform.localScale=m.lossyScale;
                obj.AddComponent<MeshFilter>().sharedMesh=b.mesh;
                var r=obj.AddComponent<MeshRenderer>();r.sharedMaterial=b.mat;
                r.motionVectorGenerationMode=MotionVectorGenerationMode.Camera;
                r.shadowCastingMode=ShadowCastingMode.On;
            }
        }
        public StaticSunCache(Camera camera,Transform geometry,bool dedicated=false){
            unified=dedicated;SnowAtlas=dedicated;
            eye=camera;
            if(!(GraphicsSettings.currentRenderPipeline is HDRenderPipelineAsset hdrp))return;
            foreach(var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)){
                if(!l.enabled||l.type!=LightType.Directional||l.shadows==LightShadows.None)continue;
                light=l.GetComponent<HDAdditionalLightData>();break;
            }
            if(!light)return;
            var settings=hdrp.currentPlatformRenderPipelineSettings;
            if(!unified&&!settings.hdShadowInitParams.allowDirectionalMixedCachedShadows){
                prior=QualitySettings.renderPipeline as HDRenderPipelineAsset;
                copy=Object.Instantiate(hdrp);copy.hideFlags=HideFlags.HideAndDontSave;
                settings.hdShadowInitParams.allowDirectionalMixedCachedShadows=true;
                copy.currentPlatformRenderPipelineSettings=settings;
                QualitySettings.renderPipeline=copy;
            }
            fixedParts=geometry.GetComponentsInChildren<Renderer>(true);
            wasStatic=new bool[fixedParts.Length];
            for(int i=0;i<fixedParts.Length;i++){wasStatic[i]=fixedParts[i].staticShadowCaster;fixedParts[i].staticShadowCaster=true;}
            oldMode=light.shadowUpdateMode;oldDynamic=light.alwaysDrawDynamicShadows;
            // The storm uses a single on-demand atlas for the hall and its
            // snow. Avoid an entire second atlas and pipeline asset clone.
            light.alwaysDrawDynamicShadows=!unified;
            light.shadowUpdateMode=ShadowUpdateMode.OnDemand;
        }
        public void Update(bool invalidate=false){
            if(!light)return;
            // HDRP compensates camera-relative translation in the cached
            // directional atlas. Bound the displacement per cascade instead
            // of invalidating every immutable caster on any camera motion.
            var settings=VolumeManager.instance.stack?.GetComponent<HDShadowSettings>();
            int count=settings==null?0:settings.cascadeShadowSplitCount.value;
            bool reset=invalidate||warmup>0||count!=splitCount||!projection.Equals(eye.nonJitteredProjectionMatrix)||
                !orientation.Equals(light.transform.rotation)||width!=eye.pixelWidth||height!=eye.pixelHeight;
            // Keep the entire atlas together when coverage changes slowly.
            // A cut, lens change or new light direction still redraws immediately.
            if(unified){
                var mode=SnowAtlas?ShadowUpdateMode.OnDemand:ShadowUpdateMode.EveryFrame;
                if(light.shadowUpdateMode!=mode){light.shadowUpdateMode=mode;reset=true;}
                if(!SnowAtlas)return;
            }else if(light.alwaysDrawDynamicShadows==SnowAtlas){
                light.alwaysDrawDynamicShadows=!SnowAtlas;
                reset=true;
            }
            if(SnowAtlas && Time.unscaledTimeAsDouble>=nextShadow){
                if(count>=1&&count<=4&&!reset)light.RequestSubShadowMapRendering(refreshSlice++%count);
                else reset=true;
                nextShadow=Time.unscaledTimeAsDouble+.46/Mathf.Max(1,count);
            }
            bool moved=!view.Equals(eye.worldToCameraMatrix);
            settled=moved?0:Math.Min(settled+1,4);
            if(pending&&settled==3)reset=true;
            if(warmup>0)warmup--;
            view=eye.worldToCameraMatrix;projection=eye.nonJitteredProjectionMatrix;
            orientation=light.transform.rotation;width=eye.pixelWidth;height=eye.pixelHeight;splitCount=count;
            if(count<1||count>4||eye.orthographic){if(reset||moved)light.RequestShadowMapRendering();return;}
            float far=Mathf.Min(eye.farClipPlane,settings.maxShadowDistance.value);
            var splits=settings.cascadeShadowSplits;
            float near=eye.nearClipPlane;
            float tan=Mathf.Tan(.5f*eye.fieldOfView*Mathf.Deg2Rad);
            for(int i=0;i<count;i++){
                float end=i+1==count?far:splits[i]*far;
                float halfWidth=tan*end*eye.aspect;
                float radius=Mathf.Sqrt(halfWidth*halfWidth+tan*tan*end*end);
                float centre=Mathf.Min(end,.5f*(end+near)*(1+tan*tan*(1+eye.aspect*eye.aspect)));
                Vector3 here=eye.transform.position+eye.transform.forward*centre;
                Vector3 delta=here-anchors[i];
                float guard=Mathf.Max(.01f,.052f*radius);
                if(reset||ranges[i]!=end||delta.sqrMagnitude>guard*guard){
                    anchors[i]=here;ranges[i]=end;
                    if(!reset)light.RequestSubShadowMapRendering(i);
                }
                near=end;
            }
            if(reset){light.RequestShadowMapRendering();pending=false;}
            else pending|=moved;
        }
        public void Dispose(){
            if(light){light.shadowUpdateMode=oldMode;light.alwaysDrawDynamicShadows=oldDynamic;}
            if(fixedParts!=null)for(int i=0;i<fixedParts.Length;i++)if(fixedParts[i])fixedParts[i].staticShadowCaster=wasStatic[i];
            if(copy){
                if(QualitySettings.renderPipeline==copy)QualitySettings.renderPipeline=prior;
                Object.Destroy(copy);
            }
        }
    }
}
