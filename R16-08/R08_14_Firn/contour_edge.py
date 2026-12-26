"""Inspect the near contact across four actual camera poses in native pixels."""
from jx_pixels import D,np,json,read
from scipy.ndimage import gaussian_filter1d
OLD='../R08_14_Contour'
SAMPLES={'edge':(703,764,301,407),'drip':(519,592,221,336),'outside':(655,744,309,400),'inside':(745,822,241,506)}
def measure(key):
    out=[]
    for base in (OLD,'.'):
        import re
        path=re.sub('jx-chord[0-9]+','jx-zlook' if key.endswith('outside') else 'jx-liveprobe',key) if base==OLD else key
        g=read(base+'/'+path)
        what=key.split('-')[-1]
        xa,xb,ya,yb=SAMPLES[what]
        v=g[ya:yb,xa:xb]
        row=(v>128).argmax(0)
        if not (row>0).all():
            print('pose crosses mask',key,xa+np.where(row==0)[0][[0,-1]])
            return
        i=np.arange(xb-xa)
        y=row-1+(128-v[row-1,i])/(v[row,i]-v[row-1,i])
        # Trace by arc length. A vertical piece of the outline must not
        # accrue extra curvature simply because it is steep in image space.
        length=np.r_[0,np.cumsum(np.hypot(np.diff(y),1.))]
        t=np.arange(0,length[-1])
        pts=np.array([np.interp(t,length,a) for a in (i,y)])
        q=gaussian_filter1d(pts,1,axis=1)
        turn=np.arctan2(*np.diff(q,axis=1)[::-1])
        turn=abs(np.diff(turn[2:-2]))*180/np.pi
        out.append(dict(curvaturePeak=float(turn.max()),curvatureRms=float(np.mean(turn**2)**.5),profile=(y+ya).tolist()))
    print(key,'max,rms',[[round(r['curvaturePeak'],3),round(r['curvatureRms'],3)] for r in out],'dy',round(np.abs(np.subtract(*[r['profile'] for r in out])).max(),3))
    return out
def main():
    report={}
    for phase in ('first','deep'):
        for what in SAMPLES:
            local='quick/jx-'+('liveprobe' if what in ('edge','drip') else 'zlook')+'-edge-'+phase+'-'+what
            for key in (local,'firLive/'+phase+'-'+what):
                if all((D/f/(key+'.png')).exists() for f in (OLD,'.')):report[key]=measure(key)
    (D/'bench/wood-contact.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()