"""Independent accounting of all detached APIC particles, grouped by source pair."""
from pathlib import Path
import numpy as np,json,re
D=Path(__file__).resolve().parent
phases='dry first steady squall easing deep continued settled'.split()
def capacity(log):
    slots=int(re.search(r'^SNOW_MPM .* slots=(\d+)',log,re.M).group(1))
    assert 0<slots<2**24 and slots%2==0
    return slots
def check(root,log,*,compute_only=False):
    shots=re.findall(r'^SNOW_CLUMP_DRAW (\d+) pieces (\d+) faces',log,re.M)
    if compute_only:
        assert 'SNOW_CLIMATE_ONLY 7746300' in log and not shots
        shots=[(None,None)]*len(phases)
    assert len(shots)==8,shots
    output=[]
    for phase,(shown,tri) in zip(phases,shots):
        f=root/phase/'fragments.bin'
        rec=np.memmap(f,'<u4','r').reshape(-1,12)
        metrics=rec[:,8:].view('f4')
        particle=np.memmap(str(f)+'.apic','<u4','r').reshape(-1,20)
        state=particle[:,:8].view('<f4')
        assert len(state)==len(metrics)==capacity(log)
        assert np.isfinite(state).all() and np.isfinite(metrics).all()
        assert np.all(state[:,3]>=0) and np.array_equal(state[:,3],metrics[:,3])
        assert np.isfinite(particle[:,8:].view('f2')).all()
        held=state[:,3]>0
        visible=held&((rec[:,2]&65535)>0)&((rec[:,2]&262144)==0)
        if not compute_only:assert int(shown)==int(visible.sum()) and int(shown)*20==int(tri)
        if held.any():
            pos=state[held,:3]
            assert pos[:,1].min()>-.01 and np.max(np.abs(pos[:,0]))<15.2 and np.max(np.abs(pos[:,2]))<13.7 and pos[:,1].max()<20.,(phase,pos.min(0),pos.max(0))
            assert np.all((state[held,7]>.64)&(state[held,7]<1.13))
        byPair=metrics.astype('d').reshape(-1,2,4).sum(axis=1)*.0004
        launched,deposited,_,airborne=byPair.sum(axis=0)
        error=byPair[:,0]-byPair[:,1]-byPair[:,3]
        rel=float(abs(error).sum()/max(1.e-12,launched))
        assert rel<.001,(phase,rel)
        hits,split,repeat,diverted=map(int,rec[:,4:8].sum(axis=0,dtype=np.uint64))
        multi=int(np.count_nonzero(held&((rec[:,2]&65535)>=8)))
        item=dict(phase=phase,held=float(airborne),released=float(launched),returned=float(deposited),
            active=int(held.sum()),visible=None if compute_only else int(shown),aged=multi,hits=hits,fractures=split,recontact=repeat,alternate=diverted,relativeL1=rel)
        if output:
            for field in ('released','returned','fractures','hits','recontact'):
                assert item[field]>=output[-1][field],(phase,field)
        print(phase,shown,multi,'m3',round(launched,7),round(deposited,7),round(airborne,7),'hits',hits,'split',split,'repeat',repeat,'L1',rel,flush=True)
        output.append(item)
    assert max(a['aged'] for a in output)>0 and output[-1]['returned']>0
    assert min(output[-1][key] for key in ('fractures','alternate','recontact'))>0
    return output
if __name__=='__main__':
    data=check(D/'jxLive',(D/'jxLive.log').read_text('utf8',errors='replace'))
    (D/'bench/jx-flight.json').write_text(json.dumps(data,indent=2),'utf8')