using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using TianJian.SnowLabV3;

namespace JianXiu.R16 {
    // Background only. No cells added to the 104 measurement domain.
    internal sealed class ValleySetting {
        readonly Mesh mesh;
        readonly Material mat;
        readonly Texture2D albedo;
        readonly MeshRenderer terrain;
        readonly Mesh stems;
        readonly Material bark;
        readonly Texture2D barkGrain;
        static Texture2D BarkGrain(){
            const int n=256;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,true,true){name="云杉 · 树皮裂隙",filterMode=FilterMode.Trilinear,anisoLevel=4};
            var src=new Color32[n*n];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                float u=(float)x/n,v=(float)y/n;
                float coarse=Mathf.PerlinNoise(6*u+42,3*v+37);
                float furrow=Mathf.PerlinNoise(49*u+2.7f*coarse,8*v);
                float fibre=Mathf.PerlinNoise(122*u+coarse,48*v);
                float gap=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.30f,.56f,furrow));
                float a=.12f+.37f*gap+.29f*coarse+.27f*fibre;
                src[n*y+x]=new Color(a,a*(.83f+.23f*coarse),a*(.74f+.3f*fibre),1);
            }
            tex.SetPixels32(src);tex.Apply(true,true);return tex;
        }
        internal readonly CanopySnow Canopy;
        internal static float Fold(float x,float z){
            float d=Mathf.Max(Mathf.Abs(x)-15.15f,Mathf.Abs(z)-13.65f);
            if(d<-3.6f)return -.16f;
            float k=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,16,d));
            float basin=WeatherBasin.Height(x,z);
            float r=Mathf.Sqrt(x*x+z*z);
            float n=Mathf.PerlinNoise(x*.049f+10.2f,z*.052f+32.7f);
            float spine=0,rough=1,frequency=.021f;
            for(int j=0;j<5;j++){
                float h=1-Mathf.Abs(2*Mathf.PerlinNoise(110+x*frequency,90+z*frequency)-1);
                spine+=h*h*rough;
                rough*=.48f;frequency*=2.13f;
            }
            float ridges=Mathf.SmoothStep(0,1,Mathf.InverseLerp(27f,82f,r+9*Mathf.Sin(z*.1f)));
            float range=Mathf.SmoothStep(0,1,Mathf.InverseLerp(30,99,r));
            float crag=0;
            float qx=.053f*x+1.6f*n,qz=.047f*z+.75f*n;
            for(int j=0;j<4;j++){
                float flake=1-Mathf.Abs(2*Mathf.PerlinNoise(qx+180,qz+320)-1);
                crag+=Mathf.Pow(flake,3)*Mathf.Pow(.48f,j);
                float prev=qx;qx=1.86f*qx+.73f*qz;qz=1.86f*qz-.73f*prev;
            }
            float transverse=.78f*x+.63f*z;
            float bedding=.13f*x-.15f*z;
            float facets=Mathf.PerlinNoise(.32f*transverse+.8f*n,.83f*bedding+spine);
            float spur=(Mathf.Abs(facets-.46f)-.15f)*2.1f;
            float rise=ridges*(spur+1.64f*crag)+ridges*(9.5f*spine+6*n+2)+range*(4.4f*crag+6.5f*spine);
            float drift=1.6f*Mathf.PerlinNoise(.23f*x+8,.29f*z+64)+
                        .66f*Mathf.PerlinNoise(.75f*x+55,.57f*z+23);
            float apron=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-1.22f,.66f,d+drift));
            float roll=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-1.5f,1.7f,d+.54f*drift));
            float bank=Mathf.Exp(-.12f*(d-1.6f)*(d-1.6f))*(.10f+.40f*Mathf.PerlinNoise(.4f*x+20,.43f*z+45));
            return -.16f+.168f*apron+roll*(.017f+bank)+
                k*(basin*.61f+rise+1.6f*(n-.5f))+
                roll*.14f*(Mathf.PerlinNoise(.99f*x+.48f*z,.52f*z+18)-.51f)+
                ridges*.91f*(Mathf.PerlinNoise(.64f*transverse,2.4f*bedding+spine)-.48f);
        }
        public ValleySetting(Transform parent,Shader basis,JianXiu.Snow.SnowRegion weather){
            const int n=401;
            var v=new Vector3[n*n];
            var uv=new Vector2[n*n];
            var tris=new int[(n-1)*(n-1)*6];
            float Warp(int i){float t=i*2f/(n-1)-1;return 43*t+116*t*t*t;}
            int f=0;
            for(int j=0;j<n;j++)for(int i=0;i<n;i++){
                int k=j*n+i;
                float x=Warp(i),z=Warp(j);
                v[k]=new Vector3(x,Fold(x,z),z);
                uv[k]=new Vector2((i+.5f)/n,(j+.5f)/n);
                if(i==0||j==0)continue;
                tris[f++]=k-n-1;tris[f++]=k-1;tris[f++]=k;
                tris[f++]=k-n-1;tris[f++]=k;tris[f++]=k-n;
            }
            mesh=new Mesh{name="V03 · 谷地与远山",indexFormat=IndexFormat.UInt32,vertices=v,triangles=tris,uv=uv};
            mesh.RecalculateNormals();
            mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            var bounds=mesh.bounds;bounds.Expand(new Vector3(0,20,0));mesh.bounds=bounds;
            var normals=mesh.normals;
            // CanopySnow uses the raw GPU stream and the original survey array.
            mesh.UploadMeshData(true);
            var crowns=new System.Collections.Generic.List<Vector3>();
            var trees=new System.Collections.Generic.List<Vector4>();
            // The simulation reads the survey points, never a drawable
            // copy of the input crown. Keep only the finished bark mesh.
            (stems,_)=WeatherBasin.BuildForest(new System.Random(317942),830,Fold,true,trees,crowns);
            stems.UploadMeshData(true);
            // Bake soft canopy occlusion into the distant ground once.
            float[] axis=new float[n],shade=new float[n*n];
            for(int j=0;j<n;j++)axis[j]=Warp(j);
            int First(float x){
                int i=System.Array.BinarySearch(axis,x);
                return i<0?~i:i;
            }
            foreach(var tree in trees){
                float radius=tree.w*.43f;
                int right=First(tree.x+radius),end=First(tree.z+radius);
                for(int j=First(tree.z-radius);j<end;j++)
                    for(int i=First(tree.x-radius);i<right;i++){
                        var delta=new Vector2(axis[i]-tree.x,axis[j]-tree.z);
                        float q=delta.sqrMagnitude/(radius*radius);
                        shade[j*n+i]+=.68f*Mathf.Exp(-3.9f*q)+.25f*Mathf.Exp(-28*q);
                    }
            }
            var pixels=new Color32[n*n];
            for(int i=0;i<v.Length;i++){
                var p=v[i];
                float noise=Mathf.PerlinNoise(p.x*.62f,p.z*.51f);
                float pack=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,.85f,normals[i].y+noise*.26f-.12f));
                float ao=Mathf.Exp(-shade[i]);
                var baseColor=Color.Lerp(new Color(.115f,.135f,.16f),new Color(.78f,.84f,.90f),pack)*(.84f+.16f*noise);
                pixels[i]=baseColor*Color.Lerp(new Color(.17f,.23f,.31f),Color.white,ao);
            }
            albedo=new Texture2D(n,n,TextureFormat.RGBA32,true,true){wrapMode=TextureWrapMode.Clamp,anisoLevel=4};
            albedo.SetPixels32(pixels);albedo.Apply(true,true);
            mat=new Material(basis);
            mat.SetColor("_BaseColor",Color.white);
            mountain=MountainMaps.Bake(albedo,v,normals,n);
            mat.SetTexture("_BaseColorMap",mountain);
            mat.SetFloat("_Smoothness",.23f);
            mat.SetFloat("_Metallic",0);
            HDMaterial.ValidateMaterial(mat);
            var go=new GameObject(mesh.name);
            go.transform.SetParent(parent,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            terrain=go.AddComponent<MeshRenderer>();
            terrain.sharedMaterial=mat;
            terrain.shadowCastingMode=ShadowCastingMode.Off;
            Material Surface(Color tint){
                var m=new Material(basis);
                m.SetColor("_BaseColor",tint);m.SetFloat("_Smoothness",.19f);
                HDMaterial.ValidateMaterial(m);
                return m;
            }
            bark=Surface(new Color(.335f,.265f,.205f));
            barkGrain=BarkGrain();bark.SetTexture("_BaseColorMap",barkGrain);
            HDMaterial.ValidateMaterial(bark);
            Canopy=new CanopySnow(crowns.ToArray(),basis,trees.ToArray(),mesh,v,axis,mountain,mat,weather);
            MeshRenderer Draw(string label,Mesh shape,params Material[] materials){
                var holder=new GameObject(label);
                holder.transform.SetParent(go.transform,false);
                holder.AddComponent<MeshFilter>().sharedMesh=shape;
                var renderer=holder.AddComponent<MeshRenderer>();
                renderer.sharedMaterials=materials;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                return renderer;
            }
            Draw("云杉",stems,bark);
            Material[] CrownPasses(Mesh m){
                var passes=new Material[m.subMeshCount];
                System.Array.Fill(passes,Canopy.Surface);
                return passes;
            }
            Draw("云杉 · 风雪枝冠",Canopy.Shape,CrownPasses(Canopy.Shape));
            Canopy.SprayRenderer=Draw("云杉 · 梢叶与雪团",Canopy.Sprays,CrownPasses(Canopy.Sprays));
            Canopy.SprayRenderer.shadowCastingMode=ShadowCastingMode.On;
            Canopy.SprayRenderer.enabled=false;
            Canopy.needles.Attach(go.transform);
        }
        public void Show(bool value){if(terrain&&terrain.gameObject.activeSelf!=value)terrain.gameObject.SetActive(value);}
        public void Present(Camera camera,bool wet,float blend){
            if(terrain.gameObject.activeInHierarchy)Canopy.Present(camera,wet,blend);
        }
        readonly RenderTexture mountain;
        public void Dispose(){
            mountain.Release();Object.Destroy(mountain);
            if(terrain)Object.Destroy(terrain.gameObject);
            Object.Destroy(mesh);Object.Destroy(mat);Object.Destroy(albedo);
            Object.Destroy(barkGrain);Object.Destroy(stems);Object.Destroy(bark);Canopy.Dispose();
        }
    }
}
