using System;
using System.IO;
using System.Globalization;
using UnityEngine;

namespace TianJian.SnowLabV3.Editor
{
    internal static class FieldSection
    {
        public static void Capture(string folder)
        {
            // Same 5 m geometry and sample density as the close-up rig. Use an isolated receiver so that
            // these laboratory pressure loads do not alter the already-recorded traveller path.
            var node=new GameObject("Outsole section sampling");
            node.transform.position=new Vector3(0,5,0);
            try
            {
                var field=node.AddComponent<SnowPatch>();
                field.Configure(5,5,.22f,321);
                var center=node.transform.position+new Vector3(.35f,0,-.55f);
                const int points=101;
                var bands=new[]{-.084f,-.019f,.078f};
                var names=new[]{"heel","arch","forefoot"};
                var pressure=new[]{0f,.35f,.72f,1f};
                var y=new float[4,3,points];var comp=new float[4,3,points];
                var displaced=new float[4];var heaped=new float[4];
                for(int load=0;load<pressure.Length;load++)
                {
                    if(load>0){
                        center.y=field.Height(center);
                        field.Stamp(center,Vector3.forward,false,pressure[load],0);
                        field.Flush();
                    }
                    displaced[load]=field.DisplacedVolume;heaped[load]=field.RimVolume;
                    for(int section=0;section<bands.Length;section++)for(int i=0;i<points;i++)
                    {
                        var p=center+new Vector3((i-50)*.0032f,0,bands[section]);
                        y[load,section,i]=field.Height(p)-node.transform.position.y;
                        comp[load,section,i]=field.Compactness(p);
                    }
                }
                using(var writer=new StreamWriter(Path.Combine(folder,"foot-sections.csv"))){
                    writer.WriteLine("load,band,lateral_m,longitudinal_m,before_depth_m,after_depth_m,delta_m,packing,displaced_m3,rim_m3");
                    for(int load=0;load<pressure.Length;load++)for(int section=0;section<bands.Length;section++)for(int i=0;i<points;i++)
                        writer.WriteLine(FormattableString.Invariant($"{pressure[load]:F2},{names[section]},{(i-50)*.0032f:F4},{bands[section]:F4},{y[0,section,i]:F6},{y[load,section,i]:F6},{(y[load,section,i]-y[0,section,i]):F6},{comp[load,section,i]:F6},{displaced[load]:F8},{heaped[load]:F8}"));
                }
            }
            finally{UnityEngine.Object.Destroy(node);}
        }
    }
}
