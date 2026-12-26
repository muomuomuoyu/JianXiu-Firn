using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.BlizzardV02
{
    public enum SnowReceiverKind { Auto, Ground, Stone, Wood, Tile, Vegetation }

    [DisallowMultipleComponent]
    public sealed class SnowReceiver : MonoBehaviour
    {
        public SnowReceiverKind kind;
        [Range(0,2)] public float receptivity=1;
        public LayerMask overheadMask=~0;
        [Tooltip("Check overhead static colliders when building this receiver's snow surface.")]
        public bool testOverhead=true;
        [Tooltip("Optional pre-subdivided snow proxy in the source renderer's local coordinates.")]
        public Mesh proxy;
        public Material snowMaterial;
        static int nextId;
        static readonly RaycastHit[] overheadHits=new RaycastHit[16];
        internal int SurfaceId { get; private set; }
        readonly Dictionary<Vector3Int,float> exposureCache=new();
        readonly List<SnowShellMesh.Lip> lips=new();
        MeshRenderer source,layer;
        Terrain terrain;
        MaterialPropertyBlock block;
        GameObject shell;
        Mesh generated;
        Material[] sourceMaterials;
        SnowReceiverKind resolved;
        int materialCount;
        float nextUpdate, estimatedEdge;

        public static SnowReceiver For(Collider c) => c ? c.GetComponentInParent<SnowReceiver>() : null;
        void Awake() { SurfaceId=++nextId; }
        void OnEnable() { nextUpdate=0; }
        void Start() { Build(); }
        void OnDisable()
        {
            if (shell) { shell.SetActive(false); Destroy(shell); }
            if (generated) Destroy(generated);
            layer=null; shell=null; generated=null; exposureCache.Clear(); lips.Clear();
        }
        void LateUpdate()
        {
            if (Time.unscaledTime<nextUpdate) return;
            nextUpdate=Time.unscaledTime+.26f+(SurfaceId%8)*.009f;
            if (!layer) { Build(); return; }
            var m=WeatherManager.Active;
            layer.enabled=m && m.Profile && m.Accumulation>.001f && (source ? source.enabled : terrain && terrain.drawHeightmap);
            if (!layer.enabled) return;
            // Thin overlays have almost the same distant shadow as their existing base renderer.
            // Reserve a second shadow draw for nearby raised silhouettes and upper decks.
            float shadowReach=m.Quality==2 ? 15f : 7f;
            bool cast=m.Quality>0 && resolved!=SnowReceiverKind.Ground &&
                layer.bounds.SqrDistance(m.Focus.position)<shadowReach*shadowReach;
            layer.shadowCastingMode=cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
            Configure(m);
        }
        public SnowReceiverKind ResolveKind()
        {
            if (kind!=SnowReceiverKind.Auto) return kind;
            if (GetComponent<Terrain>()) return SnowReceiverKind.Ground;
            var r=GetComponent<MeshRenderer>();
            string label=(name+" "+(r && r.sharedMaterial ? r.sharedMaterial.name : "")).ToLowerInvariant();
            if (Contains(label,"leaf","pine","needle","grass","foliage","树叶","针叶","植被")) return SnowReceiverKind.Vegetation;
            if (Contains(label,"roof","tile","ridge","屋顶","瓦","脊")) return SnowReceiverKind.Tile;
            if (Contains(label,"wood","timber","trunk","bark","木","梁","柱")) return SnowReceiverKind.Wood;
            if (Contains(label,"floor","ground","terrain","road","地","路")) return SnowReceiverKind.Ground;
            return SnowReceiverKind.Stone;
        }
        static bool Contains(string text,params string[] fragments)
        {
            foreach (var f in fragments) if (text.Contains(f)) return true;
            return false;
        }
        float Retention => receptivity*(resolved==SnowReceiverKind.Wood ? .66f :
            resolved==SnowReceiverKind.Tile ? .82f : resolved==SnowReceiverKind.Vegetation ? .52f : 1f);
        float Adhesion => resolved==SnowReceiverKind.Wood ? .10f :
            resolved==SnowReceiverKind.Stone ? .145f : resolved==SnowReceiverKind.Vegetation ? .12f : .042f;
        void Build()
        {
            var manager=WeatherManager.Active;
            if (!isActiveAndEnabled || layer || !manager || !manager.Profile) return;
            source=GetComponent<MeshRenderer>(); terrain=GetComponent<Terrain>();
            Mesh sourceMesh=proxy;
            if (!sourceMesh && TryGetComponent<MeshFilter>(out var filter)) sourceMesh=filter.sharedMesh;
            if ((!source || !sourceMesh) && (!terrain || !terrain.terrainData)) return;
            var material=snowMaterial ? snowMaterial : Resources.Load<Material>("PassV02/TJ_SnowLayer");
            if (!material) return;
            resolved=ResolveKind();
            var mesh=sourceMesh;
            if (terrain) generated=SnowShellMesh.FromTerrain(terrain,VertexExposure);
            else if (sourceMesh.isReadable) generated=SnowShellMesh.FromMesh(sourceMesh,transform,VertexExposure,lips,
                resolved!=SnowReceiverKind.Ground && resolved!=SnowReceiverKind.Vegetation,resolved==SnowReceiverKind.Ground);
            if (generated) mesh=generated;
            if (!mesh) return;
            shell=new GameObject("Snow layer") { layer=gameObject.layer,hideFlags=HideFlags.DontSave };
            shell.transform.SetParent(transform,false);
            shell.AddComponent<MeshFilter>().sharedMesh=mesh;
            layer=shell.AddComponent<MeshRenderer>();
            materialCount=mesh.subMeshCount;
            var materials=new Material[materialCount];
            Array.Fill(materials,material);
            layer.sharedMaterials=materials;
            float footprintArea=layer.bounds.size.x*layer.bounds.size.z;
            estimatedEdge=Mathf.Clamp(Mathf.Sqrt(footprintArea/Mathf.Max(1,mesh.vertexCount)) * 1.65f,.06f,1.3f);
            sourceMaterials=source ? source.sharedMaterials : Array.Empty<Material>();
            if (source) layer.renderingLayerMask=source.renderingLayerMask;
            layer.localBounds=new Bounds(mesh.bounds.center,mesh.bounds.size+Vector3.Scale(Vector3.one*.5f,
                new Vector3(1/Mathf.Max(.001f,Mathf.Abs(transform.lossyScale.x)),1/Mathf.Max(.001f,Mathf.Abs(transform.lossyScale.y)),1/Mathf.Max(.001f,Mathf.Abs(transform.lossyScale.z)))));
            block=new MaterialPropertyBlock();
            Configure(manager);
        }
        // A shared position cache keeps roof checks out of the particle and render loops.
        internal float Overhead(Vector3 p)
        {
            if (!testOverhead) return 1f;
            Vector3Int key=new(Mathf.RoundToInt(p.x*2),Mathf.RoundToInt(p.y*8),Mathf.RoundToInt(p.z*2));
            if (exposureCache.TryGetValue(key,out float value)) return value;
            value=1;
            int count=Physics.RaycastNonAlloc(p+Vector3.up*.04f,Vector3.up,overheadHits,60,overheadMask,QueryTriggerInteraction.Ignore);
            for (int i=0;i<count;i++)
            {
                var hit=overheadHits[i];
                if (hit.rigidbody || hit.collider is CharacterController) continue;
                value=.025f; break;
            }
            if (exposureCache.Count<32000) exposureCache.Add(key,value);
            return value;
        }
        float VertexExposure(Vector3 p) => Overhead(p)*WeatherManager.Active.ExposureAt(p+Vector3.up*.05f);
        public void RefreshShelter()
        {
            OnDisable(); if (isActiveAndEnabled) Build();
        }
        void Configure(WeatherManager m)
        {
            Vector3 centre=layer.bounds.center;
            var wind=m.WindAt(centre);
            block.SetVector("_TJSnowLocalWind",wind);
            block.SetFloat("_TJSnowReceiver",(float)SurfaceId);
            block.SetFloat("_TJSnowRetention",Retention);
            block.SetFloat("_TJSnowAdhesion",Adhesion);
            block.SetFloat("_TJSnowEdge",estimatedEdge);
            block.SetFloat("_TJDepositKind",(int)resolved);
            block.SetFloat("_TJGroundEdges",generated && source && resolved==SnowReceiverKind.Ground ? 1f : 0f);
            float angle=m.Profile.windYaw*Mathf.Deg2Rad;
            block.SetVector("_TJDepositWind",new Vector4(Mathf.Sin(angle),Mathf.Cos(angle),Mathf.Clamp01(m.Profile.windSpeed/16f),0));
            block.SetFloat("_TJSnowUseBaked",generated ? 1f : 0f);
            block.SetFloat("_TJSnowFallbackExposure",generated ? 1f : Overhead(new Vector3(centre.x,layer.bounds.max.y,centre.z)));
            // Readable geometry carries both shelter masks per vertex, including wide multi-room meshes.
            block.SetFloat("_TJSnowExposure",generated ? 1f : m.ExposureAt(new Vector3(centre.x,layer.bounds.max.y+.06f,centre.z)));
            for (int i=0;i<materialCount;i++)
            {
                var src=i<sourceMaterials.Length ? sourceMaterials[i] : null;
                string property=src && src.HasProperty("_BaseColorMap") ? "_BaseColorMap" : "_MainTex";
                bool cutout=src && src.HasProperty(property) &&
                    (src.IsKeywordEnabled("_ALPHATEST_ON") || (src.HasProperty("_AlphaCutoffEnable") && src.GetFloat("_AlphaCutoffEnable")>.5f));
                block.SetFloat("_TJAlphaThreshold",cutout ? (src.HasProperty("_AlphaCutoff") ? src.GetFloat("_AlphaCutoff") : .5f) : -1f);
                if (cutout)
                {
                    var texture=src.GetTexture(property);
                    block.SetTexture("_TJAlphaMask",texture ? texture : Texture2D.whiteTexture);
                    var scale=src.GetTextureScale(property); var offset=src.GetTextureOffset(property);
                    block.SetVector("_TJAlphaST",new Vector4(scale.x,scale.y,offset.x,offset.y));
                }
                layer.SetPropertyBlock(block,i);
            }
        }
        internal float BaseDepth(Vector3 point,Vector3 normal)
        {
            var m=WeatherManager.Active;
            if (!m || !m.Profile || !isActiveAndEnabled || normal.y<.18f) return 0;
            float exposure=Overhead(point)*m.ExposureAt(point+normal*.05f);
            Vector3 w=m.WindAt(point);
            float drift=Mathf.Clamp01(w.magnitude/24f)*(-Vector3.Dot(normal,w.normalized));
            float slope=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.08f,.86f,normal.y+drift*.13f));
            float adhesion=Adhesion*Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.25f,.04f,normal.y))*Mathf.Clamp01(.6f+drift);
            float amount=m.Accumulation*Retention*exposure*(slope+adhesion);
            var uv=new Vector2(point.x+.37f*point.y,point.z+.23f*point.y);
            float angle=m.Profile.windYaw*Mathf.Deg2Rad;
            Vector2 axis=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
            if(resolved==SnowReceiverKind.Tile)
            {
                float patch=.72f*Noise(uv*1.1f)+.28f*Noise(uv*4.3f);
                float windFace=Mathf.Clamp01(-Vector2.Dot(new Vector2(normal.x,normal.z),axis));
                float scour=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.42f,.77f,.61f*patch+.66f*windFace+.15f*(1-normal.y)));
                amount*=1-.94f*scour*Mathf.Clamp01(m.Profile.windSpeed/16f);
            }
            float edge=.025f+.35f*(.7f*Noise(uv*1.6f)+.3f*Noise(uv*8));
            if (amount<edge) return 0;
            var oriented=new Vector2(Vector2.Dot(uv,axis),Vector2.Dot(uv,new Vector2(-axis.y,axis.x)));
            float basin=Noise(Vector2.Scale(oriented,new Vector2(.48f,1.52f)));
            float phase=oriented.y*8.3f+2.7f*Noise(Vector2.Scale(oriented,new Vector2(.67f,1.7f)))+.8f*Mathf.Sin(oriented.x*1.12f);
            float ridge=.5f+.5f*Mathf.Cos(phase);
            float deposits=.69f+.51f*basin+.25f*ridge*ridge*(.28f+.72f*basin)*Mathf.Clamp01(m.Profile.windSpeed/16f);
            float lip=1f;
            if(lips.Count>0)
            {
                float d=SnowShellMesh.DistanceFromLip(point,lips);
                float taper=resolved==SnowReceiverKind.Wood ? .56f : .41f;
                lip-=taper*(1-Mathf.SmoothStep(0,1,Mathf.Clamp01(d/.84f)))*(.67f+.33f*Noise(new Vector2(point.x,point.z)*4.9f));
            }
            return Mathf.Max(0,m.Profile.thickness)*Mathf.Clamp01(amount)*deposits*lip;
        }
        // Same deterministic world-space edge breakup as TJ_SnowShading.hlsl for contact rejection.
        static float Hash(float x,float y)
        {
            unchecked
            {
                uint h=(uint)(int)x*0x8da6b343u ^ (uint)(int)y*0xd8163841u;
                h^=h>>16; h*=0x7feb352du; h^=h>>15;
                return (h & 0x00ffffffu)*(1f/16777216f);
            }
        }
        static float Noise(Vector2 uv)
        {
            float x=Mathf.Floor(uv.x),y=Mathf.Floor(uv.y);
            float u=Mathf.SmoothStep(0,1,uv.x-x),v=Mathf.SmoothStep(0,1,uv.y-y);
            return Mathf.Lerp(Mathf.Lerp(Hash(x,y),Hash(x+1,y),u),Mathf.Lerp(Hash(x,y+1),Hash(x+1,y+1),u),v);
        }
        public bool TryDepth(Vector3 point,Vector3 normal,out float metres)
        {
            metres=BaseDepth(point,normal);
            var state=SnowSurfaceSystem.Active;
            if (metres>0 && state)
            {
                var v=state.SampleState(this,point);
                metres*=Mathf.Max(0,1-.97f*v.x-v.w)+.43f*v.z;
            }
            return metres>.001f;
        }
    }
}
