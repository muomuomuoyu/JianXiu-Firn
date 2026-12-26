from jx_pixels import D,read,np,json
import sys
def contour(g,lo,hi):
    x=np.arange(lo,hi);a=g[360:548,x]
    i=((a[:-1]>=83)&(a[1:]<83)).argmax(axis=0)
    assert np.all(i>0)
    j=np.arange(len(i))
    return 360+i+(83-a[i,j])/(a[i+1,j]-a[i,j])
def rough(h):
    x=np.arange(-6,7)
    w=np.exp(-x*x/12.5);w/=w.sum()
    return dict(rough=float((h[6:-6]-np.convolve(h,w,'valid')).std()),bend=float(abs(np.diff(h,2)).max()),mean=float(h.mean()))
def rail(g):
    ys=np.arange(227,362);xs=np.arange(2100,2350)
    a=g[ys[:,None],xs]
    dx=(a[:,:-1]-a[:,1:])
    x=np.argmax(dx,axis=1)
    profile=xs[x]+.5;u=profile-np.polyval(np.polyfit(ys,profile,1),ys)
    return dict(residual=float(u.std()),span=float(np.ptp(u)),peak=float(abs(np.diff(profile)).max()))
def summary(base):
    e=read(base+'jx-liveprobe-edge-first-edge')
    trail=contour(e,581,674)
    step=rail(read(base+'jx-flightonly-steps-deep-steps'))
    print(base,np.round(trail,1))
    return dict(tile=rough(trail),ridge=rough(contour(e,590,674)),turn=rough(contour(e,604,651)),hip=rough(contour(e,704,781)),rail=step)
if __name__=='__main__':
    data=[summary(p) for p in ('bench/joint-start/','quick/')]
    print(data)
    (D/'bench/joint-pixels.json').write_text(json.dumps(data,indent=2))
