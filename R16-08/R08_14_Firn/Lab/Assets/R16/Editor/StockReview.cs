using UnityEngine;
using UnityEditor;
using System.IO;
using JianXiu.Snow.Experimental;
using System;
public static class StockReview {
    public static void Check(){
        var dir=Directory.GetParent(Application.dataPath).Parent.FullName;
        var cs=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/R16/SubcellClimate.compute");
        var graph=File.ReadAllBytes("Assets/R16/stock.bytes");
        using var r=new BinaryReader(File.OpenRead(Path.Combine(dir,"in.bin")));
        using var w=new BinaryWriter(File.Create(Path.Combine(dir,"gpu.bin")));
        using var sim=new SubcellStockExperiment(cs,graph,
            "54cf542aa6c991f49ce6c6fa8e5e213b2ff1c0a3fd5f5b774e4957dfbdb04459",
            "17b4456f28a6e4886bfeb72f0f72e44fe25e1acd36647e4d7fc8e1e40152dd57",1300,0);
        int sets=r.ReadInt32(),n=r.ReadInt32(),ticks=0;
        if(n!=sim.Rows)throw new InvalidDataException();
        for(int i=0;i<sets;i++){
            var seed=new float[n];var cap=new float[n];
            for(int j=0;j<n;j++)seed[j]=r.ReadSingle();
            for(int j=0;j<n;j++)cap[j]=r.ReadSingle();
            sim.LoadVolumes(seed,cap,r.ReadSingle());
            int count=r.ReadInt32();
            for(int j=0;j<count;j++){
                int k=r.ReadInt32();float flux=r.ReadSingle();
                float pending=sim.Tick(k,flux);
                foreach(var v in sim.ReadVolumes())w.Write(v);
                foreach(var l in sim.ReadLastLedger()){w.Write(l.x);w.Write(l.y);w.Write(l.z);w.Write(l.w);}
                var side=sim.BoundaryAreas(k)*flux;
                if(Mathf.Abs(pending-side.x-side.y-side.z)>.0001f)throw new InvalidDataException();
                w.Write(side.x);w.Write(side.y);w.Write(side.z);
                ticks++;
            }
        }
        Debug.Log($"SNOW_GPU_READBACK {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} {ticks} steps x {n} rows");
    }
}
