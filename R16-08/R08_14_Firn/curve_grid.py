"""Replay the eight measured weather states on the whole receiver grid.
One attached MPM tick per snapshot, without the renderer or fragment launch.
This is a binding and envelope check, not an end-to-end weather run."""
from curve_mpm import simulate,B,np,json,time
base=json.loads((B/'curve-layers.json').read_text())
out={}
pool=[1,1]
for phase,stats,count,values in simulate(True,True):
    dist=base[phase]['distribution']
    assert count==base[phase]['extra'],(phase,count,base[phase])
    assert stats[0]==sum(i*q for i,q in enumerate(dist))
    pool=[pool[1],max(pool[0],(count+8191)&~8191)]
    used=570533*8+sum(pool)*80
    out[phase]=dict(active=int(stats[0]),columns=int(stats[7]),upper=count,moving=int(stats[3]),motionMetres=float(np.max(np.abs(values[:,:3]))),layerBytes=used,savedBytes=570533*240-used)
    print(phase,out[phase],flush=True)
assert len(out)==8
(B/'curve-grid.json').write_text(json.dumps(out,indent=2))
