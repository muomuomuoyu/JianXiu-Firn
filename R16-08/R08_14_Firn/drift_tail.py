"""Independent endpoint test for the detached MPM tail and the contact graph.
A stored particle is an instantaneous observation; it cannot prove the path
between two captures. Never reinterpret the nominal destination as a credit.
"""
from firn_facets import ASSETS,bed
from pathlib import Path
import numpy as np,sys,json
from scipy.spatial import cKDTree
D=Path(__file__).resolve().parent
B=D/'bench'
def check(slot):
    assert slot in ('firDrift','firCrest')
    cats=np.fromfile(B/'timber-class.bin','u1')
    pairs=np.fromfile(ASSETS/'TimberFlux14.bytes','<u4',offset=56).reshape(-1,4)[:,:2]
    assert len(cats)==len(pairs)==25542
    base=bed()
    trees={}
    result={}
    for family in (2,7):
        index=pairs[cats==family].ravel()
        assert len(np.unique(index))==len(index)
        xyz=base[index,:3].astype('d')
        trees[family]=(index,cKDTree(xyz))
    for phase in 'dry first steady squall easing deep continued settled'.split():
        d=D/slot/phase
        packet=np.fromfile(d/'fragments.bin.apic','<f4').reshape(-1,20)
        account=np.fromfile(d/'fragments.bin','<u4').reshape(-1,12)
        assert len(packet)==len(account)
        ledger=account[:,8:].copy().view('<f4')
        free=packet[:,3]>0
        assert np.all(np.isfinite(packet[free,:8]))
        stock=np.memmap(d/'current.bin','<f4','r').reshape(-1,2)
        obs={'active':int(free.sum()),'totalTail':len(packet),'positiveLedger':int((ledger[:,1]>0).sum())}
        for family,(points,tree) in trees.items():
            ds=tree.query(packet[free,:3],k=1,workers=1)[0]
            thick=stock[points,0]
            obs[str(family)]=dict(endpoints=len(points),wet=int((thick>0).sum()),
                maxMm=float(thick.max()*1000),nearestFreeMm=None if not len(ds) else float(1000*ds.min()),
                within20mm=int((ds<.020).sum()),within10cm=int((ds<.100).sum()))
        result[phase]=obs
        print(phase,obs,flush=True)
    (B/('drift-tail-'+slot+'.json')).write_text(json.dumps(result,indent=2))
if __name__=='__main__':check(sys.argv[1])
