"""Motion audit outside the branch used for look development.
Use one common mask for both renders, so darker needles cannot win simply
by passing a luma threshold at more pixels. Coordinates are native PNGs.
"""
from joint_motion import *
import re
def compare(mode='current'):
    assert mode in ('current','arc4Short','arc4Base','arc4Long','arc4Strong','arc4Ring')
    logs=['bench/crestBase/prior-core.log','core.log']
    modes=('current',mode)
    steps=[float(re.search('JOINT_MOTION '+mode+r' step=([\d.,]+)',(D/file).read_text('utf8',errors='replace'))[1].replace(',','.')) for mode,file in zip(modes,logs)]
    assert steps[0]==steps[1]
    angle=np.deg2rad(steps[0]);focal=.71/np.tan(angle)
    patches=dict(central=(1286,440,478,286),left=(502,240,599,380),upper=(1090,50,646,298),tips=(1712,742,265,154))
    from scipy.ndimage import map_coordinates
    def load(t):
        return [read(f'bench/crestBase/current-{t}'),read(f'bench/motion/{mode}-{t}')]
    out={key:{'return':[],'motion':[]} for key in patches}
    last=None
    for i in [*range(0,12,2),*range(14,26,2)]:
        frames=load(i)
        other=load(24-i) if i<12 else None
        for key,(x0,y0,w,h) in patches.items():
            y,x=np.mgrid[y0:y0+h,x0:x0+w]
            if other:
                captured=[f[y,x] for f in frames+other]
                mask=np.minimum.reduce(captured)<140
                out[key]['return'].append([float(abs(captured[m]-captured[m+2])[mask].mean()) for m in (0,1)])
            if i not in (0,14):
                a=2*angle*(1 if i<12 else -1)
                u=(x+.5-1280)/focal;v=(y+.5-552.5)/focal
                depth=np.cos(a)+u*np.sin(a)
                px=1279.5+focal*(u*np.cos(a)-np.sin(a))/depth
                py=552.+focal*v/depth
                samples=[map_coordinates(f,[py,px],order=1) for f in frames]+[f[y,x] for f in last]
                mask=np.minimum.reduce(samples)<140
                out[key]['motion'].append([float(abs(samples[m]-samples[m+2])[mask].mean()) for m in (0,1)])
        last=frames
    for k in out:
        for field in out[k]:out[k][field]=np.mean(out[k][field],axis=0).tolist()
        print(k,out[k])
    if mode=='current':(D/'bench/crest-tip.json').write_text(json.dumps(out,indent=2))
    return out
if __name__=='__main__':
    data={mode:compare(mode) for mode in ('arc4Short','arc4Base','arc4Long','arc4Strong','arc4Ring')}
    (D/'bench/crest-scan.json').write_text(json.dumps(data,indent=2))