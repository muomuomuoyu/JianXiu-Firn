using UnityEngine;

namespace TianJian.BlizzardV02
{
    public static class SnowSpellInteraction
    {
        public static bool Impact(RaycastHit hit,float diameter,float pressure,bool heat = false)
        {
            var receiver=SnowReceiver.For(hit.collider);
            if (!receiver || diameter<=0 || !receiver.TryDepth(hit.point,hit.normal,out var depth) || depth<.002f) return false;
            return SnowContacts.Apply(receiver,hit.point,hit.normal,Vector3.forward,Vector2.one*diameter,pressure,
                                      heat?SnowStampShape.Heat:SnowStampShape.Impact,heat ? 0 : pressure);
        }
        // from/to are actual world-space sweep points at the surface. Explicit bounds limit long spell paths.
        public static int Sweep(Vector3 from,Vector3 to,float width,float pressure,LayerMask mask,Transform ignore = null)
        {
            if (width<=0 || (to-from).sqrMagnitude<.00001f) return 0;
            Vector3 axis=to-from;
            int steps=Mathf.Clamp(Mathf.CeilToInt(axis.magnitude/Mathf.Max(.035f,width*.5f)),1,256);
            int accepted=0;
            for(int i=0;i<=steps;i++)
            {
                var probe=Vector3.Lerp(from,to,(float)i/steps);
                if (!SnowContacts.Probe(probe,ignore,mask,.04f,out var hit)) continue;
                if (SnowContacts.Apply(hit.receiver,hit.hit.point,hit.hit.normal,axis,new Vector2(width,width*1.45f),
                                       pressure,SnowStampShape.Blade,i%6==0?pressure*.45f:0)) accepted++;
            }
            return accepted;
        }
        public static void Gust(Vector3 center,float radius,Vector3 velocity,float seconds)
        {
            var weather=WeatherManager.Active;
            if(weather && weather.TryGetComponent<WindField>(out var wind)) wind.AddGust(center,radius,velocity,seconds);
        }
    }
}
