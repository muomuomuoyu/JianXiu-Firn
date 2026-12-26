"""Compare SMAA and a matched native temporal probe. Does not select a production camera mode."""
from contour_edge import *
from compile13 import compile_shader,read as source
import re
def main():
    raw=source('FacadeFilm.compute')
    kernels=re.findall('^#pragma kernel (\\w+)',raw,re.M)
    assert len(kernels)==7
    for name in kernels:
        assert len(compile_shader(re.sub(r'^#pragma kernel .*','',raw,flags=re.M),name,'FacadeFilm.compute'))>100
    print('DX11 facade',len(kernels))
    result={}
    for phase in ('first','deep'):
      for view in ('outside','inside','edge'):
       key='quick/jx-'+('liveprobe' if view=='edge' else 'zlook')+'-edge-'+phase+'-'+view
       out=[]
       for path in [key,'quick/jx-yieldCheck-edge-'+phase+'-'+view]:
        g=read(path)
        what=key.split('-')[-1]
        xa,xb,ya,yb=SAMPLES[what]
        v=g[ya:yb,xa:xb]
        row=(v>128).argmax(0)
        if not (row>0).all():
            print('pose crosses mask',key,xa+np.where(row==0)[0][[0,-1]])
            raise RuntimeError(key)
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
        # Check detail away from wood/snow silhouette. Avoid accepting
        # a camera mode just for blurring a geometric defect.
        roi=g[yb+5:yb+59,xa:xb]
        out.append(dict(peak=float(turn.max()),rms=float((turn**2).mean()**.5),detail=float(np.mean(abs(np.diff(roi,axis=1)))),profile=(y+ya).tolist()))
       print(phase,view,[[round(m[k],4) for k in ('peak','rms','detail')] for m in out],flush=True)
       result[key]=out
    (D/'bench/edge-aa.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':main()