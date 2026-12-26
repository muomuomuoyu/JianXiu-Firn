"""Audit the fixed-camera whole-building captures independently of the local replays."""
import firn_paired as paired
from firn_paired import D,np,json,curve
from PIL import Image
from contour_edge import SAMPLES
def check():
    a,b=D/'bench/crestBase',D/'quick'
    files=sorted(f.name for f in b.glob('jx-hall-*.png'))
    assert len(files)==27 and set(files)=={f.name for f in a.glob('jx-hall-*.png')}
    report={}
    for file in files:
        with Image.open(a/file) as i, Image.open(b/file) as j:
            assert i.size==j.size==(2560,1105)
            delta=np.max(np.abs(np.subtract(i.convert('RGB'),j.convert('RGB'),dtype=np.int16)),axis=2)
            report[file]=dict(different=int((delta!=0).sum()),over16=int((delta>16).sum()),peak=int(delta.max()))
    original=paired.crop
    try:
        paired.crop=lambda root,file:original(root,file.replace('jx-liveprobe-edge-','jx-hall-edge-'))
        for phase in ('first','steady','deep'):
            for view in ('edge','drip'):
                key=f'jx-hall-edge-{phase}-{view}.png'
                results=[curve(r,phase,view,SAMPLES[view]) for r in (a,b)]
                report[key]['turn']=results
                print(phase,view,results)
            key=f'jx-hall-steps-{phase}-steps.png'
            strips=[]
            for r in (a,b):
                g=original(r,key[:-4])
                y=np.arange(254,548)
                x=np.rint(.882*y+1897).astype(int)[:,None]+np.arange(-16,17)
                stripe=g[y[:,None],x]
                strips.append([int((stripe<t).sum()) for t in (125.,150.)])
            print(phase,'rail',strips)
            report[key]['rail']=strips
    finally:
        paired.crop=original
    (D/'bench/crest-hall.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':check()
