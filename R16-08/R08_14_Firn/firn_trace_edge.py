"""Use the same detector on the same poses. Quantify image sampling
uncertainty without moving the original threshold or hiding its peak."""
from contour_edge import SAMPLES,gaussian_filter1d
from firn_paired import D,np,crop,json
def trace(g,level,blur):
    i=np.arange(g.shape[1])
    row=(g>level).argmax(0)
    if not (row>0).all():return None
    y=row-1+(level-g[row-1,i])/(g[row,i]-g[row-1,i])
    l=np.r_[0,np.cumsum(np.hypot(np.diff(y),1.))]
    t=np.arange(0,l[-1])
    q=gaussian_filter1d(np.array([np.interp(t,l,a) for a in (i,y)]),blur,axis=1)
    turn=abs(np.diff(np.arctan2(*np.diff(q,axis=1)[::-1])[2:-2]))*180/np.pi
    return y,dict(angle=round(float(turn.max()),4),at=round(float(q[0,turn.argmax()+3]),2))
def test():
    results={}
    for phase in ('first','deep'):
        for view in ('edge','drip'):
            x,X,y,Y=SAMPLES[view]
            groups=[('fixed',[(D/m,'jx-liveprobe-edge-'+phase+'-'+view) for m in ['bench/passBase','quick']])]
            if (D/'bench/timber-splice.json').is_file():
                groups.append(('weather',[(D/m,phase+'-'+view) for m in ['firCoupled','firSplice']]))
            for label,paths in groups:
                key=phase+'-'+view+'-'+label
                g=[crop(d,v)[y:Y,x:X] for d,v in paths]
                out=[]
                for level in [128,110,140]:
                    for sigma in [1,2,4]:
                        a,b=[trace(z,level,sigma) for z in g]
                        if a is None or b is None:continue
                        diff=abs(a[0]-b[0])
                        out.append(dict(threshold=level,sigma=sigma,peakShift=round(float(diff.max()),4),
                            meanShift=round(float(diff.mean()),4),changed=int((diff>.01).sum()),old=a[1],new=b[1]))
                results[key]=out
                print(key,out[0],flush=True)
    (D/'bench/edge-scale.json').write_text(json.dumps(results,indent=2))
if __name__=='__main__':test()