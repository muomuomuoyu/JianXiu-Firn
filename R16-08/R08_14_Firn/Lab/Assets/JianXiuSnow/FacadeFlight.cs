using System.Collections.Generic;
using UnityEngine;

namespace JianXiu.Snow
{
    // Immutable after baking into memory. Particle jobs can query this index
    // without calling Physics or touching scene objects on a worker thread.
    internal sealed class FacadeFlight
    {
        const float CellMetres=.4f;
        readonly Dictionary<Vector3Int,List<int>> cells=new Dictionary<Vector3Int,List<int>>();
        readonly int[] indices;
        readonly Vector3[] vertices;
        readonly Bounds bounds;

        static Vector3Int Cell(Vector3 point)=>Vector3Int.FloorToInt(point/CellMetres);

        public FacadeFlight(Vector4[] source,int vertexCount,int[] all,int faceCount)
        {
            indices=new int[faceCount*3];
            System.Array.Copy(all,indices,indices.Length);
            vertices=new Vector3[vertexCount];
            Bounds extent=new Bounds(source[0],Vector3.zero);
            for(int i=0;i<vertexCount;i++){vertices[i]=source[2*i];extent.Encapsulate(vertices[i]);}
            bounds=extent;
            for(int i=0;i<indices.Length;i+=3)
            {
                Vector3 a=vertices[indices[i]],b=vertices[indices[i+1]],c=vertices[indices[i+2]];
                var lo=Cell(Vector3.Min(a,Vector3.Min(b,c)));var hi=Cell(Vector3.Max(a,Vector3.Max(b,c)));
                for(int y=lo.y;y<=hi.y;y++)for(int z=lo.z;z<=hi.z;z++)for(int x=lo.x;x<=hi.x;x++)
                {
                    var key=new Vector3Int(x,y,z);
                    if(!cells.TryGetValue(key,out var list)){list=new List<int>();cells.Add(key,list);}
                    list.Add(i);
                }
            }
        }

        public bool Crossed(Vector3 a,Vector3 b)
        {
            var low=Vector3.Min(a,b);var high=Vector3.Max(a,b);
            var near=Vector3.Max(low,bounds.min);var far=Vector3.Min(high,bounds.max);
            if(near.x>far.x||near.y>far.y||near.z>far.z)return false;
            var lo=Cell(near);var hi=Cell(far);var d=b-a;
            for(int y=lo.y;y<=hi.y;y++)for(int z=lo.z;z<=hi.z;z++)for(int x=lo.x;x<=hi.x;x++)
            {
                if(!cells.TryGetValue(new Vector3Int(x,y,z),out var candidates))continue;
                foreach(int i in candidates)
                {
                    var origin=vertices[indices[i]];
                    var e=vertices[indices[i+1]]-origin;var f=vertices[indices[i+2]]-origin;
                    var p=Vector3.Cross(d,f);float det=Vector3.Dot(e,p);
                    if(Mathf.Abs(det)<1e-12f)continue;
                    var rel=a-origin;float u=Vector3.Dot(rel,p)/det;
                    if(u<0f||u>1f)continue;
                    var q=Vector3.Cross(rel,e);float v=Vector3.Dot(d,q)/det;
                    if(v<0f||u+v>1f)continue;
                    float t=Vector3.Dot(f,q)/det;
                    if(t>=0f&&t<=1f)return true;
                }
            }
            return false;
        }
    }
}
