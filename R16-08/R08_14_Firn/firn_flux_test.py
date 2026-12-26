"""Dispatch the production timber flux function on the DX11 device, reading real pre-change parent and age snapshots."""
from firn_buffers import *
from firn_coupling import bed
def test():
    file=flight.parent/'TimberFlux14.bytes'
    with file.open('rb') as f:
        assert f.read(8)==b'JXWOOD01'
        with cells.open('rb') as c:assert c.read(48)[16:]==f.read(32)
        count,m,n=struct.unpack('<3I',f.read(12))
        sizes=np.fromfile(f,'u4',m)
        table=np.fromfile(f,'u4').reshape(n,4)
        assert sizes.sum()==n and count==7746300
    ii,jj=table[:,:2].T
    assert len(np.intersect1d(ii,jj))==0
    assert np.bincount(ii,weights=table[:,3].copy().view('f4')).max()<=1.00001
    for part in np.split(table[:,:2],sizes.cumsum()[:-1]):assert np.unique(part).size==part.size
    b=bed()
    source=read('MeshClimate.compute')
    fn=source[source.index('float2 displaced14('):].split('\n}',1)[0]+'\n}'
    code='StructuredBuffer<float4> In:register(t0); RWByteAddressBuffer Test:register(u0);\n'+fn
    code+="""
[numthreads(128,1,1)]
void Check(uint i:SV_DispatchThreadID){
 if(i>=COUNT)return;
 float4 da=In[i*4+2];
 float2 q=displaced14(In[i*4],In[i*4+1],da.xy,da.z,asuint(da.w),In[i*4+3].xy);
 Test.Store2(i*8,asuint(q));
}
"""
    data=[]
    for phase in ('dry','first','steady','squall','easing','deep','continued','settled','dryReceiver','frozen','full'):
        path=D/'firCandidate'/(phase if phase not in ('dryReceiver','frozen','full') else 'first')
        states=np.memmap(path/'current.bin','f4','r').reshape(-1,2)
        age=np.memmap(path/'ageClasses.bin','u4','r')
        inp=np.zeros((n,4,4),'f4')
        inp[:,0]=b[ii,:4];inp[:,1]=b[jj,:4]
        inp[:,2,:2]=states[ii];inp[:,2,2]=states[jj,0];inp[:,2,3]=age[ii].view('f4')
        inp[:,3,:2]=table[:,2:].copy().view('f4')
        if phase=='dryReceiver':inp[:,2,:3]=[.006,0.,0.];inp[:,2,3]=0.
        if phase=='frozen':inp[:,2,3]=np.float32(0x3c00).astype('u4').view('f4')
        if phase=='full':inp[:,2,2]=inp[:,1,3]
        data.append((phase,inp))
    g=Hardware()
    try:
        combined=np.stack([q[1] for q in data]);num=n*len(data)
        g.input(combined,0,16)
        out=allocate(g,num*8,0)
        run(g,code.replace('COUNT',str(num)+'u'),'Check',num)
        values=download(g,out,g.buf(num*8,0),num*8).reshape(len(data),n,2)
    finally:g.close()
    report={}
    for (phase,d),z in zip(data,values):
        valid=(z[:,0]<0)&(z[:,1]>0)
        z[~valid]=0.
        assert np.isfinite(z).all() and (d[:,2,0]+z[:,0]>=0).all()
        assert (d[valid,2,2]+z[valid,1]<=d[valid,1,3]+1.e-7).all()
        bonded=np.maximum(.0012,d[:,2,3].copy().view('f2').reshape(n,2)[:,0].astype('d'))
        assert (d[valid,2,0]+z[valid,0]>=bonded[valid]-1e-8).all()
        take,give=np.sum(z.astype('d'),axis=0)*.4
        err=abs(take+give)/max(1e-12,give)
        assert err<.001
        if phase in ('dry','frozen','full'):assert give==0.
        if phase=='dryReceiver':assert give>0
        report[phase]=dict(active=int(valid.sum()),debitLitres=-take,creditLitres=give,error=err)
        print(phase,int(valid.sum()),'L',round(give,6),'rel',round(err,9))
    (B/'timber-stocks.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':test()
