using UnityEngine;

namespace TianJian.SnowLabV3
{
    // One perimeter drives the leather outsole, the contact polygon and its mirrored counterpart.
    internal static class BootSole
    {
        internal static readonly Vector2[] Right={
            new Vector2(-.030f,-.143f),new Vector2(-.051f,-.134f),new Vector2(-.059f,-.113f),
            new Vector2(-.060f,-.083f),new Vector2(-.051f,-.050f),new Vector2(-.042f,-.016f),
            new Vector2(-.047f,.013f),new Vector2(-.065f,.050f),new Vector2(-.070f,.086f),
            new Vector2(-.061f,.126f),new Vector2(-.044f,.151f),new Vector2(-.016f,.162f),
            new Vector2(.011f,.159f),new Vector2(.043f,.140f),new Vector2(.061f,.111f),
            new Vector2(.072f,.071f),new Vector2(.070f,.036f),new Vector2(.061f,-.002f),
            new Vector2(.053f,-.052f),new Vector2(.055f,-.101f),new Vector2(.050f,-.128f),
            new Vector2(.036f,-.142f),new Vector2(.005f,-.147f)};
        internal static float Distance(float x,float z,bool left)
        {
            if(left)x=-x;
            var p=new Vector2(x,z); float d=1;bool inside=false;
            for(int i=0,j=Right.Length-1;i<Right.Length;j=i++)
            {
                var a=Right[i];var b=Right[j];var e=b-a;
                var delta=p-a;var nearest=delta-e*Mathf.Clamp01(Vector2.Dot(delta,e)/e.sqrMagnitude);
                d=Mathf.Min(d,nearest.sqrMagnitude);
                if((a.y>z)!=(b.y>z) && x<(b.x-a.x)*(z-a.y)/(b.y-a.y)+a.x)inside=!inside;
            }
            return Mathf.Sqrt(d)*(inside?-1:1);
        }
    }
}
