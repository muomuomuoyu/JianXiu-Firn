#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using TianJian.SnowLabV3;
namespace JianXiu.R16 {
    // Regenerate the actual courtyard, including the two spruces absent
    // from the original frozen climate. This isolated branch replay omits
    // recapture and uses the phase-average precipitation and final wind.
    public static class JointSurvey14 {
        [Serializable] sealed class Record {public float incident,speed; public Vector2 drift;}
        public static void Export(){
            if(!Application.isBatchMode)throw new InvalidOperationException();
            var dir=Path.GetFullPath("../bench/court14");
            var source=Path.GetFullPath("../../R08_14_Flow/jxLive");
            Directory.CreateDirectory(dir);
            var anchors=new List<Vector4>();var crowns=new List<Vector3>();
            var (bark,_)=WeatherBasin.BuildForest(new System.Random(317942),830,ValleySetting.Fold,true,anchors,crowns);
            UnityEngine.Object.DestroyImmediate(bark);
            var v=crowns.ToArray();int n=v.Length/5;
            if(n!=anchors.Count*165)throw new InvalidDataException();
            var areas=new float[n];
            var data=CanopySnow.Survey(v,areas);
            void Dump<T>(string file,T[] raw) where T:unmanaged{
                using var stream=File.Create(Path.Combine(dir,file+".bin"));
                stream.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(raw.AsSpan()));
            }
            Dump("rest",v);Dump("areas",areas);
            var cs=UnityEngine.Object.Instantiate(Resources.Load<ComputeShader>("ContinuousSnow/CanopySnow"));
            var kernel=cs.FindKernel("LoadBranches");
            var buffers=new List<ComputeBuffer>();
            ComputeBuffer Bind(string name,int size,int stride,Array a=null,ComputeBufferType type=ComputeBufferType.Default){
                var b=new ComputeBuffer(size,stride,type);buffers.Add(b);
                if(a!=null)b.SetData(a);
                cs.SetBuffer(kernel,name,b);
                return b;
            }
            try{
                Bind("Rest",v.Length,12,v);Bind("Branch",n,16,data);Bind("Areas",n,4,areas);
                Bind("Trees",anchors.Count,16,anchors.ToArray());Bind("TwigIntake14",n,16);
                Bind("Ejected",n,16);Bind("Remainder",n,12);
                Bind("Surface",n*36*6,4,null,ComputeBufferType.Raw);
                var state=Bind("Storage",n,16);
                cs.SetInt("Count",n);cs.SetInt("ShowSnow",1);cs.SetInt("ResetAll",1);
                cs.SetFloat("Incoming",0);cs.SetFloat("Dt",0);cs.Dispatch(kernel,(n+127)/128,1,1);
                cs.SetInt("ResetAll",0);cs.SetFloat("Dt",.1f);
                var rows=File.ReadAllLines(Path.Combine(source,"canopy.csv"));
                var outData=new Vector4[n];int tick=0;float incident=0;
                for(int phase=1;phase<rows.Length;phase++){
                    var row=rows[phase].Split(',');
                    var stage=row[0];
                    int end=Mathf.RoundToInt(float.Parse(row[1],System.Globalization.CultureInfo.InvariantCulture)*10);
                    if(end<=tick||int.Parse(row[3])!=n)throw new InvalidDataException("Stale tree layout");
                    var r=JsonUtility.FromJson<Record>(File.ReadAllText(Path.Combine(source,stage,"weather.json")));
                    cs.SetFloat("Incoming",(r.incident-incident)/(end-tick));
                    cs.SetVector("Wind",new Vector4(r.drift.x*r.speed,r.drift.y*r.speed,0,0));incident=r.incident;
                    while(tick<end){
                        cs.SetFloat("Clock",.1f*++tick);cs.Dispatch(kernel,(n+127)/128,1,1);
                    }
                    state.GetData(outData);
                    double held=0;for(int j=0;j<n;j++){
                        if(!(outData[j].x>=0f && outData[j].x<.5f))throw new InvalidDataException();
                        held+=outData[j].x*areas[j];
                    }
                    Debug.Log(FormattableString.Invariant($"JX_COURT {stage} pads={n} ticks={tick} held={held:F8}"));
                    if(stage=="first"||stage=="deep"||stage=="settled")Dump(stage,outData);
                }
            }finally{
                foreach(var b in buffers)b.Dispose();
                UnityEngine.Object.DestroyImmediate(cs);
            }
        }
    }
}
#endif