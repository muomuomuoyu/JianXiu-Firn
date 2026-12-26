using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object=UnityEngine.Object;

namespace JianXiu.Snow104 {
    // All maps are linear and tile in both directions. The grain, depressions
    // and roughness share a relief signal and use the mesh's authored UVs.
    internal sealed class WinterFinish {
        readonly List<Object> owned;
        readonly Family wood,rock;
        Family glaze;
        const int N=512;
        struct Family {public Texture2D tint,normal,mask,detail;}
        public WinterFinish(List<Object> objects){
            owned=objects;wood=Bake(false);rock=Bake(true);
        }
        // Weld matching positions solely for a curvature estimate. Preserve
        // split material/UV vertices and the authored silhouette at sharp edges.
        // Source reliefs can have a collapsed UV channel. Oblique local
        // projection keeps front faces, curled lips and side walls sampled
        // continuously across material splits. Never replace authored UVs.
        public static bool MapOrnament(Vector3[] p,Vector2[] uv){
            if(uv.Length<3)return false;
            for(int i=1;i<uv.Length;i++)if((uv[i]-uv[0]).sqrMagnitude>1e-10f)return false;
            for(int i=0;i<uv.Length;i++){
                var a=p[i];
                uv[i]=new Vector2(a.x+.37f*a.z,a.y-.22f*a.z)*.71f;
            }
            return true;
        }
        public void Carve(Mesh mesh,Vector3[] points,Vector3[] normals,int[][] faces){
            string label=mesh.name;
            bool clay=label.Contains("瓦当")||label.Contains("滴水");
            bool ridge=label.Contains("戗脊")||label.Contains("角梁");
            bool post=label.Contains("柱身")||label.Contains("鼓镜")||label.Contains("柱顶石");
            if(!clay&&!ridge&&!post)return;
            var weld=new Dictionary<Vector3Int,int>(points.Length);
            var ids=new int[points.Length];var dirs=new Vector3[points.Length];
            var centre=new Vector3[points.Length];var weights=new float[points.Length];
            for(int i=0;i<points.Length;i++){
                var key=Vector3Int.RoundToInt(points[i]*100000f);
                if(!weld.TryGetValue(key,out int a))weld[key]=a=i;
                ids[i]=a;
            }
            void Corner(int i,int j,int k){
                var a=points[j]-points[i];var b=points[k]-points[i];
                float la=a.magnitude,lb=b.magnitude;
                if(Mathf.Min(la,lb)<1e-6f)return;
                a/=la;b/=lb;
                int id=ids[i];var n=Vector3.Cross(a,b);
                float angle=Mathf.Atan2(n.magnitude,Vector3.Dot(a,b));
                if(Vector3.Dot(n,normals[i])<0)n=-n;
                dirs[id]+=n.normalized*angle;
                centre[id]+=a+b;weights[id]+=2;
            }
            foreach(var tr in faces)for(int j=0;j<tr.Length;j+=3){
                int a=tr[j],b=tr[j+1],c=tr[j+2];
                Corner(a,b,c);Corner(b,c,a);Corner(c,a,b);
            }
            for(int i=0;i<points.Length;i++){
                int k=ids[i];var n=dirs[k].normalized;
                float alignment=Vector3.Dot(n,normals[i]);
                if(alignment>.26f){
                    float blend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.36f,.966f,alignment));
                    normals[i]=Vector3.Lerp(normals[i],n,.16f+.79f*blend).normalized;
                }
                if(!post&&!clay&&weights[k]>0){
                    var curvature=centre[k]/weights[k];
                    // Retain the clay contact surface captured by the survey.
                    points[i]+=Vector3.ClampMagnitude(curvature,.52f)*.00135f;
                }
            }
            mesh.vertices=points;mesh.normals=normals;
        }
        static float Noise(float u,float v,int x,int y){
            float a=u*x+127,b=v*y+61;
            float dx=u*u*(3-2*u),dy=v*v*(3-2*v);
            return Mathf.Lerp(Mathf.Lerp(Mathf.PerlinNoise(a,b),Mathf.PerlinNoise(a-x,b),dx),
                              Mathf.Lerp(Mathf.PerlinNoise(a,b-y),Mathf.PerlinNoise(a-x,b-y),dx),dy);
        }
        Family Bake(bool stone,bool ceramic=false){
            var baseColor=new Color32[N*N];var mask=new Color32[N*N];
            var normal=new Color32[N*N];var detail=new Color32[N*N];
            var height=new float[N*N];
            for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                int k=y*N+x;float u=(float)x/N,v=(float)y/N;
                float macro=Noise(u,v,4,5),grain=Noise(u,v,stone?39:103,stone?36:4);
                float fleck=Noise(u,v,161,157);
                float value,smooth,pit;
                if(ceramic){
                    float bloom=Noise(u,v,13,16);
                    float ash=Noise(u,v,57,51);
                    float glazeFlow=Noise(u,v+.012f*macro,23,9);
                    pit=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((.32f-fleck)*6f));
                    float tarnish=Mathf.SmoothStep(0,1,Mathf.Clamp01(1.7f*(bloom-.38f)+.6f*(macro-.4f)));
                    float tone=.975f-.27f*tarnish+.23f*(ash-.5f)+.12f*(glazeFlow-.5f)-.22f*pit;
                    height[k]=.042f*ash+.023f*glazeFlow+.017f*bloom-.038f*pit;
                    smooth=.55f+.19f*(macro-.5f)-.21f*tarnish+.11f*(ash-.5f)-.14f*pit;
                    baseColor[k]=new Color(tone,tone*(1-.042f*tarnish),tone*(1-.087f*tarnish),1);
                }else if(stone){
                    float cross=Noise(u,v,5,13);
                    float vein=Mathf.Abs(Noise(u+.018f*(cross-.5f)*Mathf.Sin(6.283185f*u),v,10,8)-.48f);
                    float seam=1-Mathf.SmoothStep(0,1,Mathf.Clamp01(vein*22));
                    pit=Mathf.Clamp01((fleck-.63f)*4.7f);
                    float beds=Noise(u,v,6,37);
                    float mineral=.32f*(macro-.49f)+.35f*(grain-.49f)+.23f*(fleck-.49f)+.18f*(beds-.53f);
                    float flake=Mathf.SmoothStep(0,1,Mathf.Clamp01((fleck+.33f*grain-.84f)*9));
                    mineral+=.10f*(cross-.45f)+.14f*flake;
                    height[k]=.65f*mineral-.136f*pit+.052f*seam+.065f*flake;
                    smooth=.26f+.21f*(macro-.5f)-.13f*pit+.073f*seam;
                    value=.74f+mineral-.15f*pit+.12f*seam;
                    baseColor[k]=new Color(value*(.966f+.053f*grain),value,value*(1.025f-.043f*macro),1);
                }else{
                    float knot=Noise(u,v,7,3);
                    float warp=.036f*macro+.008f*Noise(u,v,18,3)+.024f*knot*knot;
                    float fiber=Mathf.Sin(6.283185f*(47*(u+warp)+grain*1.35f));
                    float streak=Noise(u,v,211,8);
                    float split=Mathf.Clamp01((.27f-streak)*7)*Mathf.Clamp01((.53f-knot)*7);
                    float pore=Mathf.Clamp01((grain-.6f)*5+.42f*split);
                    float worn=Mathf.Clamp01((.35f-macro+.24f*(grain-.5f))*4);
                    pit=Mathf.Clamp01(.60f*pore+.35f*worn);
                    float ray=Noise(u,v,59,2);
                    value=.78f+.23f*macro+.09f*(fleck-.5f)+.067f*fiber-.29f*pit+.23f*(ray-.5f);
                    value-=.165f*split+.052f*(.5f-streak);
                    height[k]=.032f*fiber+.069f*grain-.13f*pit+.04f*fleck-.09f*split;
                    smooth=.255f+.062f*fiber+.13f*macro-.21f*pit+.16f*(ray-.5f);
                    baseColor[k]=new Color(value,value*(.97f+.02f*grain),value*(.94f+.04f*macro),1);
                }
                mask[k]=new Color(0,1-.28f*pit,1,smooth);
            }
            for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                int i=y*N+x;
                float dx=height[y*N+((x+1)%N)]-height[y*N+((x+N-1)%N)];
                float dy=height[((y+1)%N)*N+x]-height[((y+N-1)%N)*N+x];
                var q=new Vector3(-dx,-dy,1).normalized;
                normal[i]=new Color(1,.5f+q.y*.5f,1,.5f+q.x*.5f);
                detail[i]=new Color(Mathf.Clamp01(.5f+height[i]-.033f),.5f+.5f*q.y,.5f+height[i]*.32f,.5f+.5f*q.x);
            }
            Texture2D Map(Color32[] map,string suffix){
                var tex=new Texture2D(N,N,TextureFormat.RGBA32,true,true){
                    name=(ceramic?"窑釉":stone?"细粒青石":"旧漆木作")+suffix,anisoLevel=4,filterMode=FilterMode.Trilinear};
                tex.SetPixels32(map);tex.Apply(true,true);owned.Add(tex);return tex;
            }
            return new Family{tint=Map(baseColor," 色"),normal=Map(normal," 法线"),mask=Map(mask," 遮蔽与光泽"),detail=Map(detail," 微表面")};
        }
        public static bool Grain(string name)=>!name.Contains("金")&&(name.Contains("退朱")||name.Contains("青黛")||name.Contains("栗壳木")||name.Contains("褐木"));
        public static bool Stone(string name)=>name.Contains("石");
        public Material Original(Material source,int kind){
            if(kind==3)return source;
            var m=new Material(source){hideFlags=HideFlags.HideAndDontSave};
            m.SetTexture("_DetailMap",wood.detail);
            m.SetTextureScale("_DetailMap",new Vector2(1.33f,1.13f));
            m.SetFloat("_DetailAlbedoScale",.85f);m.SetFloat("_DetailNormalScale",1.14f);
            m.SetFloat("_DetailSmoothnessScale",.58f);
            HDMaterial.ValidateMaterial(m);owned.Add(m);return m;
        }
        public void ApplyGlaze(Material m,bool gold){
            if(!glaze.tint)glaze=Bake(false,true);
            m.SetTexture("_BaseColorMap",glaze.tint);
            m.SetTexture("_NormalMap",glaze.normal);
            m.SetTexture("_MaskMap",glaze.mask);
            m.SetFloat("_NormalScale",.8f);
            m.SetFloat("_MetallicRemapMin",gold?.48f:0f);
            m.SetFloat("_MetallicRemapMax",gold?.75f:.06f);
            m.SetFloat("_SmoothnessRemapMin",.17f);
            m.SetFloat("_SmoothnessRemapMax",.87f);
            m.SetFloat("_AORemapMin",.55f);
            m.SetFloat("_AORemapMax",1);
        }
        // The exporter emits one zero UV triplet for unmapped stone faces.
        // Mark only those vertices that do not participate in an authored
        // triangle. Project in a continuous oblique frame across bevels.
        public static int StoneFrame(System.Span<float> data,int stride,int start,int[] faces){
            var blank=new byte[data.Length/stride];
            for(int t=0;t<faces.Length;t+=3){
                int a=faces[t],b=faces[t+1],c=faces[t+2];
                int x=a*stride+start,y=b*stride+start,z=c*stride+start;
                byte kind=(byte)((data[x]==0&&data[x+1]==0&&data[y]==0&&data[y+1]==0&&data[z]==0&&data[z+1]==0)?1:2);
                blank[a]|=kind;blank[b]|=kind;blank[c]|=kind;
            }
            int count=0;
            for(int q=0;q<blank.Length;q++)if(blank[q]==1){
                int i=q*stride;
                var st=StonePoint(new Vector3(data[i],data[i+1],data[i+2]));
                data[i+start]=st.x;data[i+start+1]=st.y;count++;
            }
            return count;
        }
        static Vector2 StonePoint(Vector3 p)=>new Vector2(.76f*p.x+.83f*p.z,.94f*p.y+.47f*p.x-.50f*p.z);
        public static int StoneFrame(Vector3[] p,Vector2[] uv,int[][] groups,Material[] mats,int[] types){
            if(!System.Array.Exists(mats,m=>Stone(m.name)))return 0;
            var blank=new byte[uv.Length];
            for(int k=0;k<groups.Length;k++){
                var faces=groups[k];bool stone=types[k]<0&&Stone(mats[k].name);
                for(int t=0;t<faces.Length;t+=3){
                    int a=faces[t],b=faces[t+1],c=faces[t+2];
                    byte kind=(byte)((stone&&uv[a].sqrMagnitude==0&&uv[b].sqrMagnitude==0&&uv[c].sqrMagnitude==0)?1:2);
                    blank[a]|=kind;blank[b]|=kind;blank[c]|=kind;
                }
            }
            int count=0;
            for(int i=0;i<blank.Length;i++)if(blank[i]==1){uv[i]=StonePoint(p[i]);count++;}
            return count;
        }
        public void Apply(Material m,bool stone){
            var layer=stone?rock:wood;
            m.SetTexture("_BaseColorMap",layer.tint);
            m.SetTexture("_MaskMap",layer.mask);
            m.SetTexture("_NormalMap",layer.normal);
            m.SetFloat("_NormalScale",stone?1.22f:1.04f);
            m.SetFloat("_SmoothnessRemapMin",.055f);
            m.SetFloat("_SmoothnessRemapMax",.94f);
            m.SetFloat("_AORemapMin",.2f);m.SetFloat("_AORemapMax",1);
            HDMaterial.ValidateMaterial(m);
        }
    }
}