"""Distinguish silhouette curvature from raster threshold changes."""
import firn_projection as f
from firn_projection import *
def measure():
    shots=json.loads((B/'wood-contact.json').read_text())
    import firn_replay as runner
    from compile13 import S
    base=D.parent/'R08_14_Contour'/S.relative_to(D)
    saved={}
    def sample(field,faces,view):
        if view!='outside':return
        for key,(a,b,c,d) in SAMPLES.items():
            solid=np.concatenate([project(v,t,key,False) for v,t in supports()])
            snow=project(field,faces,key,True)
            roi='quick/jx-'+('zlook' if key in ['inside','outside'] else 'liveprobe')+'-edge-'+phase+'-'+key
            pair=shots[roi]
            profile=[visible(snow,solid,x,c,d) for x in range(a,b)]
            y=np.array([v[0] for v in profile])
            if (y>=d).any():
                print(roi,'unresolved segments',int((y>=d).sum()),flush=True)
                continue
            def values(y):
                t=np.r_[0,np.cumsum(np.hypot(np.diff(y),1.))]
                path=np.arange(0,t[-1])
                p=np.array([np.interp(path,t,r) for r in (np.arange(a,b),y)])
                result=[]
                for width in (1.,2.,4.):
                    sx,sy=gaussian_filter1d(p,width,axis=1)
                    turn=abs(np.diff(np.unwrap(np.arctan2(np.diff(sy),np.diff(sx)))[2:-2]))*180./np.pi
                    result.append([round(float(turn.max()),4),int(round(sx[turn.argmax()+3])),round(float(np.mean(turn**2)**.5),4)])
                return result
            if not active:
                saved[roi]=dict(geometricBefore=values(y),maeBefore=float(abs(y-np.asarray(pair[0]['profile'])).mean()))
                continue
            residual=abs(y-np.asarray(pair[1]['profile']))
            row=dict(before=values(pair[0]['profile']),after=values(pair[1]['profile']),geometric=values(y),mae=float(residual.mean()),p95=float(np.percentile(residual,95)))
            print(roi,*[k[0] for k in (row['before'],row['after'],row['geometric'])],'mae',round(row['mae'],4),flush=True)
            saved[roi].update(row)
    f.envelope=sample
    try:
        for active in (False,True):
            runner.read=read if active else lambda name:read(name,base)
            for phase in ('first','deep'):f.evaluate(phase=phase)
    finally:runner.read=read
    assert len(saved)==8 and all('mae' in x for x in saved.values())
    (B/'sweep-check.json').write_text(json.dumps(saved,indent=2))
if __name__=='__main__':measure()