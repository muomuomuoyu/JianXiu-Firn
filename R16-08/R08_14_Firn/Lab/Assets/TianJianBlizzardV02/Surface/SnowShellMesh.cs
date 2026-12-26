using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TianJian.BlizzardV02
{
    // Derived runtime geometry; the source renderer, individual submeshes and collider stay intact.
    static class SnowShellMesh
    {
        readonly struct Edge : IEquatable<Edge>
        {
            public readonly Vector3 p,q;
            public Edge(Vector3 a,Vector3 b) { p=a; q=b; }
            public bool Equals(Edge e) => (p.Equals(e.p)&&q.Equals(e.q)) || (p.Equals(e.q)&&q.Equals(e.p));
            public override bool Equals(object other) => other is Edge e && Equals(e);
            public override int GetHashCode() => p.GetHashCode() ^ q.GetHashCode();
        }
        public static Mesh FromTerrain(Terrain terrain,Func<Vector3,float> sky)
        {
            var data=terrain.terrainData;
            int nx=Mathf.Clamp(Mathf.CeilToInt(data.size.x/.14f),8,256);
            int nz=Mathf.Clamp(Mathf.CeilToInt(data.size.z/.14f),8,256);
            var vertices=new Vector3[(nx+1)*(nz+1)];
            var normals=new Vector3[vertices.Length]; var uv=new Vector2[vertices.Length];
            var colors=new Color32[vertices.Length]; var indices=new List<int>(nx*nz*6);
            for (int z=0;z<=nz;z++) for (int x=0;x<=nx;x++)
            {
                int i=z*(nx+1)+x;
                float u=(float)x/nx,v=(float)z/nz;
                uv[i]=new Vector2(u,v); normals[i]=data.GetInterpolatedNormal(u,v);
                vertices[i]=new Vector3(u*data.size.x,data.GetInterpolatedHeight(u,v),v*data.size.z);
                colors[i]=Exposure(sky(terrain.transform.TransformPoint(vertices[i])));
                if (x==nx || z==nz) continue;
                if (data.IsHole(Mathf.Min(data.holesResolution-1,(int)((x+.5f)*data.holesResolution/nx)),
                    Mathf.Min(data.holesResolution-1,(int)((z+.5f)*data.holesResolution/nz)))) continue;
                indices.Add(i); indices.Add(i+nx+1); indices.Add(i+1);
                indices.Add(i+1); indices.Add(i+nx+1); indices.Add(i+nx+2);
            }
            var mesh=new Mesh {name="Terrain snow shell",indexFormat=IndexFormat.UInt32,
                vertices=vertices,normals=normals,uv=uv,colors32=colors};
            mesh.SetTriangles(indices,0); mesh.RecalculateTangents(); mesh.UploadMeshData(true);
            return mesh;
        }
        static Color32 Exposure(float x) => new((byte)Mathf.RoundToInt(x*255),255,255,255);
        public readonly struct Lip
        {
            public readonly Vector3 start,segment;
            readonly float inverseLengthSquared;
            public Lip(Vector3 a,Vector3 b)
            {
                start=a; segment=b-a;
                inverseLengthSquared=1f/Mathf.Max(.000001f,segment.sqrMagnitude);
            }
            public float DistanceSquared(Vector3 point)
            {
                var delta=point-start;
                return (delta-segment*Mathf.Clamp01(Vector3.Dot(delta,segment)*inverseLengthSquared)).sqrMagnitude;
            }
        }
        internal static float DistanceFromLip(Vector3 point,List<Lip> lips)
        {
            const float width=.18f;
            float nearest=width*width;
            for(int i=0;i<lips.Count;i++) nearest=Mathf.Min(nearest,lips[i].DistanceSquared(point));
            return Mathf.Sqrt(nearest)/width;
        }
        public static Mesh FromMesh(Mesh source,Transform owner,Func<Vector3,float> sky,List<Lip> lips,bool roundEdges,bool ground)
        {
            for (int s=0;s<source.subMeshCount;s++) if (source.GetTopology(s)!=MeshTopology.Triangles) return null;
            var vertices=source.vertices; var normals=source.normals; var uv=source.uv;
            if (vertices.Length==0) return null;
            int triangleCount=0;
            for (int s=0;s<source.subMeshCount;s++) triangleCount+=(int)source.GetIndexCount(s)/3;
            // Dense imports already supply curvature; copying their indexed data avoids a per-triangle expansion.
            if (triangleCount>1800)
            {
                var dense=UnityEngine.Object.Instantiate(source); dense.name="Snow shell · "+source.name;
                var exposure=new Color32[vertices.Length];
                for (int i=0;i<vertices.Length;i++) exposure[i]=Exposure(sky(owner.TransformPoint(vertices[i])));
                if(ground)
                {
                    var longestSquared=new float[vertices.Length];
                    for(int s=0;s<source.subMeshCount;s++)
                    {
                        var ix=source.GetTriangles(s);
                        for(int t=0;t<ix.Length;t+=3)
                        {
                            int a=ix[t],b=ix[t+1],c=ix[t+2];
                            var ab=owner.TransformVector(vertices[a]-vertices[b]);
                            var bc=owner.TransformVector(vertices[b]-vertices[c]);
                            float squared=Mathf.Max(ab.sqrMagnitude,Mathf.Max(bc.sqrMagnitude,(ab+bc).sqrMagnitude));
                            longestSquared[a]=Mathf.Max(longestSquared[a],squared);
                            longestSquared[b]=Mathf.Max(longestSquared[b],squared);
                            longestSquared[c]=Mathf.Max(longestSquared[c],squared);
                        }
                    }
                    for(int i=0;i<vertices.Length;i++)
                        exposure[i].a=(byte)Mathf.RoundToInt(255f*Mathf.Clamp01(Mathf.Sqrt(longestSquared[i])/1.5f));
                }
                dense.colors32=exposure;
                if (normals.Length!=vertices.Length) dense.RecalculateNormals();
                if (uv.Length==vertices.Length) dense.RecalculateTangents();
                dense.UploadMeshData(true); return dense;
            }
            var result=new Mesh {name="Snow shell · "+source.name,indexFormat=IndexFormat.UInt32,subMeshCount=source.subMeshCount};
            var positions=new List<Vector3>(); var ns=new List<Vector3>(); var uvs=new List<Vector2>(); var colors=new List<Color32>();
            var submeshes=new List<int>[source.subMeshCount];
            var upwardEdges=new Dictionary<Edge,int>();
            var sourceIndices=new int[source.subMeshCount][];
            for (int s=0;s<source.subMeshCount;s++)
            {
                var src=sourceIndices[s]=source.GetTriangles(s);
                for (int t=0;t<src.Length;t+=3)
                {
                    var a=vertices[src[t]]; var b=vertices[src[t+1]]; var c=vertices[src[t+2]];
                    if (owner.worldToLocalMatrix.transpose.MultiplyVector(Vector3.Cross(b-a,c-a)).normalized.y<.4f) continue;
                    CountEdge(a,b); CountEdge(b,c); CountEdge(c,a);
                }
            }
            void CountEdge(Vector3 a,Vector3 b)
            {
                var key=new Edge(a,b);
                upwardEdges.TryGetValue(key,out int count); upwardEdges[key]=count+1;
            }
            // Only small rigid architectural parts need the padded lip. Dense rocks already have curvature.
            if(roundEdges && upwardEdges.Count<=160)
                foreach(var e in upwardEdges)
                    if(e.Value==1) lips.Add(new Lip(owner.TransformPoint(e.Key.p),owner.TransformPoint(e.Key.q)));
            void CloseRim(int a,int b,Vector3 face,int steps,List<int> dst)
            {
                if (!upwardEdges.TryGetValue(new Edge(vertices[a],vertices[b]),out int count) || count!=1) return;
                int start=positions.Count;
                for (int i=0;i<=steps;i++)
                {
                    float t=(float)i/steps;
                    Vector3 pos=Vector3.Lerp(vertices[a],vertices[b],t);
                    Vector3 normal=normals.Length==vertices.Length ? Vector3.Slerp(normals[a],normals[b],t) : face;
                    Vector2 coord=uv.Length==vertices.Length ? Vector2.Lerp(uv[a],uv[b],t) : new Vector2(t,0);
                    byte exposed=Exposure(sky(owner.TransformPoint(pos))).r;
                    positions.Add(pos); positions.Add(pos); ns.Add(normal); ns.Add(normal);
                    uvs.Add(coord); uvs.Add(coord);
                    // G marks normalized wall height; B identifies side-wall shading.
                    byte lip=lips.Count>0 ? (byte)0 : (byte)255;
                    colors.Add(new Color32(exposed,0,0,lip)); colors.Add(new Color32(exposed,255,0,lip));
                    if (i==steps) continue;
                    int k=start+2*i;
                    dst.Add(k); dst.Add(k+2); dst.Add(k+3);
                    dst.Add(k); dst.Add(k+3); dst.Add(k+1);
                }
            }
            // Each receiver gets a bounded subdivision budget, including highly elongated triangles.
            int limit=Mathf.Clamp(Mathf.FloorToInt(Mathf.Sqrt(88000f/Mathf.Max(1,triangleCount))),1,192);
            for (int s=0;s<source.subMeshCount;s++)
            {
                var src=sourceIndices[s]; var dst=submeshes[s]=new List<int>();
                for (int t=0;t<src.Length;t+=3)
                {
                    int a=src[t],b=src[t+1],c=src[t+2];
                    Vector3 p=vertices[a],ab=vertices[b]-p,ac=vertices[c]-p;
                    Vector3 face=Vector3.Cross(ab,ac).normalized;
                    // Negative world Y polygons cannot retain snow. Vertical faces keep a sparse shell for adhesion.
                    float up=owner.worldToLocalMatrix.transpose.MultiplyVector(face).normalized.y;
                    if (up<-.35f) continue;
                    float longest=Mathf.Max(owner.TransformVector(ab).magnitude,
                        Mathf.Max(owner.TransformVector(ac).magnitude,owner.TransformVector(ac-ab).magnitude));
                    int steps=Mathf.Clamp(Mathf.CeilToInt(longest/(up>.4f ? .13f : .65f)),1,limit);
                    for (int row=0;row<=steps;row++)
                    {
                        int width=steps-row+1, current=positions.Count, next=current+width;
                        for (int col=0;col<width;col++)
                        {
                            float u=(float)col/steps,v=(float)row/steps,w=1-u-v;
                            Vector3 pos=p+ab*u+ac*v;
                            positions.Add(pos);
                            ns.Add(normals.Length==vertices.Length ? (normals[a]*w+normals[b]*u+normals[c]*v).normalized : face);
                            uvs.Add(uv.Length==vertices.Length ? uv[a]*w+uv[b]*u+uv[c]*v : new Vector2(col,row));
                            Vector3 world=owner.TransformPoint(pos);
                            var attributes=Exposure(sky(world));
                            if(ground) attributes.a=(byte)Mathf.RoundToInt(255f*Mathf.Clamp01(longest/(steps*1.5f)));
                            if(lips.Count>0 && up>=.4f)
                                attributes.a=(byte)Mathf.RoundToInt(255f*DistanceFromLip(world,lips));
                            colors.Add(attributes);
                            if (col>=width-1) continue;
                            dst.Add(current+col); dst.Add(current+col+1); dst.Add(next+col);
                            if (col>=width-2) continue;
                            dst.Add(current+col+1); dst.Add(next+col+1); dst.Add(next+col);
                        }
                    }
                    if (up>=.4f)
                    {
                        CloseRim(a,b,face,steps,dst);
                        CloseRim(b,c,face,steps,dst);
                        CloseRim(c,a,face,steps,dst);
                    }
                }
            }
            result.SetVertices(positions); result.SetNormals(ns); result.SetUVs(0,uvs); result.SetColors(colors);
            for (int s=0;s<submeshes.Length;s++) result.SetTriangles(submeshes[s],s);
            result.RecalculateTangents(); result.RecalculateBounds(); result.UploadMeshData(true);
            return result;
        }
    }
}
