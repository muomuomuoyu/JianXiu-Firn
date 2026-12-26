using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace JianXiu.Snow {
    // Keep the walkable base and the lowest surveyed ledges in the same
    // exterior chart. Never modify the catchment's live ground ownership.
    internal sealed class CourtSurvey14 {
        internal readonly int[] paving;
        internal readonly float[] ceiling;
        internal readonly ushort[] rise;
        // Overhanging stone can support a second snow layer above the
        // same grid address. Preserve each layer's own source and headroom.
        readonly System.Collections.Generic.List<(int ix,int iz,ushort mm,float cap,int id)> upper=new();
        readonly int nx,nz;
        readonly float x0,z0,step;
        public CourtSurvey14(int nx,int nz,float x0,float z0,float step){
            this.nx=nx;this.nz=nz;this.x0=x0;this.z0=z0;this.step=step;
            if(nx<2||nz<2||(long)nx*nz>=4000000)throw new ArgumentException("Bad exterior grid");
            paving=new int[nx*nz];rise=new ushort[paving.Length];ceiling=new float[paving.Length];
        }
        public void Add(float x,float y,float z,float cap,int receiver){
            if(y<-.00015f||y>1.023f)return;
            int ix=Mathf.RoundToInt((x-x0)/step),iz=Mathf.RoundToInt((z-z0)/step);
            if((uint)ix>=nx||(uint)iz>=nz)return;
            int k=iz*nx+ix;
            int mm=Mathf.Max(0,Mathf.RoundToInt(y*1000f));
            if(mm>350){upper.Add((ix,iz,(ushort)mm,cap,receiver+1));return;}
            if(paving[k]>0 && rise[k]<=mm)return;
            rise[k]=(ushort)mm;paving[k]=receiver+1;ceiling[k]=cap;
        }
        public CourtSurface14 Build(ComputeShader cs,Vector4 flight){
            // The flight owns the centre and the terrace owns its crest.
            // Keep ground under the overlap for joinDeck, never their steps.
            int ground=0,raised=0;
            for(int i=0;i<paving.Length;i++)if(paving[i]>0){
                if(rise[i]==0){ground++;continue;}
                float x=x0+(i%nx)*step,z=z0+(i/nx)*step;
                if(Mathf.Abs(x)<=flight.w || z<flight.y || z>=flight.z-8*step)paving[i]=0;
                else raised++;
            }
            Debug.Log($"SNOW_COURT_SURVEY ground={ground} raised={raised}");
            var groundSheet=new CourtSurface14(cs,ceiling,paving,rise,nx,nz,x0,z0,step,flight);
            try{
                int left=nx,right=-1,front=nz,back=-1;
                bool Outside(int ix,int iz){
                    float x=x0+ix*step,z=z0+iz*step;
                    return Mathf.Abs(x)>flight.w && z>=flight.y && z<flight.z-8*step;
                }
                foreach(var u in upper)if(Outside(u.ix,u.iz)){
                    left=Math.Min(left,u.ix);right=Math.Max(right,u.ix);
                    front=Math.Min(front,u.iz);back=Math.Max(back,u.iz);
                }
                if(right<left)return groundSheet;
                // Include one empty row on all sides for the rim patches.
                int w=right-left+3,h=back-front+3;
                var top=new int[w*h];
                var height=new ushort[w*h];
                var limit=new float[w*h];
                foreach(var u in upper)if(Outside(u.ix,u.iz)){
                    int k=(u.iz-front+1)*w+(u.ix-left+1);
                    if(height[k]>=u.mm)continue;
                    top[k]=u.id;height[k]=u.mm;limit[k]=u.cap;
                }
                groundSheet.AddShelf(cs,limit,top,height,w,h,x0+(left-1)*step,z0+(front-1)*step,step);
                return groundSheet;
            }catch{groundSheet.Dispose();throw;}
        }
    }
    // Continuous areas use shared vertices. Each cut cell contributes
    // one quarter patch per valid corner, including one-site channels.
    internal sealed class CourtSurface14 : IDisposable {
        const MeshUpdateFlags Flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
        readonly ComputeShader climate;
        readonly int form,gather,ab,ba,contacts,quarters,settleImpacts,traceImpacts;
        readonly int count;
        readonly Bounds[] regions;
        ComputeBuffer receivers,links,scratch,fans;
        GraphicsBuffer vertices;
        Mesh mesh;
        struct Quarter { public int a,b,c,d,start,end; }
        readonly Vector4 origin;
        readonly int height;
        // Integrate the lowest snow-bearing shelf beside each rail.
        // Fit the patch to an uninterrupted rectangle in the support map.
        // Use actual mobile+settled stock, never snow age,
        // frame time or a camera-space mask. Samples have a complete row
        // of contiguous, equal-height supports in the compact court map.
        sealed class ReturnLight {
            readonly int first,columns;
            readonly Vector3 center;
            readonly Vector2 footprint;
            Light light;
            AsyncGPUReadbackRequest ticket;
            bool pending,dirty;
            float cover,level;
            public ReturnLight(int first,int columns,Vector3 center,Vector2 size){
                footprint=size;
                this.first=first;this.columns=columns;this.center=center;
            }
            public void Mark(){dirty=true;}
            public void Hide(){if(light)light.enabled=false;}
            public void Poll(ComputeBuffer source,Light sun){
                if(pending&&ticket.done){
                    pending=false;
                    if(!ticket.hasError){
                        var data=ticket.GetData<float>();
                        float total=0,scatter=0;
                        for(int i=0;i<data.Length;i++){
                            float d=Mathf.Max(0,data[i]);
                            total+=d;scatter+=1f-Mathf.Exp(-d/.017f);
                        }
                        level=total/columns;cover=scatter/columns;
                    }
                }
                if(!pending&&dirty){
                    ticket=AsyncGPUReadback.Request(source,4*columns,4*first);
                    pending=true;dirty=false;
                }
                if(!sun||!sun.enabled||cover<.001f){
                    if(light)light.enabled=false;
                    return;
                }
                if(!light){
                    var obj=new GameObject("Apron diffuse return"){hideFlags=HideFlags.HideAndDontSave};
                    light=obj.AddComponent<Light>();
                    light.type=LightType.Rectangle;light.lightUnit=LightUnit.Nits;
                    if(!obj.TryGetComponent<HDAdditionalLightData>(out var hd))hd=obj.AddComponent<HDAdditionalLightData>();
                    hd.affectSpecular=false;hd.affectsVolumetric=false;hd.displayAreaLightEmissiveMesh=false;
                    light.shadows=LightShadows.None;light.areaSize=footprint;
                    light.range=Mathf.Clamp(footprint.y*.87f,.52f,1.3f);
                    light.transform.rotation=Quaternion.LookRotation(Vector3.up,Vector3.back);
                    Debug.Log($"SNOW_APRON_RETURN {center} size={footprint} level={level} cover={cover} samples={columns}");
                }
                light.enabled=true;
                light.transform.position=center+Vector3.up*level;
                light.color=sun.color*new Color(.92f,.965f,1f);
                // Diffuse reflected radiance in cd/m². Account for the
                // cosine of solar incidence and the masked sky at the sill.
                light.intensity=sun.intensity*Mathf.Max(0,-sun.transform.forward.y)*.71f*cover/Mathf.PI;
            }
            public void Release(){
                if(pending&&!ticket.done)ticket.WaitForCompletion();
                pending=false;
                if(light){light.enabled=false;UnityEngine.Object.Destroy(light.gameObject);}
            }
        }
        ReturnLight leftReturn,rightReturn;
        Light key;
        void SurveyReturn(Vector4 flight,int[] map,ushort[] beds,int nx,int nz,float step,float x0,float z0){
            if(!SystemInfo.supportsAsyncGPUReadback||flight.w<=0f)return;
            foreach(var sun in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if(sun.enabled&&sun.type==LightType.Directional&&sun.shadows!=LightShadows.None){key=sun;break;}
            if(!key)return;
            ReturnLight Probe(int side){
                int first=Mathf.RoundToInt((flight.y-z0)/step);
                int ix=Mathf.RoundToInt((side*flight.w-x0)/step);
                int last=Mathf.Min(nz,Mathf.RoundToInt((flight.z-z0)/step));
                int span=Mathf.RoundToInt(.18f/step);
                if(ix<span+2||ix+span+2>=nx||first<0||first>=last)return null;
                // Locate a raised return just outside the sloping coping.
                // Exclude the ground and the taller solid plinth.
                int row=-1,col=-1;
                for(int z=first;z<last&&row<0;z++)for(int j=1;j<=span;j++){
                    int x=ix+side*j,site=z*nx+x;
                    if(map[site]<0 || beds[site]==0 || beds[site]>200)continue;
                    row=z;col=x;break;
                }
                if(row<0)return null;
                int bed=beds[row*nx+col],w=1;
                bool Equal(int x,int z)=>map[z*nx+x]>=0&&beds[z*nx+x]==bed;
                // The exposed front lip can be wider than the ledge
                // behind it. Grow along the rail first, then use the
                // common supported span, excluding the underside.
                int end=row;
                while(end<last&&Equal(col,end))end++;
                while(w<span){
                    int j=row;
                    while(j<end&&Equal(col+w*side,j))j++;
                    if(j<end)break;
                    w++;
                }
                int low=side>0?col:col+1-w;
                if(end-row<3)return null;
                int iz=(end+row-1)/2;
                int start=iz*nx+low;
                if(map[start+w-1]!=map[start]+w-1)return null;
                return new ReturnLight(map[start],w,new Vector3(x0+(low+.5f*(w-1))*step,
                    .001f*bed,z0+iz*step),new Vector2(w*step,(end-row)*step));
            }
            leftReturn=Probe(-1);rightReturn=Probe(1);
        }
        internal void HideReturn(){leftReturn?.Hide();rightReturn?.Hide();}
        internal void BindApron(ComputeShader cs,int kernel){
            cs.SetVector("ApproachOrigin14",origin);
            cs.SetInt("ApproachRows14",height);
            cs.SetBuffer(kernel,"ApproachMap14",links);
            cs.SetBuffer(kernel,"ApproachDepth14",scratch);
        }
        bool ready;
        internal int Faces {get; private set;}
        CourtSurface14 shelf;
        ComputeShader secondary;
        internal void AddShelf(ComputeShader source,float[] ceiling,int[] paving,ushort[] rise,int nx,int nz,float x0,float z0,float step){
            secondary=UnityEngine.Object.Instantiate(source);
            shelf=new CourtSurface14(secondary,ceiling,paving,rise,nx,nz,x0,z0,step);
            Faces+=shelf.Faces;
            Debug.Log($"SNOW_COURT_TOTAL faces={Faces}");
        }
        internal CourtSurface14(ComputeShader cs,float[] ceiling,int[] paving,ushort[] rise,int nx,int nz,float x0,float z0,float step,Vector4 flight=default){
            if(paving==null || paving.Length!=nx*nz || nx<2 || nz<2 || nx>=32768)
                throw new ArgumentException("Courtyard dimensions");
            climate=cs;origin=new Vector4(x0,z0,step,nx);height=nz;
            contacts=cs.FindKernel("CloseCourt14");
            settleImpacts=cs.FindKernel("SettleImpacts14");
            traceImpacts=cs.FindKernel("TraceImpacts14");
            form=cs.FindKernel("FormCourt14");gather=cs.FindKernel("GatherCourt14");
            ab=cs.FindKernel("CourtAB14");ba=cs.FindKernel("CourtBA14");
            try{
                // The survey transfers its paving array here. Consume each
                // receiver ID before replacing it by its compact index.
                var map=paving;
                for(int i=0;i<map.Length;i++)if(map[i]>0)count++;
                if(count==0)throw new InvalidOperationException("No measured courtyard sites");
                if(ceiling==null || ceiling.Length!=map.Length)throw new ArgumentException("Missing support clearance");
                // Release the transient owner/height upload immediately, before the next deck.
                var ids=new Unity.Collections.NativeArray<int>(3*count,Unity.Collections.Allocator.Persistent,Unity.Collections.NativeArrayOptions.UninitializedMemory);
                try{
                int nextSite=0;
                for(int i=0;i<map.Length;i++){
                    int owner=map[i];
                    if(owner<=0){map[i]=-1;continue;}
                    if(owner>0x1000000 || !(ceiling[i]>0))throw new InvalidOperationException("Bad court site");
                    int k=nextSite*3;map[i]=nextSite++;
                    ids[k]=owner-1;ids[k+1]=i|(rise[i]<<22);
                    ids[k+2]=BitConverter.SingleToInt32Bits(ceiling[i]);
                }
                SurveyReturn(flight,map,rise,nx,nz,step,x0,z0);
                Debug.Log($"SNOW_COURT_REUSE bytes={map.Length*4} probes={(leftReturn!=null?1:0)+(rightReturn!=null?1:0)}");
                int rows=Math.Min(40,65535/nx-1);
                int strips=(nz-2)/rows+1;
                var cuts=new System.Collections.Generic.List<Quarter>();
                int returns=0;
                void Patch(int a,int b,int c,int d,int j){
                    if(a<0)return;
                    ids[a*3]+=3<<24;
                    // Only a surveyed upper overhang has an exposed underside.
                    // Ordinary missing paving marks the side of a wall.
                    bool free=(uint)ids[3*a+1]>>22>350;
                    cuts.Add(new Quarter{a=a|(j<<24),b=b,c=c,d=d,
                        start=free&&b<0?returns++:-1,end=free&&d<0?returns++:-1});
                }
                int Strip(int first,int last,ushort[] buffer,out int start,out int end){
                    int low=-1,high=-1,used=0;
                    for(int i=first*nx;i<(last+1)*nx;i++)if(map[i]>=0){
                        if(low<0)low=map[i];
                        high=map[i];
                    }
                    start=low;end=high;
                    if(low<0)return 0;
                    if(high-low>=65535)throw new InvalidOperationException("Court index range");
                    void Face(int a,int b,int c){
                        if(buffer!=null){
                            ids[a*3]+=2<<24;ids[b*3]+=2<<24;ids[c*3]+=2<<24;
                            buffer[used]=(ushort)(a-low);
                            buffer[used+1]=(ushort)(b-low);
                            buffer[used+2]=(ushort)(c-low);
                        }
                        used+=3;
                    }
                    for(int z=first;z<last;z++)for(int x=0;x<nx-1;x++){
                        int k=z*nx+x;
                        int a=map[k],b=map[k+nx],c=map[k+nx+1],d=map[k+1];
                        if(a>=0 && b>=0 && c>=0 && d>=0 && rise[k]==rise[k+1] &&
                            rise[k]==rise[k+nx] && rise[k]==rise[k+nx+1]){
                            Face(a,b,c);Face(a,c,d);
                        }else if(buffer==null){
                            Patch(a,b,c,d,0);Patch(b,c,d,a,1);
                            Patch(c,d,a,b,2);Patch(d,a,b,c,3);
                        }
                    }
                    return used;
                }
                int capacity=0;
                for(int i=0;i<nz-1;i+=rows)capacity+=Strip(i,Math.Min(i+rows,nz-1),null,out _,out _);
                quarters=cuts.Count;
                if(quarters==0)throw new InvalidOperationException("Missing support boundary");
                const int perBatch=16000;
                strips+=(quarters+perBatch-1)/perBatch;
                const int fanBatch=4600;
                strips+=(returns+fanBatch-1)/fanBatch;
                capacity+=6*quarters+36*returns;
                mesh=new Mesh{name="庭院 · 共用地面承雪点"};
                mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
                mesh.SetVertexBufferParams(count+quarters*4+returns*14,new VertexAttributeDescriptor(VertexAttribute.Position),
                    new VertexAttributeDescriptor(VertexAttribute.Normal),
                    new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
                mesh.SetIndexBufferParams(capacity,IndexFormat.UInt16);
                regions=new Bounds[strips];
                mesh.subMeshCount=strips;
                var buffer=new ushort[6*Math.Max(fanBatch*6,Math.Max(perBatch,rows*(nx-1)))];
                int offset=0,part=0;
                for(int i=0;i<nz-1;i+=rows){
                    int last=Math.Min(i+rows,nz-1);
                    int n=Strip(i,last,buffer,out int lo,out int hi);
                    if(n==0)continue;
                    mesh.SetIndexBufferData(buffer,0,offset,n,Flags);
                    var bounds=new Bounds(new Vector3(x0+(nx-1)*.5f*step,1,z0+(i+last)*.5f*step),
                        new Vector3(nx*step+.1f,2.4f,(last-i)*step+.1f));
                    regions[part]=bounds;
                    mesh.SetSubMesh(part++,new SubMeshDescriptor(offset,n){
                        baseVertex=lo,firstVertex=lo,vertexCount=hi-lo+1,bounds=bounds},Flags);
                    offset+=n;
                }
                for(int at=0;at<quarters;at+=perBatch){
                    int n=Math.Min(perBatch,quarters-at);
                    for(int i=0;i<n;i++){
                        int j=i*6;
                        buffer[j]=buffer[j+3]=(ushort)(4*i);
                        buffer[j+1]=(ushort)(4*i+1);buffer[j+2]=buffer[j+4]=(ushort)(4*i+2);
                        buffer[j+5]=(ushort)(4*i+3);
                    }
                    mesh.SetIndexBufferData(buffer,0,offset,6*n,Flags);
                    var bounds=new Bounds(new Vector3(x0+(nx-1)*.5f*step,1,z0+(nz-1)*.5f*step),
                        new Vector3(nx*step+.1f,2.4f,nz*step+.1f));
                    regions[part]=bounds;
                    int first=count+4*at;
                    mesh.SetSubMesh(part++,new SubMeshDescriptor(offset,6*n){
                        baseVertex=first,firstVertex=first,vertexCount=4*n,bounds=bounds},Flags);
                    offset+=6*n;
                }
                for(int at=0;at<returns;at+=fanBatch){
                    int n=Math.Min(fanBatch,returns-at);
                    for(int i=0;i<n;i++)for(int j=0;j<6;j++){
                        int q=i*14+j*2,k=i*36+j*6;
                        buffer[k]=(ushort)q;buffer[k+1]=buffer[k+4]=(ushort)(q+2);
                        buffer[k+2]=buffer[k+3]=(ushort)(q+1);buffer[k+5]=(ushort)(q+3);
                    }
                    mesh.SetIndexBufferData(buffer,0,offset,36*n,Flags);
                    var bounds=new Bounds(new Vector3(x0+(nx-1)*.5f*step,1,z0+(nz-1)*.5f*step),
                        new Vector3(nx*step+.1f,2.4f,nz*step+.1f));
                    regions[part]=bounds;
                    int first=count+4*quarters+14*at;
                    mesh.SetSubMesh(part++,new SubMeshDescriptor(offset,36*n){
                        baseVertex=first,firstVertex=first,vertexCount=14*n,bounds=bounds},Flags);
                    offset+=36*n;
                }
                if(offset!=capacity || part==0)throw new InvalidOperationException("Missing courtyard triangles");
                if(part<strips)mesh.subMeshCount=part;
                Faces=capacity/3;
                mesh.bounds=new Bounds(new Vector3(x0+(nx-1)*.5f*step,1,z0+(nz-1)*.5f*step),
                    new Vector3(nx*step+.1f,2.4f,nz*step+.1f));
                mesh.UploadMeshData(true);
                if(mesh.GetVertexBufferStride(0)!=32)throw new InvalidOperationException("Court vertex format");
                vertices=mesh.GetVertexBuffer(0);
                scratch=new ComputeBuffer(count,4);
                SurveyWalls(flight,map,rise,ids,nx,nz,step,x0,z0);
                receivers=new ComputeBuffer(count,12);receivers.SetData(ids.Reinterpret<Vector3Int>(sizeof(int)));
                links=new ComputeBuffer(map.Length,4);links.SetData(map);
                foreach(int kernel in new[]{gather,ab,ba,form}){
                    cs.SetBuffer(kernel,"CourtSites14",receivers);
                    cs.SetBuffer(kernel,"CourtScratch14",scratch);
                    if(kernel==gather)continue;
                    cs.SetBuffer(kernel,"CourtMap14",links);
                    cs.SetBuffer(kernel,"Vertex",vertices);
                }
                fans=new ComputeBuffer(quarters,24);fans.SetData(cuts);
                cs.SetBuffer(contacts,"CourtFans14",fans);
                cs.SetBuffer(contacts,"Vertex",vertices);
                cs.SetBuffer(contacts,"CourtSites14",receivers);
                cs.SetInt("CourtPatches14",quarters);
                cs.SetInt("CourtCount14",count);
                cs.SetInt("CourtWidth14",nx);cs.SetInt("CourtLength14",map.Length);
                cs.SetVector("CourtOrigin14",new Vector4(x0,z0,step,0f));
                Debug.Log($"SNOW_COURT sites={count} faces={Faces} strips={part} bytes={count*48+capacity*2+4*map.Length+152*quarters+448*returns} quarters={quarters} returns={returns}");
                }finally{ids.Dispose();}
            }catch{Dispose();throw;}
        }
        // A ground-column approximation overstates the residue at the
        // bottom of narrow slots. Split one finite column across floor
        // and rough stone. The transport stock itself stays authoritative.
        MaterialPropertyBlock filmProperties;
        Mesh filmMesh;
        GraphicsBuffer filmVertices;
        ComputeBuffer faceSites;
        int splitFilm;
        struct FaceSite {
            public int owner;
            public float x,z,top,weight,width;
        }
        void SurveyWalls(Vector4 flight,int[] map,ushort[] beds,Unity.Collections.NativeArray<int> ids,int nx,int nz,float step,float x0,float z0){
            if(flight.w<=0f)return;
            string root=Application.streamingAssetsPath;
            string file=System.IO.Path.Combine(root,"RailFaces14.bytes");
            if(!System.IO.File.Exists(file))return;
            using var r=new System.IO.BinaryReader(System.IO.File.OpenRead(file));
            using var rail=new System.IO.BinaryReader(System.IO.File.OpenRead(System.IO.Path.Combine(root,"Flight14.bytes")));
            if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="JXWALL14" ||
               System.Text.Encoding.ASCII.GetString(rail.ReadBytes(8))!="JXFLGT02")
                throw new System.IO.InvalidDataException("Unknown coping survey");
            for(int i=0;i<32;i++)if(r.ReadByte()!=rail.ReadByte())throw new System.IO.InvalidDataException("Rebake stone sides");
            int planes=r.ReadInt32();
            if(planes<1||planes>2048||r.BaseStream.Length!=44+20*planes)
                throw new System.IO.InvalidDataException("Invalid plane count");
            var list=new System.Collections.Generic.List<FaceSite>();
            var owners=new System.Collections.Generic.HashSet<int>();
            // Four incident quads contribute at most 16 area units. Reserve the upper
            // three bits for a surveyed half-cell extension, in metres.
            var extensions=new System.Collections.Generic.List<float>();
            Vector4 slopeA=default,slopeB=default;
            var indices=new System.Collections.Generic.List<ushort>();
            void Triangle(int a,int b,int c){
                indices.Add(checked((ushort)a));indices.Add(checked((ushort)b));indices.Add(checked((ushort)c));
            }
            for(int j=0;j<planes;j++){
                float x=r.ReadSingle(),zA=r.ReadSingle(),zB=r.ReadSingle(),hA=r.ReadSingle(),hB=r.ReadSingle();
                if(!(zA<zB && hA>0 && hB>0 && Mathf.Abs(Mathf.Abs(x)-flight.w)<step))
                    throw new System.IO.InvalidDataException("Invalid rail plane");
                int side=x<0?-1:1;
                int col=Mathf.RoundToInt((x+side*.5f*step-x0)/step);
                int start=Mathf.Max(0,Mathf.CeilToInt((zA-z0)/step));
                int end=Mathf.Min(nz-1,Mathf.FloorToInt((zB-z0)/step));
                if(col<1||col>=nx-1)continue;
                int prev=list.Count==0 || list[list.Count-1].x!=x ? -2 :
                    Mathf.RoundToInt((list[list.Count-1].z-z0)/step);
                for(int line=start;line<=end;line++){
                    int slot=line*nx+col;
                    int id=map[slot];
                    if(id<0||beds[slot]!=0||map[slot-side]>=0)continue;
                    if(!owners.Add(id))throw new System.IO.InvalidDataException("Ambiguous wall receiver");
                    float z=z0+line*step;
                    int b=list.Count*2;
                    float extra=side*(x0+col*step-x)-.00042f-.5f*step;
                    if(Mathf.Abs(extra)>.5f*step)throw new System.IO.InvalidDataException("Wall outside boundary cell");
                    int key=extensions.IndexOf(extra);
                    if(key<0){
                        key=extensions.Count;
                        if(key>=7)throw new System.IO.InvalidDataException("Too many distinct wall sections");
                        extensions.Add(extra);
                        if(key<4)slopeA[key]=extra;else slopeB[key-4]=extra;
                    }
                    int area=(int)((uint)ids[3*id]>>24);
                    if(area<1||area>16)throw new System.IO.InvalidDataException("Wall control area");
                    ids[3*id]|=(key+1)<<29;
                    list.Add(new FaceSite{owner=id,x=x,z=z,top=Mathf.Lerp(hA,hB,(z-zA)/(zB-zA)),
                        width=step*(area/12f)+extra});
                    if(prev==line-1){
                        if(side>0){Triangle(b-2,b-1,b);Triangle(b,b-1,b+1);}
                        else{Triangle(b-2,b,b-1);Triangle(b,b+1,b-1);}
                    }
                    prev=line;
                }
            }
            if(indices.Count==0)return;
            // Do not debit an isolated sample with no rendered interval.
            for(int k=0;k<list.Count;k++){
                var site=list[k];
                bool Connected(int i)=>i>=0 && i<list.Count && site.x==list[i].x &&
                    Mathf.Abs(Mathf.Abs(list[i].z-site.z)-step)<.0001f;
                site.weight=(Connected(k-1)?.5f:0f)+(Connected(k+1)?.5f:0f);
                list[k]=site;
            }
            filmMesh=new Mesh{name="石栏 · 雪粒接触层"};
            filmMesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            filmMesh.SetVertexBufferParams(2*list.Count,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.Float32,2));
            filmMesh.SetIndexBufferParams(indices.Count,IndexFormat.UInt16);
            filmMesh.SetIndexBufferData(indices.ToArray(),0,0,indices.Count,Flags);
            var bb=mesh.bounds;
            filmMesh.subMeshCount=1;
            filmMesh.SetSubMesh(0,new SubMeshDescriptor(0,indices.Count){bounds=bb,vertexCount=2*list.Count},Flags);
            filmMesh.bounds=bb;filmMesh.UploadMeshData(true);
            filmVertices=filmMesh.GetVertexBuffer(0);
            filmProperties=new MaterialPropertyBlock();
            filmProperties.SetFloat("_RimeOptics14",1f);
            climate.SetVector("WallExtentA14",slopeA);
            climate.SetVector("WallExtentB14",slopeB);
            Debug.Log($"SNOW_WELD widths={string.Join(",",extensions)}");
            faceSites=new ComputeBuffer(list.Count,24);faceSites.SetData(list);
            splitFilm=climate.FindKernel("SplitWall14");
            climate.SetBuffer(splitFilm,"CourtScratch14",scratch);
            climate.SetBuffer(splitFilm,"WallSites14",faceSites);
            climate.SetBuffer(splitFilm,"Vertex",filmVertices);
            climate.SetInt("WallCount14",list.Count);
            Debug.Log($"SNOW_WALL_SURVEY planes={planes} owners={list.Count} triangles={indices.Count/3}");
        }
        // Called from the weather clock, even when the camera is absent.
        // Matchings alternate in reverse order to avoid a persistent drift.
        internal void SettleImpacts(ComputeBuffer stock,ComputeBuffer age,ComputeBuffer audit,int tick){
            bool trace=audit!=null&&audit.count>1;
            int k=trace?traceImpacts:settleImpacts;
            climate.SetBuffer(k,"CourtSites14",receivers);
            climate.SetBuffer(k,"CourtMap14",links);
            climate.SetBuffer(k,"Out",stock);
            climate.SetBuffer(k,"SnowAge",age);
            if(trace)climate.SetBuffer(k,"SiteAudit",audit);
            for(int i=0;i<4;i++){
                climate.SetInt("ImpactSweep14",(tick&1)==0?i:3-i);
                climate.Dispatch(k,(count+255)/256,1,1);
            }
        }
        internal void Publish(ComputeBuffer current){
            BeginPublish14(current);
            FinishPublish14(current);
        }
        // After the final BA sweep, only scratch contains live court depths.
        // The stream is free until form + contacts republish every vertex.
        internal GraphicsBuffer BeginPublish14(ComputeBuffer current){
            int groups=(count+255)/256;
            climate.SetBuffer(gather,"Prev",current);
            climate.Dispatch(gather,groups,1,1);
            // Reuse the unpublished vertex stream for the alternate iterate.
            for(int i=0;i<3;i++){
                climate.Dispatch(ab,groups,1,1);climate.Dispatch(ba,groups,1,1);
            }
            if(faceSites!=null)climate.Dispatch(splitFilm,(faceSites.count+63)/64,1,1);
            return vertices;
        }
        internal void FinishPublish14(ComputeBuffer current){
            int groups=(count+255)/256;
            climate.Dispatch(form,groups,1,1);
            climate.Dispatch(contacts,(quarters+127)/128,1,1);
            shelf?.Publish(current);
            leftReturn?.Mark();rightReturn?.Mark();
            ready=true;
        }
        // Full stock readback is exclusive to the snapshot worker.
        // Live reflection samples only the small registered shelf strips.
        internal void Capture(string file){
            shelf?.Capture(file+".upper");
            int first=count+4*quarters;
            if(mesh.vertexCount>first){
                var read=AsyncGPUReadback.Request(vertices,32*(mesh.vertexCount-first),32*first);
                read.WaitForCompletion();
                if(read.hasError)throw new InvalidOperationException("Court edge snapshot failed");
                SnowInput.SaveSnapshot14(file+".rim",read);
            }
            var page=new float[16384];
            using var f=System.IO.File.Create(file);
            for(int i=0;i<count;i+=page.Length){
                int n=Math.Min(count-i,page.Length);
                scratch.GetData(page,0,i,n);
                f.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(page.AsSpan(0,n)));
            }
        }
        internal void Submit(Material solid,Material powder){
            if(!ready)return;
            shelf?.Submit(solid,powder);
            leftReturn?.Poll(scratch,key);rightReturn?.Poll(scratch,key);
            if(filmMesh){
                var layerParams=new RenderParams(powder){shadowCastingMode=ShadowCastingMode.Off,receiveShadows=true,
                    motionVectorMode=MotionVectorGenerationMode.ForceNoMotion,worldBounds=filmMesh.bounds,matProps=filmProperties};
                Graphics.RenderMesh(layerParams,filmMesh,0,Matrix4x4.identity);
            }
            var rp=new RenderParams(solid){shadowCastingMode=ShadowCastingMode.On,receiveShadows=true,
                motionVectorMode=MotionVectorGenerationMode.ForceNoMotion};
            for(int layer=0;layer<2;layer++){
                if(layer==1){rp.material=powder;rp.shadowCastingMode=ShadowCastingMode.Off;}
                for(int b=0;b<mesh.subMeshCount;b++){
                    rp.worldBounds=regions[b];
                    Graphics.RenderMesh(rp,mesh,b,Matrix4x4.identity);
                }
            }
        }
        public void Dispose(){
            leftReturn?.Release();rightReturn?.Release();
            shelf?.Dispose();if(secondary)UnityEngine.Object.Destroy(secondary);
            filmVertices?.Dispose();faceSites?.Dispose();
            if(filmMesh)UnityEngine.Object.Destroy(filmMesh);
            vertices?.Dispose();receivers?.Dispose();links?.Dispose();scratch?.Dispose();fans?.Dispose();
            if(mesh)UnityEngine.Object.Destroy(mesh);
        }
    }
}