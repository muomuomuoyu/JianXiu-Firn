"""One physical timber step with all real disjoint matchings, including parent writes,
age, per-site budget and accumulated debit/credit readback. No camera or evolution."""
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
    # Compact referenced bed IDs only. All graph endpoints remain shared.
    ids,remap=np.unique(table[:,:2].ravel(),return_inverse=True)
    table[:,:2]=remap.reshape(-1,2)
    src=read('MeshClimate.compute')
    code=src[src.index('StructuredBuffer<uint4> TimberPairs14;'):src.index('// Short, mutually visible support')]
    code=code.replace('uint TimberFirst14,TimberCount14,TimberReset14;', 'cbuffer Settings:register(b0){uint TimberFirst14,TimberCount14,TimberReset14;};')
    code=code.replace(' TimberPairs14;',' TimberPairs14:register(t1);').replace(' TimberBalance14;',' TimberBalance14:register(u2);')
    code="""
StructuredBuffer<float4> Base:register(t0);
RWStructuredBuffer<float2> Out:register(u0);
RWStructuredBuffer<uint> SnowAge:register(u1);
RWStructuredBuffer<float4> SiteAudit:register(u3);
static const uint TraceSlips=1u;
static const float Step=.02;
float4 site(uint i){return Base[i];}
"""+code
    result={}
    bytecode=compile_shader(code,'TimberFlux14','TimberFlux14.compute')
    b=bed()
    levels=np.fromfile(B/'timber-map.bin','<u2').reshape(n,4)[:,0]
    cpu=json.loads((B/'timber-survey.json').read_text())
    assert cpu['input']=='firCoupled' and cpu['edges']==n
    controls=('dryReceiver','thickSource','frozen','full')
    for phase in ('dry','first','steady','squall','easing','deep','continued','settled')+controls:
        path=D/'firCoupled'/('first' if phase in controls else phase)
        g=Hardware()
        def copy(buf,arr):
            return download(g,buf,g.buf(arr.nbytes,0),arr.nbytes).view(arr.dtype).reshape(arr.shape)
        try:
            g.input(b[ids,:4],0,16);g.input(table,1,16)
            original=np.memmap(path/'current.bin','f4','r').reshape(-1,2)[ids].copy()
            age=np.memmap(path/'ageClasses.bin','u4','r')[ids].copy()
            donor,receiver=table[:,:2].T
            if phase in ('dryReceiver','thickSource'):
                original[donor,0]=np.minimum(.006 if phase=='dryReceiver' else .012,b[ids[donor],3])
                original[donor,1]=0
                original[receiver,0]=0
                age[donor]&=np.uint32(0xffff0000)
            if phase=='frozen':
                age[donor]=(age[donor]&np.uint32(0xffff0000))|np.uint32(0x3c00)
            if phase=='full':original[receiver,0]=b[ids[receiver],3]
            zero=np.zeros((len(ids),4),'f4')
            led=np.zeros((n,4),'f4')
            stock=buffer(g,original,0,8);old=buffer(g,age,1,4)
            ledger=buffer(g,led,2,16);site=buffer(g,zero,3,16)
            shader=g.create(18,(P,C.c_char_p(bytecode)),(C.c_size_t,len(bytecode)),(P,None))
            call(g.c,69,None,(P,shader),(P,None),(U,0))
            lo=0
            for length in sizes:
                cb=g.buf(16,4,np.array([lo,length,1,0],'<u4'))
                call(g.c,71,None,(U,0),(U,1),(P,C.byref(cb)))
                call(g.c,41,None,(U,(int(length)+127)//128),(U,1),(U,1))
                lo+=int(length)
            actual=copy(stock,original);hist=copy(old,age);budget=copy(site,zero);balance=copy(ledger,led)
            assert np.array_equal(hist,age) and np.array_equal(actual[:,1],original[:,1])
            assert np.isfinite(actual).all() and (actual>=0.).all()
            change=(actual[:,0].astype('d')-original[:,0])*.0004
            debit,credit,drift,events=balance.sum(axis=0,dtype='d')
            diff=abs(change-budget[:,2])
            i=np.argmax(diff)
            print('largest write/ledger delta',ids[i],original[i,0],actual[i,0],budget[i,2],change[i],diff[i],flush=True)
            assert np.allclose(budget[:,2],change,atol=1e-12,rtol=2e-6) and np.array_equal(budget[:,2],budget[:,3])
            assert (phase in ('dry','frozen','full'))==(debit==0.)
            if phase in ('dry','frozen','full'):assert np.array_equal(actual,original)
            if phase=='thickSource':assert int(events)==n
            err=abs(change.sum())/max(1.e-12,debit)
            assert max(err,drift/max(1e-12,debit))<.001
            result[phase]=dict(events=int(events),debitL=debit*1e3,creditL=credit*1e3,maxDifferenceM3=float(abs(change-budget[:,2]).max()),relative=err)
            measured={}
            for level in range(1,5):
                d,c,a,moves=balance[levels==level].sum(axis=0,dtype='d')
                check=cpu['levels'][str(level)]['phases'][phase]
                assert int(moves)==check['events'] and abs(d*1000-check['debitL'])<2e-6 and abs(c*1000-check['creditL'])<2e-6,(phase,level,moves,d*1000,c*1000,check)
                measured[level]=dict(debitL=d*1000,creditL=c*1000,events=int(moves))
            result[phase]['storeys']=measured
            print(phase,int(events),round(debit*1e3,6),err,flush=True)
        finally:g.close()
    probes={k:result.pop(k) for k in controls}
    (B/'timber-controls.json').write_text(json.dumps(probes,indent=2))
    (B/'timber-dispatch.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':test()
