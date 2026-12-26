using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace TianJian.SnowLabV3
{
    internal sealed class WeatherBasin
    {
        readonly StormSpecimen storm;
        readonly Random rng = new Random(317942);
        readonly Material granite, snow, timber, needles, cloth, wool, lining;
        readonly List<Mesh> ribbons=new List<Mesh>();
        readonly List<Vector3> roots=new List<Vector3>();
        readonly List<float> lengths=new List<float>();
        readonly Vector3[] ribbonVertices=new Vector3[26];
        readonly List<Transform> willow = new List<Transform>();
        float lastMotion=-1;
        internal float Deflection { get; private set; }

        internal WeatherBasin(StormSpecimen owner)
        {
            storm=owner;
            snow=Lit("Wind packed valley snow",new Color(.88f,.92f,.95f),.23f);
            granite=Lit("Mica schist",new Color(.22f,.26f,.29f),.31f);
            timber=Lit("Weathered red cedar",new Color(.19f,.13f,.095f),.21f);
            needles=Lit("Alpine fir crowns",new Color(.10f,.16f,.16f),.23f);
            cloth=Lit("Indigo travellers coat",new Color(.131f,.19f,.23f),.19f);
            wool=Lit("Coal wool folds",new Color(.070f,.086f,.11f),.16f);
            lining=Lit("Faded ochre woven edge",new Color(.44f,.24f,.105f),.16f);
            SetTexture(snow,.40f,126); SnowNormal(); SetTexture(granite,.81f,81); SetTexture(cloth,.67f,52);
            Terrain();
            Outcrop();
            Forest();
            Figure(new Vector3(-1.36f,.0f,1.16f));
            Willow(new Vector3(-3.72f,-.04f,3.54f));
            Vector3 marker=new Vector3(3.55f,.015f,4.76f);
            var mast=new Build(); mast.Taper(marker,marker+new Vector3(.045f,1.62f,.03f),.046f,.029f,8);
            storm.Surface("Pass marker",mast.Mesh(),timber,true);
            Ribbon(marker+new Vector3(.04f,1.52f,.03f),1.08f,lining,"Lee-side wind pennon");
            Ribbon(new Vector3(-1.40f,1.37f,1.16f),.74f,lining,"Traveller scarf free tail");
            Pavilion();
        }

        Material Lit(string n,Color c,float smooth)
        {
            var m=storm.Own(new Material(Shader.Find("HDRP/Lit")){name=n});
            m.SetColor("_BaseColor",c); m.SetFloat("_Smoothness",smooth);
            m.SetFloat("_Metallic",0); m.enableInstancing=true;
            return m;
        }

        void SetTexture(Material mat,float contrast,int seed)
        {
            const int size=128;
            var tex=storm.Own(new Texture2D(size,size,TextureFormat.RGBA32,true,true){name=mat.name+" granular albedo",wrapMode=TextureWrapMode.Repeat});
            var colors=new Color32[size*size];
            var r=new Random(seed);
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                float a=2*Mathf.PI*x/size,b=2*Mathf.PI*y/size;
                float s=.68f+.12f*Mathf.Sin(2*a+.94f*Mathf.Sin(3*b))+.11f*Mathf.Sin(3*b+2*Mathf.Sin(3*a))
                    +.045f*Mathf.Cos(9*b+4*Mathf.Sin(a+b))+(float)r.NextDouble()*.17f;
                byte v=(byte)(255*Mathf.Clamp01(1-contrast+contrast*s));
                colors[x+size*y]=new Color32(v,v,v,255);
            }
            tex.SetPixels32(colors); tex.Apply(true,true); mat.SetTexture("_BaseColorMap",tex);
        }

        static float N(float x,float z) => Mathf.PerlinNoise(x,z)-.5f;

        void SnowNormal()
        {
            const int n=256;
            var h=new float[n*n]; var pixels=new Color32[n*n];
            var random=new Random(7746);
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            {
                float a=x*2*Mathf.PI/n,b=y*2*Mathf.PI/n;
                float spine=Mathf.Pow(Mathf.Max(0,Mathf.Sin(3*b+2*Mathf.Sin(a)+.9f*Mathf.Sin(2*a-b))),3);
                h[x+n*y]=.49f*spine+.20f*Mathf.Sin(6*b+.8f*Mathf.Sin(5*a))
                    +.09f*Mathf.Sin(15*b+3*Mathf.Cos(5*a))+.14f*(float)random.NextDouble();
            }
            for(int y=0;y<n;y++) for(int x=0;x<n;x++)
            {
                float dx=h[(x+1)%n+y*n]-h[(x+n-1)%n+y*n];
                float dy=h[x+((y+1)%n)*n]-h[x+((y+n-1)%n)*n];
                var normal=new Vector3(-dx,-dy,1.08f).normalized;
                pixels[x+n*y]=new Color(normal.x*.5f+.5f,normal.y*.5f+.5f,normal.z*.5f+.5f,1);
            }
            var tex=storm.Own(new Texture2D(n,n,TextureFormat.RGBA32,true,true){name="Wind ridges and crystalline relief",wrapMode=TextureWrapMode.Repeat,anisoLevel=6});
            tex.SetPixels32(pixels);tex.Apply(true,true);snow.SetTexture("_NormalMap",tex);
            snow.SetFloat("_NormalMapSpace",0);snow.SetFloat("_NormalScale",.95f);
            snow.EnableKeyword("_NORMALMAP");snow.EnableKeyword("_NORMALMAP_TANGENT_SPACE");
        }

        internal static float Height(float x,float z)
        {
            float foreground=Mathf.SmoothStep(0,1,Mathf.InverseLerp(6,19,Mathf.Abs(x)));
            float distant=Mathf.SmoothStep(0,1,Mathf.InverseLerp(10,31,z));
            float shoulders=foreground*(1.9f+3.1f*distant);
            // Separate receding folds with steep rock ribs and incised saddles.
            float ridge=0;
            for(int j=0;j<3;j++)
            {
                float axis=42+23*j+5.1f*Mathf.Sin(x*.067f+j*1.6f)+7.1f*N(x*.075f+9,j+1);
                float spine=Mathf.Exp(-Mathf.Pow((z-axis)/(9+j*2.7f),2));
                float ribs=1-Mathf.Abs(2*N(x*.103f+j*27,z*.046f+8));
                float crest=5+j*4.6f+7.6f*ribs*ribs+8.8f*N(x*.035f+19*j,z*.029f+3);
                ridge+=spine*crest;
            }
            float scours=foreground*.58f+distant*.95f;
            float field=Mathf.SmoothStep(0,1,Mathf.Clamp01((Mathf.Abs(x)+Mathf.Abs(z-2))*.30f));
            float wave=.25f*x-2.45f*z+1.6f*Mathf.Sin(.37f*x)+2.35f*N(x*.20f+13,z*.37f+4);
            float dune=.019f+.084f*Mathf.Pow(Mathf.Max(0,Mathf.Sin(wave)),3)*field;
            dune+=.052f*N(x*.87f+21,z*.56f+9)+.085f*N(x*.19f+4,z*.23f+11);
            return -.039f+dune+shoulders+ridge+scours*(1.65f*N(x*.13f+16,z*.14f+11)+.34f*N(x*.42f+12,z*.38f+3));
        }

        void Terrain()
        {
            var b=new Build();
            const int nx=113,nz=101;
            for (int j=0;j<nz;j++) for(int i=0;i<nx;i++)
            {
                float u=2*i/(nx-1f)-1,v=(j-29)/71f;
                float x=16*u+114*u*u*u,z=16*v+114*v*Mathf.Abs(v);
                b.V(new Vector3(x,Height(x,z),z),new Vector2(x/1.82f,z/1.82f));
                if(i>0&&j>0){int k=j*nx+i; b.Q(k-nx-1,k-1,k,k-nx);}
            }
            var terrain=b.Mesh();terrain.RecalculateTangents();
            var surface=storm.Surface("Wind-cut basin and northern ridgeline",terrain,snow,true);
            surface.gameObject.AddComponent<MeshCollider>().sharedMesh=surface.GetComponent<MeshFilter>().sharedMesh;
        }

        void Outcrop()
        {
            var rock=new Build(); var cap=new Build();
            for (int k=0;k<8;k++)
            {
                float a=k*1.97f, spread=k==0?0:Range(.45f,1.02f);
                var p=new Vector3(.38f+Mathf.Cos(a)*spread,0,3.42f+1.12f*Mathf.Sin(a)*spread);
                float h=k==0?2.36f:Range(.69f,1.56f);
                Boulder(rock,cap,p,new Vector3(Range(.52f,1.01f),h,Range(.61f,1.11f)),k);
            }
            // Partially buried low blocks distribute the snow/stone contrast across the middle distance.
            for(int k=0;k<29;k++)
            {
                float x=Range(-25,25),z=Range(9,39);
                if(Mathf.Abs(x)<4 && z<19) continue;
                float scale=Range(.4f,1.62f);
                Boulder(rock,cap,new Vector3(x,Height(x,z)-.06f,z),new Vector3(scale*1.38f,scale*.93f,scale),k+11);
            }
            var obstacle=storm.Surface("Fractured rock and physical lee of the pass",rock.Mesh(),granite,true);
            obstacle.gameObject.AddComponent<MeshCollider>().sharedMesh=obstacle.GetComponent<MeshFilter>().sharedMesh;
            storm.Surface("Snow carried over the rock lip",cap.Mesh(),snow,true);
        }

        void Boulder(Build r,Build c,Vector3 center,Vector3 size,int seed)
        {
            const int count=10;
            int a0=r.v.Count,c0=c.v.Count;
            var top=new Vector3[count]; float phi=seed*.947f;
            for(int level=0;level<4;level++) for(int i=0;i<count;i++)
            {
                float a=i*Mathf.PI*2/count+phi, irregular=.85f+.13f*Mathf.Sin(i*2.7f+seed)+.065f*Mathf.Cos(i*4.3f+seed*.79f);
                float ring=level==0?.79f:level==1?1.03f:level==2?.91f:.63f;
                float y=level==0?-.12f:level==1?.25f:level==2?.67f:.85f;
                Vector3 p=center+new Vector3(Mathf.Cos(a)*size.x*ring*irregular-size.x*y*.14f,size.y*(y+.057f*Mathf.Sin(a*2.1f+seed)),
                    Mathf.Sin(a)*size.z*ring*irregular);
                r.V(p,new Vector2(i*.23f,level*.35f));
                if(level==3) top[i]=p;
            }
            for(int j=0;j<3;j++) for(int i=0;i<count;i++)
            { int a=a0+j*count+i,b=a0+j*count+(i+1)%count; r.Q(a,a+count,b+count,b); }
            // Continuous wind-shifted cap wraps the lee edge down further than the windward edge.
            for(int j=0;j<2;j++) for(int i=0;i<count;i++)
            {
                Vector3 p=top[i]; var radial=Vector3.ProjectOnPlane(p-center,Vector3.up);
                float leeward=Mathf.Clamp01(.5f+radial.x/Mathf.Max(.10f,size.x));
                p+=radial*(j==0?.18f:-.22f);
                p.y+=size.y*(j==0?-Mathf.Lerp(.022f,.14f,leeward):.064f);
                c.V(p,new Vector2(p.x,p.z));
            }
            var crown=center+new Vector3(-size.x*.10f,size.y*.982f,.025f);
            int summit=c.V(crown,new Vector2(crown.x,crown.z));
            for(int i=0;i<count;i++)
            {
                int j=(i+1)%count;
                c.Q(c0+i,c0+count+i,c0+count+j,c0+j);
                c.T(c0+count+i,summit,c0+count+j);
            }
        }

        float Range(float min,float max) => Mathf.Lerp(min,max,(float)rng.NextDouble());

        void Pavilion()
        {
            Vector3 p=storm.PavilionBase, half=StormSpecimen.PavilionHalf;
            var wood=new Build();var stone=new Build();var tiles=new Build();var cover=new Build();
            float eave=half.y+.22f;
            // Offset windward screen shelters the open bench beneath a double-pitched tile canopy.
            Vector3[] bases=new Vector3[4];
            for(int i=0;i<4;i++)
            {
                var b=p+new Vector3((i&1)==0?-half.x:half.x,0,(i&2)==0?-half.z:half.z);
                bases[i]=b;
                stone.Taper(b-Vector3.up*.03f,b+Vector3.up*.15f,.155f,.175f,12);
                wood.Taper(b+Vector3.up*.13f,b+Vector3.up*eave,.108f,.088f,12);
                wood.Box(b+Vector3.up*(eave-.19f),new Vector3(.35f,.13f,.29f));
                for(int s=-1;s<=1;s+=2)
                    wood.Taper(b+Vector3.up*(eave-.38f),b+new Vector3(.36f*s,eave-.11f,0),.050f,.045f,6);
            }
            for(int side=-1;side<=1;side+=2)
            {
                wood.Box(p+new Vector3(0,eave-.075f,side*half.z),new Vector3(half.x*2+.32f,.17f,.155f));
                wood.Box(p+new Vector3(side*half.x,eave-.075f,0),new Vector3(.155f,.17f,half.z*2+.32f));
            }
            var panel=p+new Vector3(-half.x,.65f,0);
            wood.Box(panel,new Vector3(.092f,1.07f,half.z*1.94f));
            for(int j=0;j<9;j++)
            {
                float z=Mathf.Lerp(-half.z*.93f,half.z*.93f,j/8f);
                wood.Box(p+new Vector3(-half.x,1.53f,z),new Vector3(.066f,.77f,.037f));
            }
            wood.Box(p+new Vector3(-half.x,1.59f,0),new Vector3(.075f,.052f,2*half.z));
            wood.Box(p+new Vector3(-.72f,.45f,.13f),new Vector3(.42f,.085f,1.57f));
            for(int j=-1;j<=1;j+=2)wood.Box(p+new Vector3(-.72f,.22f,.13f+j*.52f),new Vector3(.21f,.43f,.16f));
            var wallRenderer=storm.Surface("Timber station, four columns and windward screen",wood.Mesh(),timber,true);
            var screen=wallRenderer.gameObject.AddComponent<BoxCollider>();screen.center=panel;screen.size=new Vector3(.13f,1.23f,half.z*2);
            storm.Surface("Stone post bases",stone.Mesh(),granite,true);
            const float wide=1.98f,run=1.53f;
            float SurfaceHeight(float x,float z)
            {
                float u=Mathf.Abs(z/run),tip=Mathf.Pow(Mathf.Abs(x/wide),4);
                return eave+.21f+.81f*Mathf.Pow(1-u,1.35f)+tip*(.08f+.23f*u*u);
            }
            const int nx=100,nz=40;
            for(int j=0;j<=nz;j++)for(int i=0;i<=nx;i++)
            {
                float x=Mathf.Lerp(-wide,wide,(float)i/nx),z=Mathf.Lerp(-run,run,(float)j/nz);
                float crest=.5f+.5f*Mathf.Cos((x+wide)*Mathf.PI*2/.203f);
                float flute=.049f*crest*crest+.011f*Mathf.Repeat(Mathf.Abs(z)/.255f,1f);
                float h=SurfaceHeight(x,z);
                tiles.V(p+new Vector3(x,h+flute,z),new Vector2(x*2,z*2));
                float n=Mathf.PerlinNoise(x*1.45f+21.4f,z*2.15f+58.2f);
                float depth=.058f+.085f*n+.045f*(x/wide)-.014f*crest;
                float lip=Mathf.Min(wide-Mathf.Abs(x),run-Mathf.Abs(z));
                float exposed=Mathf.SmoothStep(0,1,Mathf.Clamp01((lip-.035f-.11f*n)/.25f));
                cover.V(p+new Vector3(x,h+flute*.37f+depth*exposed-.028f,z),new Vector2(x/1.82f,z/1.82f));
                if(i==0||j==0)continue;
                int k=j*(nx+1)+i;
                tiles.Q(k-nx-2,k-1,k,k-nx-1);cover.Q(k-nx-2,k-1,k,k-nx-1);
            }
            // The dark curved fascia and ridge provide scale cues visible during a local flash.
            for(int side=-1;side<=1;side+=2)
            {
                int start=tiles.v.Count;
                for(int i=0;i<=nx;i++)
                {
                    float x=Mathf.Lerp(-wide,wide,(float)i/nx),z=side*run;
                    float h=SurfaceHeight(x,z);tiles.V(p+new Vector3(x,h+.027f,z));tiles.V(p+new Vector3(x,h-.070f,z));
                    if(i>0){int k=start+2*i;if(side>0)tiles.Q(k-2,k-1,k+1,k);else tiles.Q(k,k+1,k-1,k-2);}
                }
            }
            for(int i=0;i<26;i++)
            {
                float x0=Mathf.Lerp(-wide-.06f,wide+.06f,i/26f),x1=Mathf.Lerp(-wide-.06f,wide+.06f,(i+1)/26f);
                tiles.Taper(p+new Vector3(x0,SurfaceHeight(x0,0)+.064f,0),p+new Vector3(x1,SurfaceHeight(x1,0)+.064f,0),.085f,.078f,8);
            }
            var clay=Lit("Smoke glazed roof tile",new Color(.14f,.22f,.24f),.41f);
            storm.Surface("Wet tile flutes, lifted eaves and ridge caps",tiles.Mesh(),clay,true);
            var skin=cover.Mesh();skin.RecalculateTangents();storm.Surface("Drifted station roof",skin,snow,true);
            var mast=new Build();var witness=p+new Vector3(-half.x-.91f,0,-.06f);
            mast.Taper(witness,witness+Vector3.up*1.59f,.026f,.019f,7);
            storm.Surface("Windward silk attachment",mast.Mesh(),timber,true);
            Ribbon(witness+Vector3.up*1.52f,.67f,lining,"Exposed station ribbon");
            Ribbon(bases[1]+Vector3.up*1.52f+Vector3.forward*.14f,.67f,lining,"Screened station ribbon");
        }

        void Forest()
        {
            var (stems,crowns)=BuildForest(rng,98,Height,false);
            storm.Surface("Remote subalpine spruce trunks",stems,timber,true);
            storm.Surface("Layered mountain timberline",crowns,needles,false);
        }

        internal static (Mesh,Mesh) BuildForest(Random seed,int count,Func<float,float,float> bed,bool gallery,List<Vector4> trees=null,List<Vector3> survey=null)
        {
            float Range(float min,float max)=>Mathf.Lerp(min,max,(float)seed.NextDouble());
            var stems=new Build{projectBark=survey!=null};
            var crowns=survey==null?new Build():null;
            int Record(Vector3 p){
                if(survey==null)return crowns.V(p);
                survey.Add(p);return survey.Count-1;
            }
            // Append two sheltered spruces behind the side galleries. Keep the
            // original random stream for the distant forest unchanged.
            int courtyard=gallery&&trees!=null?2:0;
            for(int k=0;k<count+courtyard;k++)
            {
                bool near=k>=count;
                float z=gallery?Range(-19,75):Range(9,57),x=gallery?Range(-76,76):Range(-40,40);
                if(near){x=k==count?11.51f:-11.62f;z=k==count?3.48f:4.08f;}
                if(Mathf.Abs(x)<6 && z<25) continue;
                if(!near&&gallery&&(Mathf.Abs(x)<22&&z<21||Mathf.PerlinNoise(x*.076f+80,z*.076f+50)<.35f))continue;
                float h=Range(2.15f,6.65f),lean=Range(.012f,.070f);
                if(gallery)h*=1.32f;
                if(near){h=k==count?13.42f:12.96f;lean=.009f;}
                int habit=gallery?(k*17+Mathf.FloorToInt(Mathf.Abs(x+z)*31))%3:0;
                float turn=gallery?Mathf.Repeat(k*2.399963f,2*Mathf.PI):0;
                var drift=new Vector3(Mathf.Cos(turn),0,Mathf.Sin(turn))*lean;
                Vector3 Trunk(float t)=>h*(Vector3.up*t+drift*(gallery?t*t:t));
                var foot=new Vector3(x,bed(x,z)-(gallery?.30f:0),z);
                  trees?.Add(new Vector4(x,foot.y,z,h));
                  if(gallery){
                      for(int segment=0;segment<5;segment++){
                          float a=segment*.19f,b=a+.19f;
                          float Radius(float t)=>h*(.0028f+.020f*Mathf.Pow(1-t,1.32f)+.008f*Mathf.Exp(-27*t));
                          stems.Taper(foot+Trunk(a),foot+Trunk(b),Radius(a),Radius(b),12);
                      }
                  }else stems.Taper(foot,foot+new Vector3(h*lean,trees!=null?h*.90f:h,0),h*.023f,h*.003f,trees!=null?10:5);
                float phase=Range(0,6);
                for(int tier=0;tier<8;tier++)
                {
                    float u=.15f+tier*.106f;
                    if(gallery)u+=.026f*Mathf.Sin(2.4f*tier+turn)+(habit==1?.125f:habit==2?-.042f:0)*(1-tier/7f);
                    int spokes=6+(tier%3);
                    for(int j=0;j<spokes;j++)
                    {
                        float a=phase+tier*1.85f+j*Mathf.PI*2/spokes+Range(-.16f,.16f);
                        var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                        var side=Vector3.Cross(Vector3.up,dir);
                        float level=u+Range(-.027f,.027f);
                        var root=gallery?foot+Trunk(level):foot+new Vector3(h*lean*u,h*level,0);
                        float span=h*(1-u)*Range(.18f,.39f), warp=Range(-.25f,.25f);
                        if(gallery){
                            float habitWidth=habit==0?.93f:habit==1?1.31f:.76f;
                            float gap=Mathf.Sin(3.1f*a+2.7f*tier+turn);
                            span*=habitWidth*Mathf.Lerp(.54f,1.19f,Mathf.SmoothStep(0,1,(gap+1)*.86f));
                            warp+=.13f*Mathf.Cos(2*a+turn);
                        }
                        // Leave the masonry side of the crown clear. Only high
                        // whorls reach across the eave, lower ones catch slips.
                        if(near){
                            float inward=-Mathf.Sign(x)*dir.x;
                            // Above the eave give unobstructed sunlit branches
                            // the same lateral reach as free-standing spruces.
                            if(root.y>8.38f && inward>.42f)
                                span=Mathf.Max(span,Mathf.Min(2.68f,(h+foot.y-root.y)*.65f));
                            float clear=root.y>8.38f?9.02f:root.y<4.64f?9.85f:10.76f;
                            float limit=(Mathf.Abs(root.x)-clear)/Mathf.Max(.12f,inward+Mathf.Abs(warp*side.x)*.55f);
                            span=Mathf.Min(limit,span);
                        }
                        var prior=root;
                        for(int tuft=0;tuft<3;tuft++)
                        {
                            float d=gallery?.025f+tuft*.289f:.18f+tuft*.25f;
                            Vector3 v=root+dir*span*d+side*(warp*d*d*span)-Vector3.up*(h*.067f*Mathf.Sin(d*2.4f));
                            float width=span*(1-d)*(gallery?Range(.18f,.30f):Range(.12f,.29f));
                            if(gallery){
                                float droop=habit==1?-.038f:habit==2?.048f:.006f;
                                v+=Vector3.up*span*(.17f*d*d-droop*d-.071f*Mathf.Sin(a+turn)*d);
                            }
                            int id=Record(v);
                            if(gallery){
                                // End the woody axis inside a bud of the actual
                                // bent pad. A separate stiff taper used to float
                                // horizontally through the drooping branch.
                                if(tuft==0)prior=root;
                                if(tuft==1){
                                    var crotch=v-Vector3.up*(h*.003f);
                                    stems.Taper(prior,crotch,h*.0045f,h*.00235f,5);
                                    prior=crotch;
                                }
                                if(tuft==2)stems.Taper(prior,v-Vector3.up*(h*.004f),h*.00235f,h*.00068f,4);
                            }
                            Record(v+dir*span*.23f-side*width+Vector3.down*h*Range(.022f,.072f));
                            Record(v+dir*span*Range(.32f,.46f)+Vector3.up*h*Range(-.04f,.018f));
                            Record(v+dir*span*.19f+side*width*.85f-Vector3.up*h*.034f);
                            int keel=Record(v+dir*span*.19f-Vector3.up*h*.063f);
                            if(survey!=null)continue;
                            crowns.Q(id,id+1,id+2,id+3);
                            crowns.T(id,keel,id+1);crowns.T(id+1,keel,id+2);crowns.T(id+2,keel,id+3);crowns.T(id+3,keel,id);
                        }
                    }
                }
            }
            return (stems.Mesh(),crowns?.Mesh());
        }

        void Willow(Vector3 center)
        {
            for(int i=0;i<5;i++)
            {
                var b=new Build();
                float a=i*2.39f, h=Range(.89f,1.53f);
                var end=new Vector3(.39f+Mathf.Cos(a)*.59f,h,Mathf.Sin(a)*.74f);
                var bend=end*.52f-Vector3.right*.13f;
                b.Taper(Vector3.zero,bend,.026f,.017f,5); b.Taper(bend,end,.017f,.006f,5);
                for(int j=0;j<7;j++)
                {
                    float u=.33f+j*.085f;
                    var basePoint=Vector3.Lerp(bend,end,u*.91f);
                    var tip=basePoint+new Vector3(Mathf.Cos(j*2.7f+a)*.24f,.15f+u*.18f,Mathf.Sin(j*2.7f+a)*.23f);
                    b.Taper(basePoint,tip,.010f,.0028f,5);
                }
                var tr=storm.Surface("Flexible alpine willow stem "+i,b.Mesh(),timber,true).transform;
                tr.localPosition=center+new Vector3(Mathf.Cos(a)*.10f,0,Mathf.Sin(a)*.10f);
                willow.Add(tr);
            }
        }

        Transform Figure(Vector3 pos)
        {
            var shape=new Build(); var dark=new Build();
            float yaw=-.86f;
            Vector3 P(float x,float y,float z) => pos+Quaternion.Euler(0,yaw*Mathf.Rad2Deg,0)*new Vector3(x,y,z);
            for(int s=-1;s<=1;s+=2)
            {
                var ankle=P(s*.14f,.085f,s*.12f);
                dark.Taper(ankle, P(s*.11f,.66f,s*.075f),.095f,.102f,9);
                dark.Taper(ankle-Vector3.up*.055f,ankle+new Vector3(-.055f,.05f,.077f),.093f,.092f,9);
            }
            float[] heights={.36f,.64f,.89f,1.06f,1.28f,1.38f};
            float[] radii={.34f,.286f,.216f,.215f,.274f,.155f};
            for(int j=0;j<heights.Length;j++) for(int i=0;i<20;i++)
            {
                float a=i*Mathf.PI*.1f,r=radii[j]*(1+.075f*Mathf.Sin(7*a+j*.36f));
                var p=P(r*Mathf.Cos(a)-.11f*j/5f,heights[j]+.018f*Mathf.Cos(5*a)*(1-j/5f),r*.76f*Mathf.Sin(a));
                int n=shape.V(p,new Vector2(i/3f,j*.55f)); if(j>0){int next=i==19?n-19:n+1; shape.Q(n-20,n,next,next-20);}
            }
            dark.Taper(P(-.107f,1.32f,0),P(-.13f,1.52f,.008f),.117f,.107f,10);
            dark.Ellipsoid(P(-.13f,1.53f,0),new Vector3(.148f,.184f,.148f));
            for(int s=-1;s<=1;s+=2)
            {
                var shoulder=P(-.10f+s*.20f,1.27f,0); var elbow=P(-.10f+s*.258f,1.06f,-.015f);
                shape.Taper(shoulder,elbow,.084f,.080f,9);
                shape.Taper(elbow,P(-.14f+s*.185f,.996f,.104f),.082f,.057f,8);
            }
            var coat=storm.Surface("Traveller in a windward stance",shape.Mesh(),cloth,true).transform;
            storm.Surface("Boots hood and mittens",dark.Mesh(),wool,true).transform.SetParent(coat,true);
            return coat;
        }

        void Ribbon(Vector3 root,float span,Material material,string name)
        {
            var b=new Build();
            for(int j=0;j<13;j++)
            {
                int k=b.V(root+Vector3.right*j*span/12+Vector3.up*.035f,new Vector2(j*.3f,1));
                b.V(root+Vector3.right*j*span/12-Vector3.up*.035f,new Vector2(j*.3f,0));
                if(j>0) b.Q(k-2,k-1,k+1,k);
            }
            material.SetFloat("_CullMode",(float)CullMode.Off);
            material.SetFloat("_CullModeForward",(float)CullMode.Off);
            material.SetFloat("_DoubleSidedEnable",1);
            material.EnableKeyword("_DOUBLESIDED_ON");
            var mesh=b.Mesh(); mesh.MarkDynamic(); storm.Surface(name,mesh,material,true);
            roots.Add(root); ribbons.Add(mesh); lengths.Add(span);
        }

        internal void Animate(float t,float force,Vector3 wind)
        {
            if(t-lastMotion<1f/30f) return;
            lastMotion=t;
            float loaded=Mathf.Clamp01(wind.magnitude/16);
            for(int i=0;i<willow.Count;i++)
                willow[i].localRotation=Quaternion.Euler(loaded*(4*Mathf.Sin(t*2.7f+i)),0,
                    -loaded*(13+5*Mathf.Sin(t*1.35f+i*.65f)+2*Mathf.Sin(t*4.6f+i)));
            for(int i=0;i<ribbons.Count;i++)
            {
                Vector3 root=roots[i];
                Vector3 air=storm.transform.InverseTransformDirection(storm.WindAt(storm.transform.TransformPoint(root)));
                float speed=Mathf.Clamp01(air.magnitude/13);
                if(i==1) Deflection=speed;
                for(int j=0;j<13;j++)
                {
                    float u=j/12f;
                    float phase=t*(5+speed*3.7f)-u*9+i*2;
                    var p=root+new Vector3(lengths[i]*u*(.21f+speed*.79f),
                        -lengths[i]*(1-speed*.78f)*u*u+.072f*u*Mathf.Sin(phase),u*(.055f+.09f*Mathf.Sin(phase*.81f)));
                    Vector3 hem=new Vector3(.011f*u,.036f*(1-u*.48f),.022f*u*Mathf.Sin(phase+u));
                    ribbonVertices[2*j]=p+hem; ribbonVertices[2*j+1]=p-hem;
                }
                ribbons[i].vertices=ribbonVertices; ribbons[i].RecalculateNormals();
                ribbons[i].bounds=new Bounds(root+Vector3.right*lengths[i]*.5f,new Vector3(3,3,3));
            }
        }

        internal Mesh GrainCloud(int count)
        {
            var vertices=new Vector3[count*4]; var uv=new Vector2[count*4]; var styles=new Vector2[count*4];
            var triangles=new int[count*6];
            Vector2[] corners={new Vector2(-1,-1),new Vector2(1,-1),new Vector2(1,1),new Vector2(-1,1)};
            for(int i=0;i<count;i++)
            {
                Vector3 seed=new Vector3(Range(0,1),Range(0,1),Range(0,1));
                int band=i<2496?0:i<4780?1:i<6260?2:3;
                Vector2 style=new Vector2(Range(0,1),band);
                for(int j=0;j<4;j++){ int k=i*4+j; vertices[k]=seed; uv[k]=corners[j]; styles[k]=style; }
                int n=i*4,o=i*6; triangles[o]=n; triangles[o+1]=n+1; triangles[o+2]=n+2;
                triangles[o+3]=n; triangles[o+4]=n+2; triangles[o+5]=n+3;
            }
            var mesh=new Mesh{name="Fixed budget of three fall fields and ground grains"};
            mesh.vertices=vertices;mesh.uv=uv;mesh.uv2=styles;mesh.triangles=triangles;
            mesh.bounds=new Bounds(new Vector3(0,12,24),new Vector3(110,44,106));
            return mesh;
        }

        internal Mesh CloudCeiling()
        {
            var b=new Build();
            for (int j=0;j<13;j++) for(int i=0;i<17;i++)
            {
                float x=-124+15.5f*i,z=-72+j*15;
                b.V(new Vector3(x,18.3f+2.7f*N(x*.042f+13,z*.052f+2),z));
                if(i>0&&j>0){int k=j*17+i;b.Q(k-18,k-1,k,k-17);}
            }
            return b.Mesh();
        }

        internal Mesh DriftBounds()
        {
            var b=new Build();
            for(int i=0;i<8;i++) b.V(new Vector3((i&1)==0?-20:20,(i&2)==0?-.5f:2.5f,(i&4)==0?-13:25));
            b.Q(0,2,3,1);b.Q(4,5,7,6);b.Q(0,4,6,2);b.Q(1,3,7,5);b.Q(0,1,5,4);b.Q(2,6,7,3);
            return b.Mesh();
        }

        sealed class Build
        {
            internal readonly List<Vector3> v=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<int> tri=new List<int>();
            // Project bark while emitting the trunk. Avoid reading back every
            // position to allocate a second mesh-sized UV array.
            internal bool projectBark;
            internal int V(Vector3 p) => V(p,projectBark?
                new Vector2(p.x*.81f+p.z*.64f+p.y*.029f,p.y*.56f+.16f*p.z):new Vector2(p.x,p.z));
            internal int V(Vector3 p,Vector2 t){ v.Add(p); uv.Add(t);return v.Count-1; }
            internal void T(int a,int b,int c){ tri.Add(a);tri.Add(b);tri.Add(c); }
            internal void Q(int a,int b,int c,int d){T(a,b,c);T(a,c,d);}

            internal void Box(Vector3 center,Vector3 size)
            {
                int start=v.Count;var half=size*.5f;
                for(int i=0;i<8;i++)
                    V(center+new Vector3((i&1)==0?-half.x:half.x,(i&2)==0?-half.y:half.y,(i&4)==0?-half.z:half.z));
                Q(start,start+2,start+3,start+1);Q(start+4,start+5,start+7,start+6);
                Q(start,start+4,start+6,start+2);Q(start+1,start+3,start+7,start+5);
                Q(start,start+1,start+5,start+4);Q(start+2,start+6,start+7,start+3);
            }

            internal void Taper(Vector3 a,Vector3 b,float ra,float rb,int n)
            {
                int k=v.Count; var rot=Quaternion.FromToRotation(Vector3.up,(b-a).normalized);
                for(int l=0;l<2;l++) for(int i=0;i<n;i++)
                {
                    float f=Mathf.PI*2*i/n;
                    V((l==0?a:b)+rot*new Vector3(Mathf.Cos(f),0,Mathf.Sin(f))*(l==0?ra:rb));
                }
                for(int i=0;i<n;i++){int j=(i+1)%n;Q(k+i,k+i+n,k+j+n,k+j);}
            }
            internal void Ellipsoid(Vector3 p,Vector3 size)
            {
                int k=v.Count; const int n=15;
                for(int j=0;j<=8;j++) for(int i=0;i<n;i++)
                {
                    float h=Mathf.Lerp(-Mathf.PI*.495f,Mathf.PI*.495f,j/8f),a=2*Mathf.PI*i/n;
                    V(p+Vector3.Scale(size,new Vector3(Mathf.Cos(h)*Mathf.Cos(a),Mathf.Sin(h),Mathf.Cos(h)*Mathf.Sin(a))));
                    if(j>0){ int q=k+j*n+i, z=k+j*n+(i+1)%n;Q(q-n,q,z,z-n); }
                }
            }
            internal Mesh Mesh()
            {
                var m=new Mesh();if(v.Count>65534)m.indexFormat=IndexFormat.UInt32;
                m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(tri,0);m.RecalculateNormals();m.RecalculateBounds();return m;
            }
        }
    }
}
