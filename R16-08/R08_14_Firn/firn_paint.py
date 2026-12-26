"""Quantify the two competing paint populations at the surveyed coplanar caps."""
from pathlib import Path
import numpy as np,json
from PIL import Image
D=Path(__file__).resolve().parent
def check(file):
    with Image.open(file) as frame:
        assert frame.size==(2560,1105)
        rgb=np.array(frame.convert('RGB').crop((820,334,836,344)),dtype=np.int16)
    gap=rgb[:,:,0]-rgb[:,:,1]
    red=gap>28
    changes=np.sum(red[:,1:]!=red[:,:-1])+np.sum(red[1:]!=red[:-1])
    return dict(pixels=int(red.size),red=int(red.sum()),switches=int(changes),
                minRedGreen=int(gap.min()),maxRedGreen=int(gap.max()))
report={}
for p in ('first','deep'):
    previous=D/('bench/temp/before-end-'+p+'.png')
    present=D/('quick/jx-zlook-edge-'+p+'-inside.png')
    out=dict(previous=check(previous),current=check(present))
    print(p,out,flush=True)
    report[p]=out
(D/'bench/timber-paint.json').write_text(json.dumps(report,indent=2))
