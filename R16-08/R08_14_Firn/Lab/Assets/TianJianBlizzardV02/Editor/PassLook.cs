using UnityEditor;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02.Editor
{
    // Static set dressing for the mountain-pass test scene. The weather prefab is terrain independent.
    internal static class PassLook
    {
        const string GroupName="Snowbound valley";
        const string Panorama=BlizzardLabAssets.Data+"/Cloud ceiling panorama.exr";

        public static void Apply()
        {
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=BlizzardLabAssets.ScenePath || Application.isPlaying) return;
            Transform catchment=null;
            Volume skyVolume=null;
            foreach(var root in scene.GetRootGameObjects())
            {
                if(root.name=="Alpine catchment") catchment=root.transform;
                if(root.name=="Winter sky and exposure") skyVolume=root.GetComponent<Volume>();
            }
            if(!catchment || !skyVolume || !skyVolume.sharedProfile) return;
            var group=catchment.Find(GroupName);
            var current=AssetDatabase.LoadAssetAtPath<Cubemap>(Panorama);
            if(group && current && skyVolume.sharedProfile.TryGet<HDRISky>(out var previous) &&
                previous.hdriSky.value==current && group.Find("High divide").localScale.y<.59f) return;
            if(!group)
            {
                group=new GameObject(GroupName).transform;
                group.SetParent(catchment,false);
                for(int i=0;i<3;i++) MakeRange(group,i);
                BatchShelteredFir(catchment,group);
                for(int i=0;i<catchment.childCount;i++)
                {
                    var child=catchment.GetChild(i);
                    if(child.name=="Distant ridge") child.gameObject.SetActive(false);
                }
            }
            group.Find("Cirque walls").localScale=new Vector3(1,.67f,1);
            group.Find("Glacial arêtes").localScale=new Vector3(1,.62f,1);
            group.Find("High divide").localScale=new Vector3(1,.57f,1);
            SetSky(skyVolume.sharedProfile);
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            EditorSceneManager.SaveScene(scene);
        }

        static void BatchShelteredFir(Transform source,Transform parent)
        {
            // Only unmanaged backdrop trees, partitioned by valley quadrant for coarse frustum culling.
            var quadrants=new List<MeshFilter>[4];
            for(int i=0;i<source.childCount;i++)
            {
                var tree=source.GetChild(i);
                if(tree.name!="Rime pine" || tree.GetComponent<BlizzardVegetation>() || tree.GetComponent<SnowReceiver>()) continue;
                var filter=tree.GetComponent<MeshFilter>();
                if(!filter || !filter.sharedMesh) continue;
                int id=(tree.position.x>0?1:0)+(tree.position.z>12?2:0);
                (quadrants[id]??=new List<MeshFilter>()).Add(filter);
            }
            for(int q=0;q<quadrants.Length;q++)
            {
                var trees=quadrants[q];
                if(trees==null) continue;
                var mats=trees[0].GetComponent<MeshRenderer>().sharedMaterials;
                for(int slot=0;slot<mats.Length;slot++)
                {
                    var combine=new CombineInstance[trees.Count];
                    for(int i=0;i<trees.Count;i++)
                        combine[i]=new CombineInstance{mesh=trees[i].sharedMesh,subMeshIndex=slot,
                            transform=parent.worldToLocalMatrix*trees[i].transform.localToWorldMatrix};
                    var combined=new Mesh{indexFormat=IndexFormat.UInt32};
                    combined.CombineMeshes(combine,true,true);
                    string name="Fir stand "+q+" layer "+slot;
                    var chunk=new GameObject(name); chunk.transform.SetParent(parent,false);
                    chunk.AddComponent<MeshFilter>().sharedMesh=BlizzardLabAssets.Save(combined,name+".asset");
                    var renderer=chunk.AddComponent<MeshRenderer>(); renderer.sharedMaterial=mats[slot];
                    renderer.shadowCastingMode=ShadowCastingMode.Off;
                }
                foreach(var tree in trees) tree.GetComponent<MeshRenderer>().enabled=false;
            }
        }

        static float N(float x,float y) => Mathf.PerlinNoise(x+42.36f,y+81.74f);
        static float Fbm(float x,float y)
        {
            return .55f*N(x,y)+.26f*N(x*2.08f+y*.14f,y*2.03f-x*.16f)+
                   .13f*N(x*4.25f,y*4.15f)+.06f*N(x*8.74f,y*8.31f);
        }
        static float Smooth(float a,float b,float value) =>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,value));

        static Vector3 Position(float angle,float section,int layer)
        {
            float s=Mathf.Sin(angle),c=Mathf.Cos(angle), seed=12.83f*layer;
            float toe=layer==0?37f:layer==1?85f:167f;
            float breadth=layer==0?67f:layer==1?100f:144f;
            float crest=.57f+.13f*(2*N(s*3+seed,c*3+3)-1)+.055f*Mathf.Sin(6*angle+seed);
            float a=section<crest ? section/crest : (1-section)/(1-crest);
            // A rough rocky spine flattens into rounded talus and curving side gullies.
            float spine=Mathf.Pow(Mathf.Max(0,a),1.25f);
            float theta=angle+.13f*(1-a)*Mathf.Sin(5*angle+.3f+seed);
            float sx=Mathf.Sin(theta),cz=Mathf.Cos(theta);
            float opening=Mathf.Exp(-Mathf.Pow(Mathf.DeltaAngle(theta*Mathf.Rad2Deg,layer==0?8:layer==1?23:-13)/(layer==0?28:20),2));
            float crown=.52f+1.12f*N(sx*3.1f+seed,cz*3.1f+4)+
                        .24f*Mathf.Cos(5*theta+seed)+.12f*(1-Mathf.Abs(2*N(sx*11+seed,cz*11+7)-1));
            crown*=1-opening*(layer==0?.79f:layer==1?.55f:.27f);
            float r=toe+breadth*section+(.14f*breadth)*(N(s*2+seed,c*2)-.5f);
            float x=r*s,z=r*c+4;
            float ravine=1-Mathf.Abs(2*Fbm(sx*12+seed+.57f*section,cz*12+4*section)-1);
            float variation=1+.22f*(ravine-.65f)+.16f*(Fbm(x*.10f+seed,z*.09f)-.5f);
            float height=(layer==0?36f:layer==1?73f:132f)*spine*crown*variation;
            return new Vector3(x,height-3.4f,z);
        }
        static void MakeRange(Transform group,int layer)
        {
            int columns=layer==0?320:layer==1?272:224;
            int rows=layer==0?32:24;
            int stride=columns+1;
            var pos=new Vector3[(rows+1)*stride];
            var uv=new Vector2[pos.Length];
            var indices=new int[columns*rows*6];
            int index=0;
            for(int j=0;j<=rows;j++) for(int i=0;i<=columns;i++)
            {
                float u=(float)i/columns,v=(float)j/rows;
                int k=j*stride+i;
                pos[k]=Position(u*Mathf.PI*2,v,layer); uv[k]=new Vector2(u,v);
                if(i==columns || j==rows) continue;
                indices[index++]=k; indices[index++]=k+stride; indices[index++]=k+1;
                indices[index++]=k+1; indices[index++]=k+stride; indices[index++]=k+stride+1;
            }
            var mesh=new Mesh {vertices=pos,uv=uv,triangles=indices}; mesh.RecalculateNormals();
            var normals=mesh.normals;
            for(int j=0;j<=rows;j++)
            {
                int left=j*stride,right=left+columns;
                normals[left]=normals[right]=(normals[left]+normals[right]).normalized;
            }
            mesh.normals=normals; mesh.RecalculateTangents(); mesh.RecalculateBounds();
            string label=new[]{"Cirque walls","Glacial arêtes","High divide"}[layer];
            var savedMesh=BlizzardLabAssets.Save(mesh,label+".asset");
            string path=BlizzardLabAssets.Data+"/"+label+" deposit.asset";
            var deposit=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!deposit)
            {
                deposit=PaintRange(pos,normals,columns,rows,layer);
                deposit=BlizzardLabAssets.Save(deposit,label+" deposit.asset");
            }
            var mat=BlizzardLabAssets.Lit(label,Color.white,.22f);
            mat.SetTexture("_BaseColorMap",deposit);
            EditorUtility.SetDirty(mat);
            var ridge=new GameObject(label); ridge.transform.SetParent(group,false);
            ridge.AddComponent<MeshFilter>().sharedMesh=savedMesh;
            var renderer=ridge.AddComponent<MeshRenderer>(); renderer.sharedMaterial=mat;
            renderer.shadowCastingMode=layer==0?ShadowCastingMode.On:ShadowCastingMode.Off;
        }
        static Texture2D PaintRange(Vector3[] pos,Vector3[] normals,int columns,int rows,int layer)
        {
            int width=layer==2?1536:2048;
            const int height=256;
            var texture=new Texture2D(width,height,TextureFormat.RGBA32,true,true);
            texture.wrapModeU=TextureWrapMode.Repeat; texture.wrapModeV=TextureWrapMode.Clamp;
            texture.filterMode=FilterMode.Trilinear; texture.anisoLevel=4;
            var pixels=new Color32[width*height];
            float seed=23.4f*layer;
            for(int y=0;y<height;y++)
            {
                float sy=(y+.5f)*rows/height; int j=Mathf.FloorToInt(sy); float ty=sy-j;
                for(int x=0;x<width;x++)
                {
                    float sx=(x+.5f)*columns/width; int i=Mathf.FloorToInt(sx); float tx=sx-i;
                    int k=j*(columns+1)+i,k2=k+columns+1;
                    var p=Vector3.Lerp(Vector3.Lerp(pos[k],pos[k+1],tx),Vector3.Lerp(pos[k2],pos[k2+1],tx),ty);
                    var n=Vector3.Lerp(Vector3.Lerp(normals[k],normals[k+1],tx),Vector3.Lerp(normals[k2],normals[k2+1],tx),ty).normalized;
                    float coarse=Fbm(p.x*.095f+seed,p.z*.095f);
                    float fine=N(p.x*.72f+seed,p.z*.72f-p.y*.31f);
                    float channel=Mathf.Abs(2*N(sx*.18f+2.7f*coarse,sy*.047f+seed)-1);
                    float chute=1-Smooth(.045f,.28f,channel);
                    float strata=.5f+.5f*Mathf.Sin(p.y*1.52f+p.z*.23f+p.x*.15f+coarse*13);
                    float deposit=n.y-.70f+.16f*(coarse-.5f)+.074f*(fine-.5f)+.10f*chute-.085f*n.x;
                    float mask=Smooth(-.09f,.12f,deposit);
                    var stone=Color.Lerp(new Color(.040f,.052f,.065f),new Color(.19f,.205f,.218f),
                                         Mathf.Clamp01(.1f+.82f*coarse+.19f*strata+.15f*(fine-.5f)));
                    var snow=Color.Lerp(new Color(.37f,.47f,.54f),new Color(.76f,.83f,.85f),
                                        .23f+.45f*coarse+.27f*chute+.05f*fine);
                    pixels[y*width+x]=Color.Lerp(stone,snow,mask);
                }
            }
            texture.SetPixels32(pixels); texture.Apply(true,false);
            return texture;
        }

        static T Override<T>(VolumeProfile profile) where T:VolumeComponent
        {
            if(profile.TryGet<T>(out var value)) return value;
            value=profile.Add<T>();
            AssetDatabase.AddObjectToAsset(value,profile);
            return value;
        }
        static void SetSky(VolumeProfile profile)
        {
            var cube=AssetDatabase.LoadAssetAtPath<Cubemap>(Panorama);
            if(!cube) cube=BakeCeiling();
            Override<VisualEnvironment>(profile).skyType.Override((int)SkyType.HDRI);
            var sky=Override<HDRISky>(profile);
            sky.hdriSky.Override(cube); sky.exposure.Override(8.65f);
            var ev=Override<Exposure>(profile);
            ev.mode.Override(ExposureMode.Fixed); ev.fixedExposure.Override(8.45f);
            Override<MotionBlur>(profile).intensity.Override(0);
            // HDRP uses this distance specifically for the sky/far-plane integration.
            // Real geometry continues to use its actual range and the runtime weather density.
            Override<Fog>(profile).maxFogDistance.Override(112f);
            foreach(var component in profile.components) EditorUtility.SetDirty(component);
            EditorUtility.SetDirty(profile);
        }
        static Cubemap BakeCeiling()
        {
            // The EXR is latitude/longitude radiance. Let Unity choose face orientations
            // and filter across their boundaries when building the final cube and mip chain.
            const int width=1536,height=768;
            var sky=new Texture2D(width,height,TextureFormat.RGBAHalf,false,true);
            var data=new Color[width*height];
            var opening=new Vector3(-.25f,.2f,.94f).normalized;
            for(int y=0;y<height;y++)
            {
                float altitude=((y+.5f)/height-.5f)*Mathf.PI;
                float band=Mathf.Cos(altitude), up=Mathf.Sin(altitude);
                for(int x=0;x<width;x++)
                {
                    float azimuth=((x+.5f)/width-.5f)*2*Mathf.PI;
                    var d=new Vector3(Mathf.Sin(azimuth)*band,up,Mathf.Cos(azimuth)*band);
                    float elevation=Mathf.Max(0,d.y);
                    float perspective=1f/(.14f+elevation);
                    float u=d.x*perspective*1.06f, v=d.z*perspective*.72f;
                    float shift=Fbm(u*.58f+5,v*.64f);
                    float lower=Fbm(u*1.48f+2.5f*shift,v*2.15f+11-shift);
                    float wisp=Fbm(u*3.0f+shift,v*6.8f+lower*1.8f);
                    float layered=lower*.75f+wisp*.25f;
                    float cloud=Smooth(.30f,.65f,layered);
                    float shaft=Mathf.Pow(Mathf.Clamp01(Vector3.Dot(d,opening)),14);
                    float rim=Mathf.Clamp01(shaft*(1-cloud)*1.25f);
                    var high=Color.Lerp(new Color(.31f,.43f,.57f),new Color(.83f,.88f,.95f),shaft*.88f);
                    var dense=Color.Lerp(new Color(.024f,.043f,.068f),new Color(.17f,.23f,.31f),wisp);
                    var col=Color.Lerp(high,dense,cloud)+new Color(.68f,.58f,.40f)*rim;
                    float haze=(1-Smooth(.006f,.13f,elevation))*.72f;
                    col=Color.Lerp(col,new Color(.42f,.51f,.57f),haze);
                    if(d.y<0) col=Color.Lerp(col,new Color(.14f,.175f,.20f),Smooth(0,.35f,-d.y));
                    col.a=1; data[y*width+x]=col;
                }
            }
            sky.SetPixels(data); sky.Apply(false,false);
            File.WriteAllBytes(Panorama,sky.EncodeToEXR(Texture2D.EXRFlags.CompressZIP));
            Object.DestroyImmediate(sky);
            AssetDatabase.ImportAsset(Panorama,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(Panorama);
            importer.textureShape=TextureImporterShape.TextureCube;
            importer.generateCubemap=TextureImporterGenerateCubemap.Cylindrical;
            importer.mipmapEnabled=true; importer.sRGBTexture=false;
            importer.textureCompression=TextureImporterCompression.Uncompressed;
            importer.maxTextureSize=1024;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Cubemap>(Panorama);
        }
    }
}
