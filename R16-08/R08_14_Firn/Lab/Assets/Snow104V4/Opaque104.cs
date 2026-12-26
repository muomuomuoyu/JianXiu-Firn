using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104{
    // This isolated viewer has a rigid, non-animated ABB, fixed sky/exposure and
    // a single daylight source. Reuse only its opaque attachments before fog.
    // Snow, weather, fog integration, transparency and post FX run every frame.
    internal sealed class Opaque104 : IDisposable{
        public const int Layer=30;
        readonly Camera eye;
        readonly GameObject root;
        readonly int mask;
        readonly Pass depth,color;
        Matrix4x4 view,projection;
        int width,height,stable;
        Color light;
        Quaternion rotation;
        RenderTexture target;
        public bool reuse {get;private set;}
        public bool enabled=true;
        [Serializable] sealed class Pass:CustomPass{
            [NonSerialized] public Opaque104 owner;
            public bool early;
            RenderTexture texture;
            public int captured=-100;
            public void Release(){
                if(texture){texture.Release();Object.Destroy(texture);texture=null;}
                captured=-100;
            }
            protected override void Cleanup()=>Release();
            protected override void Execute(CustomPassContext ctx){
                if(owner==null||ctx.hdCamera.camera!=owner.eye||owner.stable<1)return;
                var src=(early?ctx.cameraDepthBuffer:ctx.cameraColorBuffer).rt;
                if(!src)return;
                if(texture&&(texture.width!=src.width||texture.height!=src.height||texture.graphicsFormat!=src.graphicsFormat))Release();
                if(owner.reuse&&texture){
                    ctx.cmd.CopyTexture(texture,src);
                }else{
                    if(!texture){
                        texture=new RenderTexture(src.descriptor){name=name,hideFlags=HideFlags.HideAndDontSave};
                        if(!texture.Create()){Release();owner.enabled=false;return;}
                    }
                    ctx.cmd.CopyTexture(src,texture);
                }
                captured=Time.frameCount;
            }
        }
        Pass NewPass(bool early){
            var vol=root.AddComponent<CustomPassVolume>();vol.isGlobal=true;
            vol.injectionPoint=early?CustomPassInjectionPoint.AfterOpaqueDepthAndNormal:CustomPassInjectionPoint.AfterOpaqueAndSky;
            var pass=new Pass{owner=this,early=early,name=early?"104 static depth":"104 opaque before fog",
                targetColorBuffer=CustomPass.TargetBuffer.None,targetDepthBuffer=CustomPass.TargetBuffer.None};
            vol.customPasses.Add(pass);return pass;
        }
        public Opaque104(Camera camera){
            eye=camera;mask=eye.cullingMask;
            root=new GameObject("104 opaque reuse"){hideFlags=HideFlags.HideAndDontSave};
            depth=NewPass(true);color=NewPass(false);
        }
        public void Update(bool active,Light sun){
            var c=sun?sun.color*sun.intensity:Color.black;
            var r=sun?sun.transform.rotation:Quaternion.identity;
            if(!enabled||!active||!sun||!sun.isActiveAndEnabled||view!=eye.worldToCameraMatrix||
                projection!=eye.projectionMatrix||width!=eye.pixelWidth||height!=eye.pixelHeight||
                light!=c||rotation!=r||target!=eye.targetTexture){
                stable=0;view=eye.worldToCameraMatrix;projection=eye.projectionMatrix;
                width=eye.pixelWidth;height=eye.pixelHeight;target=eye.targetTexture;rotation=r;light=c;
            }else stable++;
            reuse=stable>=3&&depth.captured==Time.frameCount-1&&color.captured==Time.frameCount-1;
            eye.cullingMask=reuse?mask&~(1<<Layer):mask;
        }
        public void Dispose(){
            if(eye)eye.cullingMask=mask;
            depth.Release();color.Release();Object.Destroy(root);
        }
    }
}