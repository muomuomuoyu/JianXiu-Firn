"""Exercise the actual production pair kernels and the compiled trace path."""
from compile13 import S,D
from relay_gpu import run
import numpy as np,json
s=(S/'MeshClimate.compute').read_text('utf8')
start=s.index('int courtLink14(')
end=s.index('void GatherCourt14(',start)
body=s[start:end].rsplit('[numthreads',1)[0]
count=13*11
src="""
StructuredBuffer<uint3> CourtSites14:register(t0);
StructuredBuffer<int> CourtMap14:register(t1);
RWStructuredBuffer<float2> Out:register(u0);
RWStructuredBuffer<uint> SnowAge:register(u1);
RWStructuredBuffer<float4> SiteAudit:register(u2);
static const uint CourtWidth14=13,CourtCount14=143,CourtLength14=143;
static const float4 CourtOrigin14=float4(0,0,.02,0);
"""
def test(trace):
    node=np.zeros((count,3),'u4')
    node[:,0]=np.arange(count)|(12<<24);node[:,1]=np.arange(count)
    # Isolated discontinuity, a raised shelf, a completely compacted bank, and a return.
    node[8,1]|=140<<22
    node[36,0]|=1<<29
    node[:,2].view('f4')[:]=1.
    node[72:73,2].view('f4')[:]=.362
    grid=np.arange(count,dtype='i4')
    grid[37]=-1
    # Slot 37 is a gap: remove its source from the domain by marking it as a shelf too.
    node[37,1]|=120<<22
    state=np.full((count,2),.36,'f4');state[:,1]=np.arange(count)
    state[[8,36,37,71,122],0]=[.95,.79,.78,.728,.75]
    before=state.copy()
    age=np.zeros((count,2),'f2');age[122]=[.75,.6]
    age=age.view('u4').reshape(-1)
    ledger=np.zeros((count,4),'f4')
    for sweep in (0,1,2,3,3,2,1,0):
        prog=('#define JX_TRACE_IMPACT14 1\n' if trace else '')+src+body.replace('uint ImpactSweep14;',f'static const uint ImpactSweep14={sweep};')
        state,after,ledger=run(prog,'TraceImpacts14' if trace else 'SettleImpacts14',[(node,12),(grid,4)],[(state,8),(age,4),(ledger,16)],1)
        assert np.array_equal(age,after)
        assert np.all(state[:,0]<=node[:,2].view('f4')+1.e-6)
    assert np.array_equal(state[[8,36,37,122]],before[[8,36,37,122]])
    assert np.array_equal(state[:,1],before[:,1])
    assert .36<state[71,0]<.52
    delta=state[:,0].astype(float)-before[:,0]
    assert abs(delta.sum())<.000001 and np.isfinite(state).all()
    if trace:assert np.max(abs(ledger[:,3]-.0004*delta))<1.e-10
    return state,dict(peak=float(state[71,0]),error=float(abs(delta.sum())/before[:,0].sum(dtype='d')),trace=trace)
if __name__=='__main__':
    a,b=test(False)
    c,d=test(True)
    assert np.array_equal(a,c)
    print(b,d)
    (D/'bench/impact-kernel.json').write_text(json.dumps([b,d],indent=2))
