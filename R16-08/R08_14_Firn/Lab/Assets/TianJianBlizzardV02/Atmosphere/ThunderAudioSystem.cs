using UnityEngine;

namespace TianJian.BlizzardV02
{
    [DisallowMultipleComponent]
    public sealed class ThunderAudioSystem : MonoBehaviour
    {
        readonly AudioSource[] voices = new AudioSource[6];
        readonly double[] busyUntil = new double[6];
        GameObject soundRoot;
        public float LastDelay { get; private set; }
        public int ScheduledEvents { get; private set; }

        void Awake()
        {
            if(soundRoot) return;
            soundRoot = new GameObject("Thunder reflections");
            soundRoot.transform.SetParent(transform,false);
            for(int i=0;i<voices.Length;i++)
            {
                var child = new GameObject("Thunder voice "+(i+1));
                child.transform.SetParent(soundRoot.transform,false);
                var voice=voices[i]=child.AddComponent<AudioSource>();
                voice.playOnAwake=false;
                voice.spatialBlend=.78f;
                voice.dopplerLevel=0;
                voice.rolloffMode=AudioRolloffMode.Linear;
                voice.minDistance=40;
                voice.maxDistance=1400;
                var echo=child.AddComponent<AudioEchoFilter>();
                echo.delay=290+i*47;
                echo.decayRatio=.28f;
                echo.wetMix=.22f;
                echo.dryMix=1f;
            }
        }

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if(!soundRoot && transform.Find("Thunder reflections") is Transform existing) soundRoot=existing.gameObject;
            if(!soundRoot || voices[0]) return;
            for(int i=0;i<voices.Length;i++) voices[i]=soundRoot.transform.GetChild(i).GetComponent<AudioSource>();
        }

        public void Schedule(WeatherProfile profile, Vector3 strike, float distance)
        {
            if(!isActiveAndEnabled || !profile) return;
            AudioClip[] clips = distance < 125f ? profile.nearThunder : profile.farThunder;
            if(clips==null || clips.Length==0) clips=distance<125f ? profile.farThunder : profile.nearThunder;
            if(clips==null || clips.Length==0) return;
            int index=Random.Range(0,clips.Length);
            AudioClip clip=null;
            for(int i=0;i<clips.Length && !clip;i++) clip=clips[(index+i)%clips.Length];
            if(!clip) return;
            double now=AudioSettings.dspTime;
            int slot=-1;
            for(int i=0;i<voices.Length;i++) if(busyUntil[i]<=now) { slot=i; break; }
            if(slot<0) return;
            var voice=voices[slot];
            voice.transform.position=strike;
            voice.clip=clip;
            voice.pitch=Random.Range(.86f,1.08f)*Mathf.Lerp(1f,.88f,Mathf.InverseLerp(85f,350f,distance));
            voice.volume=profile.thunderVolume*Random.Range(.74f,1f)*Mathf.Lerp(1f,.54f,Mathf.InverseLerp(55,330,distance));
            LastDelay=distance/343f;
            voice.PlayScheduled(now+LastDelay);
            busyUntil[slot]=now+LastDelay+clip.length/voice.pitch+1.5;
            ScheduledEvents++;
        }

        void OnDisable()
        {
            for(int i=0;i<voices.Length;i++) { if(voices[i]) voices[i].Stop(); busyUntil[i]=0; }
        }
        void OnDestroy() { if(soundRoot) Destroy(soundRoot); }
    }
}
