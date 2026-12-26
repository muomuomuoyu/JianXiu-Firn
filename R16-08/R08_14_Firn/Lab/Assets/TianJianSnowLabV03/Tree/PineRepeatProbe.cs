using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace TianJian.SnowLabV3
{
    // Called after recording, outside timed frames. An isolated pine is struck at the same
    // branch-local marker through the public blade path, also while its rest sag changes.
    public static class PineRepeatProbe
    {
        static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
        public static string Run()
        {
            var log=new StringBuilder("hit\tmarker_load_pre\tmarker_load_post\treleased_m3\tnew_fragments\tdry_events\tweapon_hits\n");
            var go=new GameObject("Isolated repeat contact");
            try{
                var p=go.AddComponent<BranchSpecimen>();
                go.transform.position=new Vector3(30,0,60);
                p.prevailingWind=Vector3.zero;p.GroundHeight=_=>0;
                p.Configure(false);
                int dryStreak=0;
                float first=0,afterReload=0;
                for(int n=1;n<=64 && dryStreak<3;n++){
                    bool dry=Strike(p,log,n.ToString(Culture),out float loss);
                    if(n==1)first=loss;
                    dryStreak=dry?dryStreak+1:0;
                }
                float empty=p.LocalLoad01(p.ContactPoint);
                for(int i=0;i<36;i++)p.Snowfall(.16f,.085f);
                float fresh=p.LocalLoad01(p.ContactPoint);
                Strike(p,log,"after_snowfall",out afterReload);
                float balance=Mathf.Abs(p.CapacityVolume*(1-p.Remaining)-(p.ReleasedVolume-p.RegrownVolume));
                bool pass=first>.00001f && dryStreak==3 && empty<.003f && fresh>.98f && afterReload>.00001f && balance<.00002f;
                log.AppendFormat(Culture,"dry_streak\t{0}\nempty_marker\t{1:F6}\nrecovered_marker\t{2:F6}\nmass_balance_residual_m3\t{3:F9}\npassed\t{4}\n",dryStreak,empty,fresh,balance,pass);
            }
            finally{UnityEngine.Object.Destroy(go);}
            return log.ToString();
        }
        static bool Strike(BranchSpecimen p,StringBuilder log,string label,out float loss)
        {
            var contact=p.ContactPoint;float before=p.LocalLoad01(contact);
            int count=p.WeaponContacts,chunks=p.Fragments,dry=p.DryContacts;
            float released=p.ReleasedVolume;
            p.Blade(contact,contact,1.55f);
            for(int i=0;i<48;i++)p.Advance(1f/24f,false);
            loss=p.ReleasedVolume-released;
            int fragments=p.Fragments-chunks;
            log.AppendFormat(Culture,"{0}\t{1:F6}\t{2:F6}\t{3:F9}\t{4}\t{5}\t{6}\n",
                label,before,p.LocalLoad01(p.ContactPoint),loss,fragments,p.DryContacts-dry,p.WeaponContacts-count);
            return p.WeaponContacts==count+1 && p.DryContacts==dry+1 && fragments==0 && loss<.0000011f;
        }
    }
}
