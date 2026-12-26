using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using FilmWriter=TianJian.BlizzardV02.Editor.PassFilmWriter;

namespace TianJian.SnowLabV3.Editor
{
    static class FilmSession
    {
        static readonly string[] Labels={"near","mid","motion","depth"};
        internal static void Start(SpecimenRoom room,string dir,Action<int> quit){
            room.StartCoroutine(Guard(Capture(room,dir,quit),dir,quit));
        }
        static IEnumerator Guard(IEnumerator run,string dir,Action<int> quit){
            while(true){object step;
                try{if(!run.MoveNext())break;step=run.Current;}catch(Exception e){(run as IDisposable)?.Dispose();File.WriteAllText(Path.Combine(dir,"exception.txt"),e.ToString());quit(5);yield break;}
                yield return step;
            }
        }
        static IEnumerator Capture(SpecimenRoom r,string dest,Action<int> quit){
            Time.captureFramerate=24;r.Automated=true;var errs=new List<string>();
            Application.LogCallback add=(m,s,t)=>{if(t==LogType.Exception||t==LogType.Error||t==LogType.Assert)errs.Add(m);};
            Application.logMessageReceived+=add;
            var selection=Environment.GetEnvironmentVariable("SNOW_FILM_FILTER")??"";
            File.WriteAllText(Path.Combine(dest,"run.txt"),Application.unityVersion+" | "+SystemInfo.graphicsDeviceType+" | "+SystemInfo.graphicsDeviceName+"\n1080p 24fps; fixed EV11; motion blur off; near/middle material samples without storm/fog.\n");
            foreach(Sample s in Enum.GetValues(typeof(Sample)))for(int mode=0;mode<(s==Sample.Field?4:3);mode++){
                string id=((int)s+1).ToString("00")+"-"+s+"-"+Labels[mode];
                if(selection.Length>0&&!id.Contains(selection))continue;
                string stem=Path.Combine(dest,id);UnityEngine.Random.InitState(17031+(int)s);
                r.ResetSample(s,true);yield return null;
                if(r.Weather)r.Weather.AutomaticLightning=false;
                for(int w=0;w<20;w++){r.Frame(mode,0);yield return null;}
                using(var csv=new StreamWriter(stem+".csv"))
                using(var film=new FilmWriter(stem,r.view,1920,1080,24)){
                    csv.WriteLine("frame,t,camera_x,camera_y,camera_z,contacts,sole_error_m,boot_clumps,boot_grains,boot_powder,displaced_m3,rim_m3,deposited_kg,roof_depth,stair_writes,pine_remaining,bend_deg,released,fragments,powder,landed,split,regrown_m3,trunk,blade,body,dry,wind,shrub_body,flash,natural,trial,fog_m,open_wind,lee_wind,local_pine_load,pine_capacity_m3,pine_released_m3,pine_ground_m3,shrub_released,shrub_powder,shrub_ground_m3,shrub_remaining,coat_writes,steel_writes");
                    int count=Mathf.RoundToInt(SpecimenRoom.Duration(s,mode)*24);
                    for(int i=0;i<count;i++){
                        float t=i/24f;r.Frame(mode,t);yield return null;film.Capture();
                        var c=r.view.transform.position;var g=r.Gait;var a=r.Architecture;var p=r.Pine;var b=r.Bush;var f=r.Weather;var surf=r.Ground;
                        csv.WriteLine(FormattableString.Invariant($"{i},{t:F3},{c.x:F3},{c.y:F3},{c.z:F3},{(g?g.Contacts:0)},{(g?g.SoleError:0):F5},{(g?g.Clumps:0)},{(g?g.Grains:0)},{(g?g.Dust:0)},{(surf?surf.DisplacedVolume:0):F7},{(surf?surf.RimVolume:0):F7},{(surf?surf.DepositedMass:0):F7},{(a?a.thickness:0):F3},{r.StairHits},{(p?p.Remaining:0):F5},{(p?p.Bend:0):F3},{(p?p.Released:0)},{(p?p.Fragments:0)},{(p?p.Powder:0)},{(p?p.Grounded:0)},{(p?p.Splits:0)},{(p?p.RegrownVolume:0):F7},{(p?p.TrunkContacts:0)},{(p?p.WeaponContacts:0)},{(p?p.BodyContacts:0)},{(p?p.DryContacts:0)},{(p?p.WindContacts:0)},{(b?b.BodyContacts:0)},{(f?f.Flash01:0):F4},{(f?f.NaturalFlashes:0)},{(f?f.TrialFlashes:0)},{(f?f.FogDistance:0):F2},{(f?f.WindAt(f.OpenWindProbe).magnitude:0):F2},{(f?f.WindAt(f.LeeWindProbe).magnitude:0):F2},{(p?p.LocalLoad01(p.ContactPoint):0):F5},{(p?p.CapacityVolume:0):F8},{(p?p.ReleasedVolume:0):F8},{(p?p.DepositedVolume:0):F8},{(b?b.Released:0)},{(b?b.Powder:0)},{(b?b.DepositedVolume:0):F8},{(b?b.Remaining:0):F5},{(g?g.CoatWrites:0)},{(g?g.SteelWrites:0)}"));
                    }
                }
                Debug.Log("Recorded standard specimen "+id);
            }
            r.ResetSample(Sample.Stairs,true);yield return null;
            using(var log=new StreamWriter(Path.Combine(dest,"regression.tsv"))){
                var target=r.Architecture.stairs[3];var neighbor=r.Architecture.stairs[2];
                var spot=target.transform.position;spot.y=target.Height(spot);var witness=neighbor.transform.position;
                float lower=neighbor.Height(witness),before=target.Height(spot);
                target.Stamp(spot+Vector3.up*.39f,Vector3.forward,true,1,0);float air=target.Height(spot);
                target.Stamp(spot,Vector3.forward,true,1,0);
                log.WriteLine("target_before_m\t"+before.ToString("R",CultureInfo.InvariantCulture));log.WriteLine("target_after_m\t"+target.Height(spot));
                log.WriteLine("above_surface_rejected\t"+(Mathf.Abs(air-before)<.00001f));
                log.WriteLine("independent_tread_unchanged\t"+(Mathf.Abs(neighbor.Height(witness)-lower)<.00001f));
                log.WriteLine("target_compressed\t"+(target.Height(spot)<before-.001f));
                log.WriteLine("rim_m3\t"+target.RimVolume+"\ndisplaced_m3\t"+target.DisplacedVolume);
                // Same horizontal coordinates at two heights, separate receiver instances.
                var above=new GameObject("Stacked receiving surface").AddComponent<SnowPatch>();
                above.transform.position=target.transform.position+Vector3.up;above.Configure(1,1,.18f,65);
                float under=target.Height(spot);var upper=spot;upper.y=above.Height(spot);
                above.Stamp(upper,Vector3.forward,false,.90f,0);
                log.WriteLine("stack_isolated\t"+(Mathf.Abs(target.Height(spot)-under)<.00001f&&above.Height(spot)<upper.y-.001f));UnityEngine.Object.Destroy(above.gameObject);
            }
            FieldSection.Capture(dest);
            File.WriteAllText(Path.Combine(dest,"pine-repeat.tsv"),PineRepeatProbe.Run());
            Application.logMessageReceived-=add;File.WriteAllLines(Path.Combine(dest,"errors.txt"),errs);
            File.WriteAllText(Path.Combine(dest,"done.txt"),"finished");quit(errs.Count==0?0:3);
        }
    }
}
