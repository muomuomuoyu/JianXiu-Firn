"""Only untouched native frames. Isolate stair exposure from dark rail, stone lion, apron and walls."""
from pathlib import Path
import numpy as np,json
from PIL import Image,ImageDraw
from scipy.ndimage import label,find_objects,gaussian_filter1d
D=Path(__file__).resolve().parent
def crop(root,filename):
    with Image.open(root/(filename+'.png')) as im:
        assert im.size==(2560,1105)
        return np.asarray(im.convert('RGB'))[:,:,1].astype(float)
def rail(root,phase,view):
    y=crop(root,'jx-apron-steps-'+phase+'-'+view)
    # The upper and lower boundaries follow the visible first and
    # last step. Fixed coordinates across the pair, no retargeting.
    coords=[(1640,218),(1950,124),(2094,253),(2355,535),(1830,693),(1610,647)] if view=='steps' else [(960,170),(1740,268),(1545,696),(976,578)]
    poly=Image.new('1',(2560,1105))
    ImageDraw.Draw(poly).polygon(coords,1)
    mask=np.asarray(poly)
    dark=mask&(y<150.)
    lab,num=label(dark,np.ones((3,3)))
    comp=find_objects(lab)
    return dict(pixels=int(mask.sum()),below150=int(dark.sum()),largestWidth=max([s.stop-s.start for _,s in comp]+[0]),below125=int((mask&(y<125.)).sum()))
def curve(root,phase,view,rect,live=False):
    fn='jx-'+('liveprobe' if view in ('edge','drip') else 'zlook')+'-edge-'+phase+'-'+view
    if live:fn=phase+'-'+view
    x,X,y,Y=rect
    g=crop(root,fn)[y:Y,x:X]
    row=(g>128).argmax(0)
    assert np.min(row)>0
    i=np.arange(X-x)
    yy=row-1+(128-g[row-1,i])/(g[row,i]-g[row-1,i])
    l=np.r_[0,np.cumsum(np.hypot(np.diff(yy),1.))]
    t=np.arange(0,l[-1])
    q=gaussian_filter1d(np.array([np.interp(t,l,a) for a in (i,yy)]),1,axis=1)
    turn=abs(np.diff(np.arctan2(*np.diff(q,axis=1)[::-1])[2:-2]))*180/np.pi
    return dict(maximum=round(float(turn.max()),3),rms=round(float(np.mean(turn**2)**.5),3))
def measure():
    roots=[D/'bench/passBase',D/'quick']
    report={}
    for phase in ('first','steady','deep','settled'):
        for view in ('steps','toe'):
            r=[rail(p,phase,view) for p in roots]
            report[phase+'-'+view]=r
            print(phase,view,[(j['below150'],j['largestWidth']) for j in r])
    from contour_edge import SAMPLES
    for phase in ('first','deep'):
        for view,rect in SAMPLES.items():
            r=[curve(p,phase,view,rect) for p in roots]
            report[phase+'-'+view]=r
            print(phase,view,[j['maximum'] for j in r])
    (D/'bench/firn-pair.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':measure()
