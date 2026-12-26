using System.Collections.Generic;
using UnityEngine;

namespace TianJian.BlizzardV02
{
    // Outerwear follows the procedural test sockets. Formal animated characters keep their own wardrobe.
    public sealed class TravellerMantle : MonoBehaviour
    {
        readonly List<Mesh> owned=new List<Mesh>();
        Transform pose,coat,hood,tail;
        readonly struct Ring
        {
            public readonly float y,x,z,back,gap,fold;
            public Ring(float y,float x,float z,float back=0,float gap=0,float fold=0)
            { this.y=y; this.x=x; this.z=z; this.back=back; this.gap=gap; this.fold=fold; }
        }

        public void Build(Material cloth,Material leather,Material skin)
        {
            if(pose) return;
            pose=new GameObject("Winter traveller garments").transform;
            pose.SetParent(transform,false);
            coat=Piece("Split wool coat",pose,cloth,new Color(.18f,.255f,.295f),
                new Ring(-.43f,.34f,.275f,-.044f,.53f,.028f),new Ring(-.30f,.32f,.25f,-.037f,.46f,.022f),
                new Ring(.08f,.208f,.189f,-.009f,.17f,.009f),new Ring(.32f,.246f,.176f,0,.12f,.01f),
                new Ring(.48f,.265f,.157f,0,.06f,.008f),new Ring(.55f,.13f,.13f));
            Piece("Storm cape",pose,cloth,new Color(.26f,.34f,.345f),
                new Ring(.065f,.345f,.27f,-.08f,.64f,.026f),new Ring(.19f,.32f,.232f,-.065f,.52f,.025f),
                new Ring(.43f,.319f,.197f,-.035f,.43f,.015f),new Ring(.54f,.203f,.142f,-.016f,.30f,.006f),
                new Ring(.574f,.134f,.133f,-.012f,.28f));
            Piece("Woven belt",pose,leather,new Color(.365f,.241f,.148f),
                new Ring(.047f,.228f,.199f,-.013f),new Ring(.075f,.222f,.194f,-.013f),
                new Ring(.113f,.223f,.19f,-.01f));
            hood=Piece("Lined cowl",pose,cloth,new Color(.21f,.275f,.293f),
                new Ring(-.17f,.219f,.198f,-.024f,.3f,.011f),new Ring(-.115f,.192f,.17f,-.015f,.64f),
                new Ring(.07f,.186f,.203f,-.019f,.88f),new Ring(.175f,.158f,.199f,-.036f,.65f),
                new Ring(.225f,.094f,.13f,-.069f,.03f),new Ring(.239f,.008f,.014f,-.105f));
            var face=Piece("Face beneath hood",hood,skin,new Color(.57f,.396f,.305f),
                new Ring(-.09f,.056f,.062f,.017f),new Ring(-.023f,.098f,.083f,.054f),
                new Ring(.055f,.102f,.086f,.056f),new Ring(.128f,.071f,.072f,.033f),
                new Ring(.153f,.013f,.009f,.007f));
            Piece("Wind wrap",face,leather,new Color(.214f,.238f,.228f),
                new Ring(-.127f,.123f,.109f,.017f),new Ring(-.068f,.128f,.13f,.033f),
                new Ring(.008f,.115f,.111f,.044f,.04f));
            tail=Piece("Loose neckcloth",pose,leather,new Color(.404f,.274f,.170f),
                new Ring(-.39f,.033f,.016f,-.008f,.18f,.008f),new Ring(-.20f,.052f,.015f,-.03f,.12f,.007f),
                new Ring(0,.044f,.022f,0,.13f,.003f));
        }
        public Transform Boot(Transform socket,Material leather)
        {
            var upper=Piece("Travel boot",socket,leather,new Color(.235f,.185f,.153f),
                new Ring(.009f,.073f,.147f,.019f),new Ring(.034f,.077f,.148f,.017f),
                new Ring(.072f,.074f,.131f,.003f),new Ring(.097f,.066f,.100f,-.020f),
                new Ring(.126f,.060f,.071f,-.033f),new Ring(.18f,.064f,.066f,-.035f),
                new Ring(.195f,.061f,.063f,-.033f));
            Piece("Stitched leather sole",upper,leather,new Color(.17f,.144f,.126f),
                new Ring(0,.067f,.139f,.017f),new Ring(.012f,.077f,.151f,.018f),
                new Ring(.024f,.076f,.150f,.019f));
            Piece("Boot cuff",upper,leather,new Color(.24f,.21f,.171f),
                new Ring(.15f,.066f,.067f,-.035f),new Ring(.166f,.068f,.069f,-.035f),
                new Ring(.185f,.065f,.069f,-.033f));
            return upper;
        }

        Transform Piece(string label,Transform parent,Material basis,Color tint,params Ring[] rings)
        {
            const int segments=28;
            var vertices=new Vector3[(segments+1)*rings.Length];
            var texcoords=new Vector2[vertices.Length];
            var indices=new int[(rings.Length-1)*segments*6];
            int j=0;
            for(int r=0;r<rings.Length;r++)
            {
                var row=rings[r];
                for(int s=0;s<=segments;s++)
                {
                    float u=(float)s/segments;
                    float a=Mathf.Lerp(row.gap,2*Mathf.PI-row.gap,u);
                    float sin=Mathf.Sin(a),cos=Mathf.Cos(a);
                    float pleat=row.fold*(.68f*Mathf.Cos(7*a+.25f)+.32f*Mathf.Cos(11*a+.22f*r));
                    float hem=row.fold*(.4f*Mathf.Cos(5*a)-1.4f*(1-cos));
                    int i=r*(segments+1)+s;
                    vertices[i]=new Vector3((row.x+pleat)*sin,row.y+hem,row.back+(row.z+pleat)*cos);
                    texcoords[i]=new Vector2(u,(float)r/(rings.Length-1));
                    if(r==rings.Length-1 || s==segments) continue;
                    int up=i+segments+1;
                    indices[j++]=i; indices[j++]=i+1; indices[j++]=up;
                    indices[j++]=i+1; indices[j++]=up+1; indices[j++]=up;
                }
            }
            var mesh=new Mesh{name=label,vertices=vertices,uv=texcoords,triangles=indices};
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.RecalculateTangents(); mesh.UploadMeshData(true); owned.Add(mesh);
            var obj=new GameObject(label);
            obj.transform.SetParent(parent,false);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>(); renderer.sharedMaterial=basis;
            var properties=new MaterialPropertyBlock(); properties.SetColor("_BaseColor",tint);
            properties.SetFloat("_Smoothness",.22f);
            renderer.SetPropertyBlock(properties);
            return obj.transform;
        }

        public void Follow(Vector3 hip,Vector3 shoulder,Transform actor,float phase,float speed,float folded,bool running)
        {
            if(!pose) return;
            var axis=(shoulder-hip).normalized;
            var facing=Vector3.ProjectOnPlane(actor.forward,axis);
            pose.SetPositionAndRotation(hip,Quaternion.LookRotation(facing.sqrMagnitude>.001f?facing:-actor.up,axis));
            float lean=running?8f:3f;
            coat.localRotation=Quaternion.Euler(lean+Mathf.Sin(phase)*Mathf.Min(3,speed),0,1.3f*Mathf.Sin(Time.time*1.65f));
            coat.localScale=new Vector3(1,Mathf.Lerp(1,.73f,folded),1);
            hood.localPosition=new Vector3(0,.646f,.029f);
            hood.localRotation=Quaternion.Euler(6f+lean*.55f,0,2f*Mathf.Sin(phase*.5f));
            tail.localPosition=new Vector3(-.12f,.54f,-.114f);
            float wind=0;
            var weather=WeatherManager.Active;
            if(weather) wind=Mathf.Clamp(Vector3.Dot(actor.right,weather.WindAt(shoulder)),-16,16);
            tail.localRotation=Quaternion.Euler(23f+speed*3f,0,wind*2.35f+4f*Mathf.Sin(Time.time*4f));
        }
        void OnDestroy() { foreach(var mesh in owned) if(mesh) Destroy(mesh); }
    }
}
