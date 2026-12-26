"""One-at-a-time sensitivity of the visible edge to source vertex elevation.
This is a derivative test only. No perturbed state enters the renderer."""
from firn_projection import *
import firn_projection as f,contextlib,io
def main():
 j=np.load(B/'temp/join.npz')
 p,t,ids=j['p'],j['tri'],j['ids']
 views=('outside','drip','edge')
 src=json.loads((B/'roof-replay.json').read_text())
 solid={v:np.concatenate([project(q,tr,v,False) for q,tr in supports()]) for v in views}
 f.supports=lambda:[(None,None)]
 f.project=lambda v,t,w,snow:project(v,t,w,snow) if snow else solid[w]
 def score(pt):
    with contextlib.redirect_stdout(io.StringIO()):
        data=[envelope(pt,t,v) for v in views]
    return np.array([[row['peak'],row['rms']] for row in data])
 base=score(p)
 print('base',base,flush=True)
 assert max(abs(base[i,0]-src[k]['peak']) for i,k in enumerate(views))<.04
 near=set()
 for w in views:
    a=src[w];k=a['xy'][0]-SAMPLES[w][0]
    near.update(a['ids'][k-9:k+10])
 rows=[]
 for pt in sorted(near):
    idx=np.searchsorted(ids,pt)
    assert ids[idx]==pt
    both=[pt,p[idx,:3].tolist()]
    for d in [-.0007,.0007]:
        data=p.copy()
        data[idx,1]+=d
        s=score(data)
        both.append(s.tolist())
    print(pt,np.round(p[idx,:3],4),np.round((np.array(both[2:])-base)[:,:,0],2).ravel(),flush=True)
    rows.append(both)
 (B/'sensitivity.json').write_text(json.dumps(dict(base=base.tolist(),vertices=rows),indent=2))
if __name__=='__main__':main()
