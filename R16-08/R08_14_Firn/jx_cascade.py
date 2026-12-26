"""Independent, phase-aligned audit for measured shelves and recaptured canopy fragments."""
from pathlib import Path
import numpy as np,re,sys,json,csv
from jx_flight import check
D=Path(__file__).parent
def read(root,log,*,compute_only=False):
    def rows(name):
        with (root/name).open(encoding='utf-8-sig') as source:
            return list(csv.DictReader(source))
    stats=check(root,log,compute_only=compute_only)
    start=int(re.search(r'^SNOW_SPANS .*firstSlot=(\d+)',log,re.M)[1])
    forest=re.findall(r'^GROVE_MPM (\w+) (.+)',log,re.M)
    assert len(forest)==8 and 'SNOW_ROUTE_DONE' in log
    result=[]
    bridge=dict(re.findall(r'^SNOW_BRIDGE (\w+) (.+)',log,re.M))
    records=rows('canopy.fall.csv')
    assert len(records)==8
    for (phase,line),item,tree in zip(forest,stats,records):
        assert phase==item['phase']==tree['stage']
        mass={k:float(v) for k,v in re.findall(r'(\w+)=(\S+)',line)}
        assert abs(mass['residual'])<.0000001+.00001*mass['input']
        assert abs(mass['caught']-float(tree['recaptured_m3']))<.000002
        led={k:float(v) for k,v in re.findall(r'(\w+)=([0-9.]+)',bridge.get(phase,''))}
        if bridge:
            assert len(bridge)==8 and 'linked=True' in bridge[phase]
            assert abs(float(tree['toHall_m3'])-led['toHall'])<2e-9
            assert led['upper']<=led['toHall'] and led['hallSeats']<=led['hallHits'] and led['boughSeats']<=led['boughHits']
            if result:assert all(v>=result[-1]['bridge'][k] for k,v in led.items())
        assert abs(float(tree['released_m3'])-float(tree.get('toHall_m3',0))-float(tree.get('queued_m3',0))-sum(float(tree[n+'_m3']) for n in ('ground','flying','export','recaptured')))<.00015
        f=root/phase/'fragments.bin'
        u=np.memmap(f,'<u4','r').reshape(-1,12)
        p=np.memmap(str(f)+'.apic','<f4','r').reshape(-1,20)
        stock=u[start:,8:].view('f4').astype('d').sum(axis=0)*.0004
        assert abs(stock[0]-stock[1]-stock[3])<1e-8+.0001*stock[0]
        hits,split,repeat,diverted=u[start:,4:8].sum(axis=0).tolist()
        visible=(p[:,3]>0)&((u[:,2]&65535)>0)&((u[:,2]&262144)==0)
        centre=visible&(abs(p[:,0])<6.85)&(p[:,2]<-6.1)&(p[:,2]>-8.8)&(p[:,1]<1.9)
        near=visible&(np.abs(p[:,0])<9.5)&(p[:,2]<-3.8)&(p[:,2]>-5.8)&(p[:,1]<1.9)
        z=u[start:,10].copy().view('f4')
        base=-z-1.
        landed=base[base>1.54]
        roof=dict(upperLandingWitnesses=len(landed),maxLandingY=float(landed.max(initial=0)),released=stock[0],returned=stock[1],held=stock[3],hits=hits,fractures=split,recontact=repeat,alternate=diverted)
        result.append(dict(phase=phase,tree=mass,bridge=led,roof=roof,slopeVisible=int(centre.sum()),frontRowVisible=int(near.sum())))
        print(phase,'slope',centre.sum(),'posts',near.sum(),'roof',round(stock[0],7),round(stock[1],7),hits,split,repeat,'tree hits',mass['hits'])
    assert min(result[-1]['tree'][k] for k in ('caught','ground','split'))>0.
    assert min(result[-1]['roof'][k] for k in ('returned','recontact','fractures','upperLandingWitnesses'))>0.
    return result
if __name__=='__main__':
    root=D/('jxLiveCheck' if '--staging' in sys.argv else 'jxLive')
    info=read(root,root.with_suffix('.log').read_text('utf8',errors='replace'))
    (D/'bench'/('jx-cascade-trial.json' if '--staging' in sys.argv else 'jx-cascade.json')).write_text(json.dumps(info,indent=2))