"""Cross-run camera census. Report large displacements as inspection hints only.
Maximum delta is the largest absolute RGB channel change, on raw camera bytes.
"""
from pathlib import Path
import numpy as np
from PIL import Image
import json, hashlib
D=Path(__file__).resolve().parent
B=D/'bench'
def check():
    runs=['firCoupled','firSplice']
    states=[json.loads((B/(r+'-review.json')).read_text()) for r in runs]
    for s in states:
        assert s['cameraMatches']==8 and s['phases'][-1]['tick']==473 and not s['searchException']
    a,b=[s['files'] for s in states]
    assert set(a)==set(b) and len(a)==84
    result={}
    for f in a:
        images=[]
        for run,hashes in zip(runs,(a,b)):
            path=D/run/f
            assert hashlib.sha256(path.read_bytes()).hexdigest().lower()==hashes[f].lower()
            with Image.open(path) as im:
                assert im.size==(2560,1105)
                images.append(np.asarray(im.convert('RGB')))
        change=np.abs(np.subtract(*images,dtype=np.int16)).max(axis=2)
        y,x=np.unravel_index(change.argmax(),change.shape)
        result[f]=dict(sameHash=a[f]==b[f],changedPixels=int((change>0).sum()),
            over16=int((change>16).sum()),over64=int((change>64).sum()),
            peak=int(change[y,x]),peakXY=[int(x),int(y)],meanMax=float(change.mean()))
    (B/'splice-cameras.json').write_text(json.dumps(result,indent=2))
    print('verified',len(a),len(b),'identical PNGs',sum(v['sameHash'] for v in result.values()))
    print('review',sorted(result,key=lambda f:-result[f]['over16'])[:6])
if __name__=='__main__':check()