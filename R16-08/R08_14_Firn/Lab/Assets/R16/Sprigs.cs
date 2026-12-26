using UnityEngine;
namespace JianXiu.R16 {
    // A row of sixteen load levels per cultivar. The projected needle strokes
    // are fixed in the local twig frame, only the snow on them expands.
    static class Sprigs {
        const int N=256,Stages=16,Variants=4;
        public static Texture2D Generate(){
            var atlas=new Texture2D(N*Stages,N*(Variants+1),TextureFormat.RGBA32,true,true){
                name="Spruce tips and retained snow",wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.26f};
            var random=new System.Random(71263);
            float Range(float a,float b)=>Mathf.Lerp(a,b,(float)random.NextDouble());
            for(int kind=0;kind<Variants;kind++){
                float[] needle=new float[N*N],green=new float[N*N],mask=new float[N*N],light=new float[N*N];
                var colors=new Color32[N*N];
                void Stroke(Vector2 a,Vector2 b,float radius,float shade,bool powder){
                    Vector2 d=b-a;float inv=1/Mathf.Max(.001f,d.sqrMagnitude);
                    int left=Mathf.Max(3,Mathf.FloorToInt(Mathf.Min(a.x,b.x)-radius-1));
                    int right=Mathf.Min(N-4,Mathf.CeilToInt(Mathf.Max(a.x,b.x)+radius+1));
                    int low=Mathf.Max(3,Mathf.FloorToInt(Mathf.Min(a.y,b.y)-radius-1));
                    int high=Mathf.Min(N-4,Mathf.CeilToInt(Mathf.Max(a.y,b.y)+radius+1));
                    for(int y=low;y<=high;y++)for(int x=left;x<=right;x++){
                        var p=new Vector2(x,y)-a;
                        float t=Mathf.Clamp01(Vector2.Dot(d,p)*inv);
                        var delta=p-t*d;
                        float r=radius*(1-(powder?.49f:.72f)*t);
                        float dist=delta.magnitude;
                        float value=powder?1-Mathf.Pow(dist/(r+.1f),1.6f):Mathf.Clamp01(r+.68f-dist);
                        int idx=y*N+x;
                        if(powder){
                            if(value>mask[idx]){
                                mask[idx]=value;
                                light[idx]=Mathf.Clamp01(shade+.25f*value+.15f*delta.y/r-.095f*delta.x/r);
                            }
                        }else if(value>needle[idx]){
                            needle[idx]=value;green[idx]=shade;
                        }
                    }
                }
                Vector2 stem=new Vector2(127,7),tip=new Vector2(Range(108,150),246);
                var elbow=Vector2.Lerp(stem,tip,.6f)+new Vector2(Range(-12,12),0);
                Vector2 Mid(float t)=>t<.6f ? Vector2.Lerp(stem,elbow,t/.6f) : Vector2.Lerp(elbow,tip,(t-.6f)/.4f);
                Stroke(stem,elbow,4,.34f,false);Stroke(elbow,tip,2,.56f,false);
                Stroke(stem+Vector2.up*8,elbow,14,.62f,true);
                Stroke(elbow,tip,8,.73f,true);
                // Sprays bifurcate off the central leader. Short needles fan
                // forward about each branchlet and sit below its snow cap.
                for(int i=0;i<32;i++){
                    var bud=Mid(Range(.08f,.98f));
                    var tiplet=bud+new Vector2(Range(-26,26),Range(7,28));
                    Stroke(bud,tiplet,1.65f,Range(.30f,.75f),false);
                    if(i%3==0)Stroke(bud,tiplet,Range(5,13),Range(.48f,.64f),true);
                }
                for(int s=0;s<2;s++){
                    float sign=s==0?-1:1;
                    float t=Range(.002f,.06f);
                    while(t<.97f){
                        var a=Mid(t);
                        float length=Range(50,108)*(1-.77f*t*t);
                        var b=a+new Vector2(sign*length,Range(12,65)*(1-t*.58f));
                        float tone=Range(.58f,1);
                        var axis=(b-a).normalized;
                        var cross=new Vector2(-axis.y,axis.x)*sign;
                        float load=Range(.39f,1);
                        Stroke(a,b,2.4f,tone*.62f,false);
                        Stroke(a+Vector2.up*3,Vector2.Lerp(a,b,.82f)+Vector2.up*4,Range(12,21)*load,Range(.41f,.68f),true);
                        for(int j=0;j<7;j++){
                            float u=(j+Range(.1f,.88f))/7;
                            float dir=j%2==0?1:-1;
                            var q=Vector2.Lerp(a,b,u);
                            var end=q+axis*Range(8,28)+dir*cross*Range(6,23);
                            var tangent=(end-q).normalized;
                            var normal=new Vector2(-tangent.y,tangent.x);
                            float tint=tone*Range(.47f,1.15f);
                            Stroke(q,end,1.6f,tint,false);
                            for(int p=0;p<17;p++){
                                var root=Vector2.Lerp(q,end,(p+Range(0,1))/17f);
                                float side=p%2==0?-1:1;
                                var point=root+tangent*Range(3,10)+normal*(side*Range(3,10));
                                Stroke(root,point,Range(.61f,1.05f),tint*Range(.61f,1.21f),false);
                            }
                            if(Range(0,1)<load+.21f){
                                var toe=q+3*Vector2.up;
                                var crown=Vector2.Lerp(q,end,Range(.34f,.93f))+Vector2.up*4;
                                Stroke(toe,crown,Range(5,13),Range(.42f,.68f),true);
                                Stroke(crown,crown+axis*5,Range(4,9),Range(.50f,.72f),true);
                            }
                        }
                        t+=Range(.043f,.103f);
                    }
                }
                var grain=new float[N*N];
                for(int i=0;i<grain.Length;i++)grain[i]=Range(-.035f,.035f);
                for(int stage=0;stage<Stages;stage++){
                    float coat=stage/15f;
                    for(int i=0;i<colors.Length;i++){
                        float u=(i%N)/256f,v=(i/N)/256f;
                        float fringe=.13f*Mathf.Sin(21*u+Mathf.Sin(v*34f+kind)*1.8f)*Mathf.Sin(17*v+.8f*kind);
                        float exposure=mask[i]+grain[i]+fringe-1.025f+.73f*coat;
                        float fill=Mathf.Min(Mathf.Clamp01(exposure*7),coat*2.42f);
                        float split=.5f+.5f*Mathf.Sin(.18f*(i%N)+kind+Mathf.Sin(.14f*(i/N))*1.6f);
                        fill*=Mathf.Lerp(.64f+.36f*split,1,Mathf.Clamp01(exposure*2.4f));
                        float lit=Mathf.Clamp01(.26f+.63f*light[i]+grain[i]*.74f);
                        var c=Color.Lerp(Color.Lerp(new Color(.022f,.059f,.041f),new Color(.085f,.148f,.077f),.20f*kind+.19f*split)*green[i],
                            new Color(.8f*lit,.84f*lit+.026f,.86f*lit+.075f),fill);
                        c.a=Mathf.Max(needle[i],fill);colors[i]=c;
                    }
                    atlas.SetPixels32(stage*N,kind*N,N,N,colors);
                }
            }
            // Broken, feathered boundaries for the separate loaded ridge.
            // Every variant uses twig-local coordinates, so it travels with the branch.
            var caps=new Color32[N*N];
            for(int j=0;j<Stages;j++){
                float seed=Range(0,200);
                for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                    float a=2*(x+.5f)/N-1,b=2*(y+.5f)/N-1;
                    float fine=Mathf.PerlinNoise(seed+a*14,81+b*17)-.5f;
                    float lump=Mathf.PerlinNoise(seed+a*2.7f,25+b*3.1f)-.5f;
                    float centre=a+.12f*Mathf.Sin(7*b+seed);
                    float distance=centre*centre*1.35f+(b+.06f)*b*1.25f;
                    float fill=Mathf.Clamp01((.81f-distance+1.12f*lump+.51f*fine)*8);
                    float shade=.83f+.085f*lump+.049f*fine-.18f*a*a;
                    caps[x+N*y]=new Color(shade*.94f,shade*.976f,shade,fill);
                }
                atlas.SetPixels32(j*N,Variants*N,N,N,caps);
            }
            atlas.Apply(true,true);return atlas;
        }
    }
}
