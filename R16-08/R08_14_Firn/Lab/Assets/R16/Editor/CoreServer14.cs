using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.Collections;
using JianXiu.R16;
using JianXiu.Snow;
using JianXiu.Snow104;
[InitializeOnLoad]
public static class CoreServer14 {
    const string Key="JX14.Local";
    public static void Start()=>SnowRoute.AfterImport(Enter);
    static void Enter(){
        if(!Application.isBatchMode)throw new System.InvalidOperationException("Run the isolated project in batch mode.");
        EditorSceneManager.OpenScene("Assets/R16/藏经阁暴雪实测.unity");
        foreach(var b in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            if(b is StormAir||b is SnowRegion||b is GalleryWeather||b is Inspection104)b.enabled=false;
        SessionState.SetBool(Key,true);EditorApplication.isPlaying=true;
    }
    static CoreServer14(){
        EditorApplication.playModeStateChanged+=s=>{
            if(s==PlayModeStateChange.EnteredPlayMode&&SessionState.GetBool(Key,false)){
                SessionState.EraseBool(Key);ShaderUtil.allowAsyncCompilation=false;
                var runner=new GameObject("Snow experiments").AddComponent<SnowCore14>();
                runner.StartCoroutine(Safe(runner.Run()));
            }
        };
    }
    static IEnumerator Safe(IEnumerator action){
        while(true){
            try{if(!action.MoveNext())break;}catch(System.Exception e){Debug.LogException(e);EditorApplication.Exit(9);yield break;}
            yield return action.Current;
        }
    }
}