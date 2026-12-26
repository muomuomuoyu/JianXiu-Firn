using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace TianJian.SnowLabV3.Editor
{
    internal static class FrameInspection
    {
        internal static void Begin(SpecimenRoom room,string folder,Action<int> quit){
            var api=typeof(EditorWindow).Assembly.GetType("UnityEditorInternal.FrameDebuggerInternal.FrameDebuggerUtility",true);
            const BindingFlags flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            var enable=api.GetMethod("SetEnabled",flags);
            var events=api.GetMethod("GetFrameEvents",flags);
            var name=api.GetMethod("GetFrameEventInfoName",flags);
            var supported=api.GetProperty("locallySupported",flags);
            int shot=0,tick=0;double start=EditorApplication.timeSinceStartup;bool active=false;
            EditorWindow game=null,debugger=null;
            var debuggerType=typeof(EditorWindow).Assembly.GetType("UnityEditor.FrameDebuggerWindow");
            var uiEnable=debuggerType?.GetMethod("EnableFrameDebugger",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
            var uiDisable=debuggerType?.GetMethod("DisableFrameDebugger",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
            if(!Application.isBatchMode){
                var gameType=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
                if(gameType!=null){game=EditorWindow.GetWindow(gameType);game.Focus();}
                if(debuggerType!=null){debugger=ScriptableObject.CreateInstance(debuggerType) as EditorWindow;debugger.ShowUtility();game?.Focus();}
            }
            void Disable(){if(debugger&&uiDisable!=null)uiDisable.Invoke(debugger,null);else enable.Invoke(null,new object[]{false,0});EditorApplication.isPaused=false;}
            File.WriteAllText(Path.Combine(folder,"frame-progress.txt"),"initialized");
            void Next(){
                try {
                    if(tick<=6)File.AppendAllText(Path.Combine(folder,"frame-progress.txt"),"\n"+shot+" "+tick);
                    if(tick==0){room.ResetSample(shot<2?Sample.Roof:Sample.Storm,shot!=0);room.Frame(1,.15f);start=EditorApplication.timeSinceStartup;}
                    if(tick==5){if(debugger&&uiEnable!=null)uiEnable.Invoke(debugger,null);else enable.Invoke(null,new object[]{true,UnityEditorInternal.ProfilerDriver.connectedProfiler});active=true;start=EditorApplication.timeSinceStartup;}
                    if(tick>=6){
                        game?.Repaint();debugger?.Repaint();EditorApplication.QueuePlayerLoopUpdate();
                        var data=events.Invoke(null,null) as Array;
                        if((data!=null&&data.Length>4)||EditorApplication.timeSinceStartup-start>12||tick>400){
                            string id=new[]{"separate-tiles","batched-tiles","storm"}[shot];
                            using(var file=new StreamWriter(Path.Combine(folder,id+".tsv"))){
                                file.WriteLine("local_supported\t"+supported?.GetValue(null)+"\nindex\ttype\tpass");
                                if(data!=null)for(int i=0;i<data.Length;i++){var e=data.GetValue(i);file.WriteLine(i+"\t"+e.GetType().GetField("m_Type",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.GetValue(e)+"\t"+name.Invoke(null,new object[]{i}));}
                            }
                            Disable();active=false;shot++;tick=-1;
                        }
                    }
                    tick++;if(shot==3){EditorApplication.update-=Next;if(debugger)debugger.Close();quit(0);}
                }catch(Exception e){if(active)Disable();EditorApplication.update-=Next;File.WriteAllText(Path.Combine(folder,"exception.txt"),e.ToString());quit(2);}
            }
            EditorApplication.update+=Next;
        }
    }
}
