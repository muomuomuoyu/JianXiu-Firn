using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02.Editor
{
    // Author the review set in the scene so the player and review camera see the same meshes.
    internal static class PassArchitecture
    {
        static Material Mat(string n) => AssetDatabase.LoadAssetAtPath<Material>(BlizzardLabAssets.Data+"/"+n+".mat");
        static Transform Group(string n,Transform parent,Vector3 position)
        {
            var t=new GameObject(n).transform;
            t.SetParent(parent,false); t.position=position; return t;
        }
        static GameObject Beam(Transform parent,string name,Vector3 a,Vector3 b,float width,float height,
                               Material mat,bool snow=false)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=name; go.transform.SetParent(parent,false);
            go.transform.localPosition=(a+b)*.5f;
            go.transform.localRotation=Quaternion.LookRotation(b-a,Mathf.Abs((b-a).normalized.y)>.99f?Vector3.forward:Vector3.up);
            go.transform.localScale=new Vector3(width,height,Vector3.Distance(a,b));
            go.GetComponent<MeshRenderer>().sharedMaterial=mat;
            if(snow) go.AddComponent<SnowReceiver>().kind=SnowReceiverKind.Wood;
            else Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }
        static void Roof(Transform frame,float width,float depth,float eave,float rise,Material tile,string assetKey)
        {
            const int nx=144,nz=28;
            var v=new List<Vector3>(); var uv=new List<Vector2>(); var ix=new List<int>();
            Vector3 Point(float u,float w)
            {
                float corner=Mathf.Pow(Mathf.Abs(u),3.7f);
                float shed=Mathf.Abs(w);
                float y=eave+rise*Mathf.Pow(1-shed,1.53f)+corner*(.18f+.36f*shed*shed);
                y+=.043f*Mathf.Pow(.5f+.5f*Mathf.Cos(u*Mathf.PI*36),2);
                return new Vector3(u*width*.5f,y,w*depth*.5f);
            }
            for(int j=0;j<=nz;j++) for(int i=0;i<=nx;i++) {
                float u=2f*i/nx-1,w=2f*j/nz-1;
                v.Add(Point(u,w)); uv.Add(new Vector2(8*u,4*w));
                if(i==nx||j==nz) continue;
                int k=j*(nx+1)+i;ix.AddRange(new[]{k,k+nx+1,k+1,k+1,k+nx+1,k+nx+2});
            }
            void Fascia(Vector3 p,Vector3 q) {
                int o=v.Count;v.AddRange(new[]{p,q,p-Vector3.up*.14f,q-Vector3.up*.14f});
                uv.AddRange(new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one});
                ix.AddRange(new[]{o,o+1,o+2,o+1,o+3,o+2});
            }
            for(int i=0;i<nx;i++) {float u=2f*i/nx-1,n=2f*(i+1)/nx-1;
                Fascia(Point(n,-1),Point(u,-1));Fascia(Point(u,1),Point(n,1));}
            for(int j=0;j<nz;j++) {float w=2f*j/nz-1,n=2f*(j+1)/nz-1;
                Fascia(Point(-1,w),Point(-1,n));Fascia(Point(1,n),Point(1,w));}
            var mesh=new Mesh{name=assetKey};mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(ix,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
            var saved=BlizzardLabAssets.Save(mesh,assetKey+".asset");
            var roof=Group("Glazed tile courses",frame,frame.position).gameObject;
            roof.AddComponent<MeshFilter>().sharedMesh=saved;roof.AddComponent<MeshRenderer>().sharedMaterial=tile;
            roof.AddComponent<MeshCollider>().sharedMesh=saved;
            var res=roof.AddComponent<SnowReceiver>();res.kind=SnowReceiverKind.Tile;res.testOverhead=false;res.receptivity=.9f;
            for(int side=-1;side<=1;side+=2)
            {
                for(int i=0;i<5;i++){
                    float a=side*i/5f,b=side*(i+1)/5f;
                    Beam(frame,"Ridge coping",Point(a,0)+Vector3.up*.085f,Point(b,0)+Vector3.up*.085f,.19f,.16f,tile);}
                var end=Point(side,0);
                Beam(frame,"Finial",end,end+new Vector3(side*.22f,.33f,0),.13f,.13f,tile);
            }
        }
        internal static void Apply()
        {
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=BlizzardLabAssets.ScenePath || GameObject.Find("Mountain pass joinery")) return;
            var wood=Mat("Weathered cedar");var tile=Mat("Glazed roof tile");var stone=Mat("Carved granite");
            var main=Group("Mountain pass joinery",null,Vector3.zero);
            var pavilion=GameObject.Find("East pass shelter").transform;
            foreach(Transform t in pavilion)
                if(t.name=="North-south roof pitch" || t.name=="Eave lip" || t.name=="Capped ridge") t.gameObject.SetActive(false);
            var hall=Group("East pass watch pavilion",main,new Vector3(6,0,3.7f));
            Roof(hall,6.45f,5.25f,3.19f,1.37f,tile,"Watch pavilion curved tilework");
            for(int side=-1;side<=1;side+=2){
                for(int end=-1;end<=1;end+=2){
                    var p=new Vector3(side*1.9f,2.77f,end*1.55f);
                    Beam(hall,"Interlocked corbel",p-Vector3.right*.29f,p+Vector3.right*.29f,.22f,.16f,wood);
                    Beam(hall,"Cantilever arm",p+Vector3.up*.14f,p+new Vector3(side*.64f,.43f,end*.50f),.16f,.21f,wood);
                }
                for(int i=0;i<5;i++){
                    float z=-1.42f+i*.53f;
                    Beam(hall,"Wind screen lattice",new Vector3(side*1.9f,.53f,z),new Vector3(side*1.9f,1.44f,z+.46f),.07f,.07f,wood);
                    Beam(hall,"Wind screen lattice",new Vector3(side*1.9f,1.44f,z),new Vector3(side*1.9f,.53f,z+.46f),.07f,.07f,wood);}
                foreach(float y in new[]{.5f,1.48f})
                    Beam(hall,"Weather rail",new Vector3(side*1.9f,y,-1.55f),new Vector3(side*1.9f,y,1.55f),.17f,.12f,wood,true);
            }
            for(int i=0;i<12;i++){
                float x=-1.77f+i*.32f;
                Beam(hall,"Lantern screen slat",new Vector3(x,.44f,1.54f),new Vector3(x,2.58f,1.54f),.065f,.08f,wood);}
            var gate=Group("High pass gate",main,new Vector3(0,1.6f,15.2f));
            for(int side=-1;side<=1;side+=2){
                float x=side*1.95f;
                Beam(gate,"Gate foot",new Vector3(x,0,0),new Vector3(x,.54f,0),.66f,.66f,stone,true);
                Beam(gate,"Gate pillar",new Vector3(x,.47f,0),new Vector3(x,3.8f,0),.36f,.42f,wood,true);
                Beam(gate,"Gate brace",new Vector3(x,2.86f,0),new Vector3(x-side*.77f,3.56f,0),.20f,.22f,wood);
                for(int j=0;j<2;j++)
                    Beam(gate,"Eave bracket",new Vector3(x-.38f,3.68f+j*.14f,0),new Vector3(x+.38f,3.68f+j*.14f,0),.33f+j*.11f,.13f,wood);
                Beam(main,"Lower stone rail",new Vector3(side*2.35f,.86f,5.64f),new Vector3(side*2.35f,2.42f,11.86f),.14f,.17f,stone,true);
            }
            Beam(gate,"Carved lintel",new Vector3(-2.58f,3.5f,0),new Vector3(2.58f,3.5f,0),.36f,.37f,wood,true);
            Roof(gate,5.9f,2.5f,3.88f,.78f,tile,"Pass gate curved tilework");
            var manager=Object.FindFirstObjectByType<WeatherManager>();manager.quality=2;
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
        }
    }
}
