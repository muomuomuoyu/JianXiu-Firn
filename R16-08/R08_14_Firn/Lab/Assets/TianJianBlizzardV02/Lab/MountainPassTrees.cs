using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TianJian.BlizzardV02
{
    // Install only in the authored test pass. Other levels opt in with TreeSnow on their own pine sockets.
    internal static class MountainPassTrees
    {
        const string Pass="Assets/TianJianBlizzardV02/Lab/MountainPass.unity";
        const string Grove="Avalanche pine stand";
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Observe()
        {
            SceneManager.sceneLoaded-=OnScene;
            SceneManager.sceneLoaded+=OnScene;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FirstScene() => Install(SceneManager.GetActiveScene());
        static void OnScene(Scene scene,LoadSceneMode mode) => Install(scene);
        static void Install(Scene scene)
        {
            if(scene.path!=Pass)return;
            Transform valley=null,walker=null;
            foreach(var root in scene.GetRootGameObjects()) {
                if(root.name==Grove)return;
                if(root.name=="Alpine catchment")valley=root.transform;
                if(root.GetComponent<BlizzardTestWalker>())walker=root.transform;
            }
            if(!valley)return;
            var group=new GameObject(Grove); SceneManager.MoveGameObjectToScene(group,scene);
            var materials=TreeSnowGrove.In(scene);
            ReplaceBackdrop(valley,group.transform,materials);
            var old=valley.Find("Interactive young pine");
            if(old)old.gameObject.SetActive(false);
            Interactive("Trail snow pine",new Vector3(-2.05f,.015f,1.3f),false,4.8f,7181,group.transform,walker);
            Interactive("Pass dwarf juniper",new Vector3(1.15f,.012f,-.65f),true,1.04f,3922,group.transform,walker);
        }
        static void Interactive(string name,Vector3 position,bool dwarf,float height,int seed,Transform parent,Transform actor)
        {
            var node=new GameObject(name);node.transform.SetParent(parent,false);node.transform.position=position;
            var tree=node.AddComponent<TreeSnow>();tree.height=height;tree.dwarfJuniper=dwarf;tree.seed=seed;tree.actor=actor;
            if(!dwarf) {
                var trunk=node.AddComponent<CapsuleCollider>();trunk.radius=.13f;trunk.height=height*.85f;
                trunk.center=Vector3.up*(trunk.height*.5f);
            }
        }
        static void ReplaceBackdrop(Transform valley,Transform group,TreeSnowGrove palette)
        {
            var oldTrees=new List<Transform>();
            foreach(Transform child in valley)if(child.name=="Rime pine")oldTrees.Add(child);
            if(oldTrees.Count==0)return;
            // The previous scene batched separate frost, needle and wood meshes. Replace the three draws together.
            foreach(var filter in valley.GetComponentsInChildren<MeshFilter>(true))
                if(filter.name.StartsWith("Fir stand ",StringComparison.Ordinal))filter.gameObject.SetActive(false);
            var variants=new TreeSnowGeometry.Geometry[4];
            for(int i=0;i<variants.Length;i++) {
                float height=4.8f;
                var r=new System.Random(8551+i*853);
                var full=variants[i]=new TreeSnowGeometry.Geometry(4);
                full.Append(TreeSnowGeometry.Trunk(height,false),Matrix4x4.identity);
                foreach(var limb in TreeSnowGeometry.Limbs(height,false,false,r)) {
                    TreeSnowGeometry.Bough(limb,false,r,out var crown,out var pads);
                    var m=Matrix4x4.TRS(limb.root,limb.rotation,Vector3.one);
                    full.Append(crown,m);full.Append(pads,m,3);
                }
            }
            var cells=new TreeSnowGeometry.Geometry[4];
            for(int i=0;i<oldTrees.Count;i++) {
                var old=oldTrees[i];
                int cell=(old.position.x<0?0:1)+(old.position.z<12?0:2);
                var combined=cells[cell]??(cells[cell]=new TreeSnowGeometry.Geometry(4));
                float h=old.localScale.y;
                combined.Append(variants[i%variants.Length],
                    Matrix4x4.TRS(old.position,old.rotation,Vector3.one*h/4.8f));
                old.gameObject.SetActive(false);
            }
            var materials=new[]{palette.Bark,palette.Needle,palette.NewNeedle,palette.Snow};
            for(int i=0;i<cells.Length;i++) {
                if(cells[i]==null)continue;
                var mesh=cells[i].Mesh("Mountain pine stand "+i);palette.Own(mesh);
                var node=TreeSnowGrove.Draw("Leeward pine stand "+i,group,mesh,materials);
                node.GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
                mesh.UploadMeshData(true);
            }
        }
    }
}
