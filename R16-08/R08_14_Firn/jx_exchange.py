"""Inventory uses unique releases and credits. Impact demand includes repeat encounters."""
from pathlib import Path
import numpy as np,json,re,sys
D=Path(__file__).parent
def read(log,prefix):
    return {p:{k:float(v) for k,v in re.findall(r'(\w+)=([-+\d.Ee]+)',s)} for p,s in re.findall('^'+prefix+r' (\w+) (.+)$',log,re.M)}
def audit(dest,require=False):
    log=dest.with_suffix('.log').read_text('utf8',errors='replace')
    first=int(re.search(r'^SNOW_SPANS .* firstSlot=(\d+)',log,re.M)[1])
    branches=read(log,'GROVE_MPM')
    bridge=read(log,'SNOW_BRIDGE')
    detail=read(log,'SNOW_EXCHANGE')
    if require:assert len(bridge)==len(detail)==len(branches)==8
    out=[]
    for phase,b in bridge.items():
        src=np.fromfile(dest/phase/'fragments.bin','<f4').reshape(-1,12)
        released=src[:,8].astype('d')*.0004
        assert np.isfinite(released).all() and (released>=0).all()
        r=dict(phase=phase,buildingReleased=float(released.sum()),upperSlotReleased=float(released[first:].sum()),
             treeReleased=branches[phase]['input'],toHall=b['toHall'],toTree=b['toTree'],above45=b['elevated'],
             below154=b['toHall']-b['upper'],twigHits=b['boughHits'],twigSeats=b['boughSeats'],hallHits=b['hallHits'],hallSeats=b['hallSeats'])
        if phase in detail:
            d=detail[phase]
            assert d['roofSource']<=r['toTree']<=r['buildingReleased']+1e-8
            assert d.get('edgeTarget',0)<=d['roofTarget']<=r['toHall']<=r['treeReleased']+1e-8
            assert r['toTree']<=d['twigWant']<=d['twigIncident']
            assert r['toHall']<=d['hallWant']<=d['hallIncident']-d['hallWall']+1e-9
            assert d['twigFull']<=d['twigLimited']<=r['twigHits']
            r.update(d,twigCapacityLoss=d['twigWant']-r['toTree'],hallCapacityLoss=d['hallWant']-r['toHall'])
        out.append(r)
    return out
if __name__=='__main__':
    data=audit(D/(sys.argv[1] if len(sys.argv)>1 else 'jxLive'),'--require' in sys.argv)
    (D/'bench/jx-exchange.json').write_text(json.dumps(data,indent=2))
    for k,v in data[-1].items():print(k,v)