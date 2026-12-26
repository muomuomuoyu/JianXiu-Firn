"""Front courtyard. Project the tread into the post-settlement ground in DX11.
Compare surface normals to central differences, away from overlap and rail ends."""
from firn_replay import *
def paving():
    path=cells.with_suffix('')
    with path.open('rb') as f:
        version,n,faces,bodies,x,z,X,Z,_,_,dx,_=struct.unpack('<4I8f',f.read(48))
        off=48+bodies*(20+4*(8192+32))
    assert n==7746300 and off+44*n+4*faces==path.stat().st_size
    tab=np.memmap(path,'<f4','r',offset=off,shape=(n,11))
    ix,iz=int(round((-6.4-x)/dx)),int(round((-9.5-z)/dx))
    w,h=641,55
    origin=(x+dx*ix,z+dx*iz,dx)
    sites=np.full((h*w,),n,'i4')
    for t in range(0,n,65536):
        batch=tab[t:t+65536]
        sel=np.flatnonzero((batch[:,1]>=-.00015)&(batch[:,1]<.0005))
        u=np.rint((batch[sel,0]-x)/dx).astype(int)-ix
        v=np.rint((batch[sel,2]-z)/dx).astype(int)-iz
        use=(u>=0)&(u<w)&(v>=0)&(v<h)
        np.minimum.at(sites,v[use]*w+u[use],t+sel[use])
    keep=sites<n
    print('survey',keep.sum(),w*h,origin,flush=True)
    table=np.full(h*w,-1,'i4')
    table[keep]=np.arange(keep.sum())
    # Triangle area weights on the planar ground chart. Discard a halo
    # of at least eight cells around gaps and outside the measured crop.
    faces=np.zeros((h,w),'i4')
    mask=keep.reshape(h,w)
    cells4=mask[:-1,:-1]&mask[1:,1:]&mask[:-1,1:]&mask[1:,:-1]
    faces[:-1,:-1]+=4*cells4;faces[1:,1:]+=4*cells4
    faces[1:,:-1]+=2*cells4;faces[:-1,1:]+=2*cells4
    packed=np.zeros((keep.sum(),3),'<u4')
    packed[:,0]=np.arange(keep.sum())+(faces.ravel()[keep]<<24)
    packed[:,1]=np.flatnonzero(keep)
    packed[:,2]=tab[sites[keep],3].view('u4')
    return packed,table,sites[keep],w,h,origin
def build(g,n,w,h,origin):
    s=read('MeshClimate.compute')
    src=s[s.index('float hash(float2'):s.index('}',s.index('float field(float2'))+1]
    src+=s[s.index('float relief14('):s.index('}',s.index('float relief14('))+1]
    src+=s[s.index('float extension14('):s.index('// A late branch / cornice')]
    src+=s[s.index('[numthreads',s.index('void TraceImpacts14')):s.index('// Integrate each measured half-cell')]
    src=("""
static const uint CourtCount14=%du,CourtWidth14=%du,CourtLength14=%du;
static const float4 CourtOrigin14=float4(%.9f,%.9f,%.9f,%d.);
static const float4 WallExtentA14=0.,WallExtentB14=0.;
StructuredBuffer<uint3> CourtSites14:register(t0);
StructuredBuffer<int> CourtMap14:register(t1);
StructuredBuffer<float2> Prev:register(t2);
RWByteAddressBuffer Vertex:register(u0);
RWStructuredBuffer<float> CourtScratch14:register(u1);
"""%(n,w,h*w,*origin,w))+src
    def shader(text,name):
        code=compile_shader(text,name,'MeshClimate.compute')
        return g.create(18,(P,C.c_char_p(code)),(C.c_size_t,len(code)),(P,None))
    ks=[shader(src,name) for name in ['GatherCourt14','CourtAB14','CourtBA14','FormCourt14']]
    def dispatch(k):
        call(g.c,69,None,(P,k),(P,None),(U,0))
        call(g.c,41,None,(U,(n+255)//256),(U,1),(U,1))
    def path(source):
        join=source[:source.index('    if(inside<0.)return p;')]+'    return p;\n}\n'
        join="""
static const float4 _GraphLocal=float4(0.,-8.74,-5.69,7.42);
static const float _GraphEnabled=-1.;
StructuredBuffer<float4> Samples:register(t3);
RWByteAddressBuffer Vertex:register(u0);
float4 fetch14(int2 cell){return Samples[2200*cell.y+cell.x];}
#define LOAD_TEXTURE2D(src,coord) fetch14(coord)
""" +join+"""
[numthreads(256,1,1)]
void Bend(uint k:SV_DispatchThreadID){
    if(k>=%du)return;
    float3 pos=asfloat(Vertex.Load3(k*32));
    float3 norm=asfloat(Vertex.Load3(k*32+12));
    pos=joinLanding14(pos,norm);
    Vertex.Store3(k*32,asuint(pos));
    Vertex.Store3(k*32+12,asuint(norm));
}"""%n
        return shader(join,'Bend')
    def form(bend):
        for k in ks[:1]+ks[1:3]*3+ks[-1:]+[bend]:dispatch(k)
    return path,form
def main():
    for _ in range(45):
        if free_mb()>1850:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for the ground probe')
    packed,table,sites,w,h,origin=paving()
    n=len(packed)
    source=(D/'Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/SnowOptics.hlsl').read_text('utf-8-sig')
    after=source[source.index('float joinDistance('):source.index('// Match only a wet')]
    before=(D/'bench/join-control.txt').read_text('utf8')
    g=Hardware()
    report={}
    try:
        g.input(packed,0,12);g.input(table,1,4)
        buf=allocate(g,n*32,0);stage=g.buf(n*32,0)
        scratch=g.buf(n*4,128,None,4)
        desc=(U*5)(0,1,0,n,0)
        view=g.create(8,(P,scratch),(P,desc))
        call(g.c,68,None,(U,1),(U,1),(P,C.byref(view)),(P,None))
        path,form=build(g,n,w,h,origin)
        bends=[path(source) for source in [before,after,(B/'join-handoff.txt').read_text('utf8')]]
        from scipy.ndimage import binary_erosion
        ok=binary_erosion((table>=0).reshape(h,w),iterations=8)
        for phase in ('dry','first','steady','squall','easing','deep','continued','settled'):
            f=B/'temp'/('footpath-'+phase+'.bin')
            if not f.exists():continue
            stock=np.memmap(flow/phase/'current.bin','<f4','r').reshape(-1,2)[sites]
            lut=np.fromfile(f,'f4')
            g.input(stock,2,8);g.input(lut,3,16)
            result=[];fields=[]
            for bend in bends:
                form(bend)
                field=download(g,buf,stage,n*32).reshape(-1,8)[table].reshape(h,w,8)
                fields.append(field)
                depth=field[:,:,1].astype(float)
                norm=field[:,:,3:6].astype(float)
                dz,dx=np.gradient(depth,origin[2])
                normal=np.stack([-dx,np.ones_like(dz),-dz],-1)
                normal/=np.linalg.norm(normal,axis=-1,keepdims=True)
                err=np.arccos(np.clip((norm*normal).sum(-1),-1,1))*180/np.pi
                mask=binary_erosion((table>=0).reshape(h,w),iterations=2)
                toe=mask&(np.abs(field[:,:,2]+8.66)<.041)&(abs(field[:,:,0])<6.)
                toe&=field[:,:,2]<-8.641
                assert toe.sum()>1600 and np.isfinite(err[toe]).all()
                if phase=='deep':
                    print('handoff',int(toe.sum()),np.unique(field[toe,2]),np.round(np.percentile(err[toe],[50,95,100]),5) if toe.any() else '-',flush=True)
                ix=ok&(field[:,:,2]>=-9.16)&(field[:,:,2]<-8.675)&(abs(field[:,:,0])<6.)
                assert ix.sum()>8000 and np.isfinite(err[ix]).all()
                result.append(dict(rms=float((err[ix]**2).mean()**.5),p95=float(np.percentile(err[ix],95)),peak=float(err[ix].max()),n=int(ix.sum()),bridgeRms=float(np.mean(err[toe]**2)**.5),bridge95=float(np.percentile(err[toe],95)),bridgeMax=float(err[toe].max()),bridgeN=int(toe.sum())))
            delta=abs(fields[0]-fields[1])
            print(phase,'rms,p95,peak',[[round(row[k],4) for k in ['rms','p95','peak']] for row in result],'height difference',delta[:,:,1].max(),flush=True)
            assert np.array_equal(fields[0][:,:,:3],fields[1][:,:,:3])
            if phase in ('deep','squall','easing','settled'):
                assert result[1]['bridgeMax']<=result[2]['bridgeMax']+.001
                assert result[1]['bridge95']<=result[2]['bridge95']+.001
            report[phase]=dict(control=result[0],active=result[1],prior=result[2],maxHeightChangeMm=float(delta[:,:,1].max()*1000))
    finally:g.close()
    assert len(report)==8
    (B/'slope-light.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
