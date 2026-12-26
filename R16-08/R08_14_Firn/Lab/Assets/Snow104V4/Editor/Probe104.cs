using System;
using System.IO;
using System.Linq;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;

namespace JianXiu.Snow104.Editor
{
    [CustomEditor(typeof(Inspection104))]
    public sealed class Probe104 : UnityEditor.Editor
    {
        double x=-2.4,y=-5.324;
        Snapshot104.Layer[] stack=new Snapshot104.Layer[32];
        static readonly string[] Labels={"1  整体","2  全剖面","3  左檐","4  右檐","5  左檐 3D","6  右檐 3D"};
        public override void OnInspectorGUI(){
            var v=(Inspection104)target;
            bool live=v.GetComponent<Dynamic104>()!=null;
            EditorGUILayout.LabelField(live?$"藏经阁    /    v4 动态    {v.frame?.time:F1} s   /   1×":"迎泽式藏经阁    /    120 s    /    1×",EditorStyles.boldLabel);
            if(v.frame==null){EditorGUILayout.HelpBox("等待快照加载",MessageType.Info);return;}
            using(new EditorGUI.DisabledScope(!Application.isPlaying)){
                int preset=GUILayout.SelectionGrid(v.mode,Labels,3);
                if(preset!=v.mode)v.Select(preset);
                GUILayout.BeginHorizontal();
                bool wet=GUILayout.Toggle(v.covered,"B   积雪"),air=GUILayout.Toggle(v.airborne,"P   空中雪团");
                GUILayout.EndHorizontal();
                if(wet!=v.covered||air!=v.airborne)v.Visibility(wet,air);
            }
            EditorGUILayout.HelpBox(live?"运行时读取当前 v4 库存。空格暂停，R 清空重来，方向键转风。":"运行后可切换镜头与显示。剖面固定在 Y = 0。下方取样始终读取有雪快照，单位为米。",MessageType.None);
            x=EditorGUILayout.DoubleField("模型局部 X",x);y=EditorGUILayout.DoubleField("模型局部 Y",y);
            int n=v.frame.Column(x,y,ref stack);
            EditorGUILayout.LabelField("层号      承托高度       雪面高度       雪深 mm",EditorStyles.boldLabel);
            for(int i=0;i<n;i++){
                var a=stack[i];double z=a.Surface(v.frame,x,y,a.z);
                EditorGUILayout.SelectableLabel(FormattableString.Invariant($"{a.id,5}     {a.z:F6}     {z:F6}     {(z-a.z)*1000:F3}"),GUILayout.Height(18));
            }
            if(n==0)EditorGUILayout.LabelField("采样点在计算域外");
            if(!live&&GUILayout.Button("从当前快照导出六根验收列…")){
                var dir=EditorUtility.OpenFolderPanel("保存 engine-columns.json","","");
                if(string.IsNullOrEmpty(dir))return;
                var source=Path.Combine(Application.dataPath,"../Tools/Snow104_v4/examples/reference-columns.json");
                var points=JObject.Parse(File.ReadAllText(source))["columns"].Select(c=>
                    string.Join("\t",(string)c["name"],((double)c["x"]).ToString("R",CultureInfo.InvariantCulture),
                        ((double)c["y"]).ToString("R",CultureInfo.InvariantCulture)));
                Acceptance104.Readback(v,dir,points);
                EditorUtility.RevealInFinder(Path.Combine(dir,"engine-columns.json"));
            }
        }
    }
}