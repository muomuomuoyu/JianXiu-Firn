"""Test the silhouette in multiple intensity bands and at three physical pixel footprints.
A single threshold can follow an HDRP fringe when the silhouette moves less than one pixel."""
from firn_paired import D,np,crop,json,gaussian_filter1d
from contour_edge import SAMPLES
import sys
def curve(root,phase,view,rect,live=False,level=128,sigma=1):
    fn='jx-'+('liveprobe' if view in ('edge','drip') else 'zlook')+'-edge-'+phase+'-'+view
    if live:fn=phase+'-'+view
    x,X,y,Y=rect
    g=crop(root,fn)[y:Y,x:X]
    row=(g>level).argmax(0)
    assert np.min(row)>0
    i=np.arange(X-x)
    yy=row-1+(level-g[row-1,i])/(g[row,i]-g[row-1,i])
    l=np.r_[0,np.cumsum(np.hypot(np.diff(yy),1.))]
    t=np.arange(0,l[-1])
    q=gaussian_filter1d(np.array([np.interp(t,l,a) for a in (i,yy)]),sigma,axis=1)
    turn=abs(np.diff(np.arctan2(*np.diff(q,axis=1)[::-1])[2:-2]))*180/np.pi
    return dict(x=int(round(q[0,np.argmax(turn)+3]+x)),maximum=round(float(turn.max()),3),rms=round(float(np.mean(turn**2)**.5),3))

def check(live=False):
    roots=[D/'firSplice',D/'firCrest'] if live else [D/'bench/crestBase',D/'quick']
    report={}
    import functools
    global crop
    crop=functools.lru_cache(maxsize=2)(crop)
    for v,rect in SAMPLES.items():
        if live and v not in ('edge','drip'): continue
        row={}
        for sigma in (1,1.5,2):
            both=[]
            for root in roots:
                vals=[curve(root,'first',v,rect,live,t,sigma) for t in (116,122,128,134,140)]
                both.append(dict(peak=float(np.mean([m['maximum'] for m in vals])),rms=float(np.mean([m['rms'] for m in vals])),at128=vals[2]))
            row[sigma]=both
        report[v]=row
        print(v,[b['at128'] for b in row[1]],np.round([[b['peak'] for b in bs] for bs in row.values()],2).tolist())
    (D/'bench'/('crest-live-trace.json' if live else 'crest-trace.json')).write_text(json.dumps(report,indent=2))
if __name__=='__main__':check('--live' in sys.argv)
