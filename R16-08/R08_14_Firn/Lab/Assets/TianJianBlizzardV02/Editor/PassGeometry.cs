using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace TianJian.BlizzardV02.Editor
{
    internal sealed class PassGeometry
    {
        public readonly Material wood = BlizzardLabAssets.Lit("Weathered cedar", new Color(.22f,.13f,.09f), .22f);
        public readonly Material cloth = BlizzardLabAssets.Lit("Indigo robe", new Color(.065f,.13f,.19f), .25f);
        public readonly Material skin = BlizzardLabAssets.Lit("Warm linen", new Color(.52f,.35f,.25f), .28f);
        readonly Material slate = BlizzardLabAssets.Lit("Mountain shale", new Color(.21f,.255f,.28f), .32f);
        readonly Material cut = BlizzardLabAssets.Lit("Carved granite", new Color(.34f,.36f,.36f), .25f);
        readonly Material darkTile = BlizzardLabAssets.Lit("Glazed roof tile", new Color(.095f,.16f,.19f), .48f);
        readonly Material needles = BlizzardLabAssets.Lit("Alpine needles", new Color(.075f,.145f,.13f), .18f);
        readonly Material frost = BlizzardLabAssets.Lit("Distant fir frost", new Color(.60f,.70f,.74f), .25f);
        readonly Material ridgeSnow = BlizzardLabAssets.Lit("Distant ridge snow", new Color(.75f,.84f,.87f), .32f);
        readonly System.Random random = new System.Random(814);
        float Range(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        static GameObject Group(string name) => new GameObject(name);
        GameObject Box(string name, Vector3 pos, Vector3 scale, Material mat, Transform parent, bool receive = true, PrimitiveType type = PrimitiveType.Cube)
        {
            var obj = GameObject.CreatePrimitive(type);
            obj.name = name;
            obj.transform.SetParent(parent, false);
            obj.transform.position = pos;
            obj.transform.localScale = scale;
            obj.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (receive) obj.AddComponent<SnowReceiver>();
            return obj;
        }
        public void Build()
        {
            var surfaces = Group("Pass and survey surfaces").transform;
            Crossing(surfaces);
            for (int i=0; i<10; i++)
            {
                float height = .16f*(i+1);
                Box("Granite tread " + (i+1), new Vector3(0,height*.5f,6+i*.63f),
                    new Vector3(4.5f,height,.64f), cut, surfaces);
            }
            Box("Upper terrace", new Vector3(0,.8f,15.3f), new Vector3(7,1.6f,7), slate, surfaces);
            var slope = Box("West ramp", new Vector3(-5,.61f,9.4f), new Vector3(3,.34f,7), cut, surfaces);
            slope.transform.rotation = Quaternion.Euler(-10,0,0);
            Box("High bridge test", new Vector3(-7,1.62f,-.5f), new Vector3(3.2f,.25f,3.8f), wood, surfaces);
            for (int j=0;j<4;j++) Box("Bridge pier", new Vector3(-7+(j%2-.5f)*2.65f,.7f,-.5f+(j/2-.5f)*3.2f),
                new Vector3(.26f,1.5f,.26f), wood, surfaces);
            Pavilion();
            for (int i=0;i<5;i++)
            {
                float x = i%2==0? -2.85f:2.85f, z=5+i*1.65f, y=.1f+i*.21f;
                Box("Waypost base",new Vector3(x,y-.05f,z),new Vector3(.54f,.5f,.54f),cut,surfaces);
                Box("Waypost",new Vector3(x,y+.28f,z),new Vector3(.32f,.92f,.32f),slate,surfaces);
                Box("Waypost cap",new Vector3(x,y+.8f,z),new Vector3(.51f,.16f,.51f),cut,surfaces);
            }
            for (int i=0;i<14;i++)
            {
                float x = (i%2==0?-1:1)*Range(9,21), z=Range(-11,25), size=Range(.8f,3.2f);
                var rock=Box("Shale outcrop",new Vector3(x,.08f,z),new Vector3(size*1.6f,size,size*.8f),slate,surfaces,true,PrimitiveType.Sphere);
                rock.transform.rotation = Quaternion.Euler(Range(-20,25),Range(0,170),Range(-22,22));
            }
            TerrainTest();
            Landscape();
        }
        // The walking strip has 4.5 cm vertices. Keep the same receiver and continuous topology
        // across the transition to the metre-scale samples at the edge of the pass.
        void Crossing(Transform parent)
        {
            List<float> Axis(float start,float near,float far,float end)
            {
                var axis=new List<float>();
                void Span(float a,float b,float step)
                {
                    int count=Mathf.CeilToInt((b-a)/step);
                    for(int i=0;i<count;i++) axis.Add(Mathf.Lerp(a,b,(float)i/count));
                }
                Span(start,near,.9f); Span(near,far,.045f); Span(far,end,.9f);
                axis.Add(end);
                return axis;
            }
            var xs=Axis(-24,-2.5f,2.5f,24); var zs=Axis(-24,-6,9,38);
            var vertices=new Vector3[xs.Count*zs.Count]; var normals=new Vector3[vertices.Length];
            var uv=new Vector2[vertices.Length]; var ix=new int[(xs.Count-1)*(zs.Count-1)*6];
            int k=0;
            for(int z=0;z<zs.Count;z++) for(int x=0;x<xs.Count;x++)
            {
                int i=z*xs.Count+x;
                vertices[i]=new Vector3(xs[x],0,zs[z]); normals[i]=Vector3.up;
                uv[i]=new Vector2(xs[x],zs[z])*.24f;
                if(z==zs.Count-1 || x==xs.Count-1) continue;
                ix[k++]=i; ix[k++]=i+xs.Count; ix[k++]=i+1;
                ix[k++]=i+1; ix[k++]=i+xs.Count; ix[k++]=i+xs.Count+1;
            }
            var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,vertices=vertices,normals=normals,uv=uv,triangles=ix};
            mesh.RecalculateTangents(); mesh.RecalculateBounds();
            var ground=MeshObject("Open snowfield",BlizzardLabAssets.Save(mesh,"Pass walking surface.asset"),new[]{slate},parent);
            var collider=ground.AddComponent<BoxCollider>(); collider.center=new Vector3(0,-.55f,7); collider.size=new Vector3(48,1.1f,62);
            ground.AddComponent<SnowReceiver>().kind=SnowReceiverKind.Ground;
        }
        void Pavilion()
        {
            var parent=Group("East pass shelter").transform;
            var center=new Vector3(6,0,3.7f);
            for (int j=0;j<4;j++)
            {
                var p=center+new Vector3((j%2-.5f)*3.8f,0,(j/2-.5f)*3.1f);
                Box("Stone plinth",p+Vector3.up*.19f,new Vector3(.55f,.38f,.55f),cut,parent);
                Box("Cedar column",p+Vector3.up*1.66f,new Vector3(.31f,2.95f,.31f),wood,parent);
                Box("Bracket",p+Vector3.up*2.96f,new Vector3(.66f,.2f,.66f),wood,parent);
            }
            for(int side=-1;side<=1;side+=2)
            {
                Box("Eave beam",center+new Vector3(0,3.14f,side*1.55f),new Vector3(4.7f,.28f,.22f),wood,parent);
                var roof=Box("North-south roof pitch",center+new Vector3(0,3.65f,side*1.12f),new Vector3(5.5f,.2f,2.65f),darkTile,parent);
                roof.transform.rotation = Quaternion.Euler(side*23,0,0);
                Box("Eave lip",center+new Vector3(0,3.18f,side*2.3f),new Vector3(5.8f,.17f,.22f),darkTile,parent);
            }
            Box("Capped ridge",center+Vector3.up*4.22f,new Vector3(5.8f,.24f,.27f),darkTile,parent);
            var paper=BlizzardLabAssets.Lit("Amber oiled paper",new Color(.83f,.37f,.09f),.18f);
            paper.SetColor("_EmissiveColor",new Color(460f,188f,42f));
            EditorUtility.SetDirty(paper);
            foreach (float x in new[]{-1.6f,1.6f})
            {
                var p=center+new Vector3(x,2.52f,-1.62f);
                Box("Hanging lamp",p,new Vector3(.26f,.39f,.26f),paper,parent,false);
                Box("Lamp crown",p+Vector3.up*.235f,new Vector3(.36f,.09f,.36f),wood,parent);
                Box("Lamp sill",p-Vector3.up*.235f,new Vector3(.32f,.08f,.32f),wood,parent,false);
                var lamp=new GameObject("Lantern glow").AddComponent<Light>();
                lamp.transform.SetParent(parent); lamp.transform.position=p+Vector3.down*.24f;
                lamp.type=LightType.Point; lamp.gameObject.AddComponent<HDAdditionalLightData>();
                lamp.color=new Color(1f,.49f,.2f); lamp.intensity=240; lamp.range=4.5f;
            }
            var shelter=new GameObject("Shelter air").AddComponent<WindShelter>();
            shelter.transform.SetParent(parent); shelter.transform.position = center+Vector3.up*1.5f;
            shelter.size = new Vector3(5.15f,3.1f,4.2f); shelter.transmission=.035f;
        }
        void TerrainTest()
        {
            var td = new TerrainData { heightmapResolution=33, size=new Vector3(10,2,11) };
            var heights=new float[33,33];
            for(int z=0;z<33;z++) for(int x=0;x<33;x++)
                heights[z,x]=.11f+Mathf.Pow(x/32f,2)*.48f+.055f*Mathf.PerlinNoise(x*.13f,z*.13f);
            td.SetHeights(0,0,heights);
            td=BlizzardLabAssets.Save(td,"Survey terrain.asset");
            var t=Terrain.CreateTerrainGameObject(td);
            t.name="Terrain arrival bank"; t.transform.position=new Vector3(-19,-.1f,-4);
            var mat=BlizzardLabAssets.Save(new Material(Shader.Find("HDRP/TerrainLit")),"Terrain baseline.mat");
            t.GetComponent<Terrain>().materialTemplate=mat;
            t.AddComponent<SnowReceiver>();
        }
        void Landscape()
        {
            var parent=Group("Alpine catchment").transform;
            var stoneMesh=Peak();
            for (int i=0;i<17;i++)
            {
                float a=i*2*Mathf.PI/17f;
                var m=MeshObject("Distant ridge",stoneMesh,new[]{slate,ridgeSnow},parent);
                float r=Range(74,114);
                m.transform.position=new Vector3(Mathf.Sin(a)*r,-6,Mathf.Cos(a)*r+7);
                m.transform.rotation=Quaternion.Euler(0,Range(0,360),0);
                m.transform.localScale=new Vector3(Range(24,49),Range(22,57),Range(27,49));
            }
            var firMesh=Fir();
            for(int i=0;i<43;i++)
            {
                float x=(i%2==0?-1:1)*Range(10,31),z=Range(-15,46);
                float h=Range(3.3f,9);
                var tree=MeshObject("Rime pine",firMesh,new[]{wood,needles,frost},parent);
                tree.transform.position=new Vector3(x,-.1f,z);
                tree.transform.rotation=Quaternion.Euler(0,Range(0,360),Range(-3,3));
                tree.transform.localScale=new Vector3(h*.34f,h,h*.34f);
                if (i<14) tree.AddComponent<BlizzardVegetation>();
            }
            var live=MeshObject("Interactive young pine",firMesh,new[]{wood,needles,needles},parent);
            live.transform.position = new Vector3(-4.3f,0,2.5f);
            live.transform.localScale = new Vector3(.95f,3.2f,.95f);
            live.AddComponent<BlizzardVegetation>(); live.AddComponent<SnowReceiver>();
        }
        static GameObject MeshObject(string name, Mesh mesh, Material[] materials, Transform root)
        {
            var obj=Group(name); obj.transform.SetParent(root);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterials=materials;
            return obj;
        }
        Mesh Peak()
        {
            var v=new List<Vector3>(); var stone=new List<int>(); var snow=new List<int>();
            const int n=39;
            for(int z=0;z<=n;z++) for(int x=0;x<=n;x++)
            {
                float u=2f*x/n-1f, w=2f*z/n-1f;
                float r=Mathf.Sqrt(u*u+w*w);
                float crest=Mathf.Max(0,1-r);
                float rib=1-Mathf.Abs(2*Mathf.PerlinNoise(u*4+7,w*3+12)-1);
                float y=crest*(.67f+.44f*rib)+.21f*Mathf.Max(0,1-r*.85f)*Mathf.PerlinNoise(u*14+16,w*12+20);
                v.Add(new Vector3(u+.15f*y,y,w));
            }
            void Tri(int a,int b,int c)
            {
                var norm=Vector3.Cross(v[b]-v[a],v[c]-v[a]).normalized;
                var list=norm.y+.23f*norm.x+.12f*v[a].y>.78f?snow:stone;
                list.Add(a); list.Add(b); list.Add(c);
            }
            for(int z=0;z<n;z++) for(int x=0;x<n;x++)
            {
                int a=z*(n+1)+x, b=a+n+1;
                Tri(a,b,b+1); Tri(a,b+1,a+1);
            }
            var mesh=new Mesh(); mesh.SetVertices(v); mesh.subMeshCount=2;
            mesh.SetTriangles(stone,0); mesh.SetTriangles(snow,1); mesh.RecalculateNormals();
            return BlizzardLabAssets.Save(mesh,"Ridge rock and cornices.asset");
        }
        Mesh Fir()
        {
            var v=new List<Vector3>(); var faces=new[]{new List<int>(),new List<int>(),new List<int>()};
            void Tri(Vector3 a,Vector3 b,Vector3 c,int mat)
            {
                int j=v.Count; v.Add(a); v.Add(b); v.Add(c); faces[mat].Add(j); faces[mat].Add(j+1); faces[mat].Add(j+2);
            }
            Vector3 Rad(float a,float r,float y)=>new Vector3(Mathf.Sin(a)*r,y,Mathf.Cos(a)*r);
            for(int j=0;j<8;j++)
            {
                float a=j*Mathf.PI/4,b=a+Mathf.PI/4;
                Tri(Rad(a,.067f,0),Rad(b,.067f,0),Rad(a,.01f,.92f),0);
                Tri(Rad(b,.067f,0),Rad(b,.01f,.92f),Rad(a,.01f,.92f),0);
            }
            for(int tier=0;tier<12;tier++) for(int j=0;j<11;j++)
            {
                float y=.17f+tier*.065f, r=(1-y)*Range(.67f,1.08f), a=j*.5712f+tier*.89f+Range(-.1f,.1f);
                var tip=Rad(a,r,y-.04f);
                var mid=Rad(a,r*.57f,y+.005f);
                var basePoint=Rad(a,.019f,y+.085f);
                var l=Rad(a-.25f,r*.64f,y-.03f); var right=Rad(a+.26f,r*.61f,y-.035f);
                Tri(basePoint,l,mid,2); Tri(basePoint,mid,right,2);
                Tri(mid,l,tip,1); Tri(mid,tip,right,1); Tri(basePoint,right,l,1);
            }
            var mesh=new Mesh(); mesh.SetVertices(v); mesh.subMeshCount=3;
            for(int i=0;i<3;i++) mesh.SetTriangles(faces[i],i);
            mesh.RecalculateNormals();
            return BlizzardLabAssets.Save(mesh,"Alpine fir.asset");
        }
    }
}
