"""Measure the return right beside the fascia end as well as the separate outer roll."""
from pathlib import Path
import numpy as np,json
from PIL import Image
D=Path(__file__).resolve().parent
def read(directory,phase):
    raw=np.array(Image.open(directory/('jx-zlook-edge-'+phase+'-outside.png')).convert('RGB')).astype('f4')
    assert raw.shape==(1105,2560,3)
    pix=raw[288:420,626:681]
    mask=np.minimum(pix.min(axis=2)-124.,30.-pix[:,:,0]+pix[:,:,2])
    assert (mask.max(axis=0)>0).all() and (mask[0]<0).all()
    y=(mask>0).argmax(axis=0)
    x=np.arange(len(y))
    f=mask[y,x];b=mask[y-1,x]
    t=y+288.-f/(f-b)
    top=t[15:26].argmin()+15
    trough=t[top:38].argmax()+top
    return dict(apex=[int(top+626),round(float(t[top]),3)],returnPoint=[int(trough+626),round(float(t[trough]),3)],
                depthPx=round(float(t[trough]-t[top]),3),profile=np.round(t,4).tolist())
rep={}
for p in ('first','deep'):
    rep[p]={k:read(D/d,p) for k,d in [('old','bench/passBase'),('new','quick')]}
    print(p,[(x['apex'],x['returnPoint'],x['depthPx']) for x in rep[p].values()])
(D/'bench/timber-apex.json').write_text(json.dumps(rep,indent=2))
