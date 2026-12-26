"""Quantify the spurious snow on sheltered timber, using native Unity captures."""
import json,re,hashlib
from PIL import Image
import numpy as np
from pathlib import Path
D=Path(__file__).resolve().parent
B=D/'bench'
def read(tag,phase,view,box):
    fname=phase+'-'+view+'.png'
    src=D/tag/fname
    rep=json.loads((B/(tag+'-review.json')).read_text())
    assert hashlib.sha256(src.read_bytes()).hexdigest()==rep['files'][fname]
    with Image.open(src) as frame:
        assert frame.size==(2560,1105)
        return np.asarray(frame.convert('RGB').crop(box),dtype=np.int16)
def main():
    report={}
    for tag in ('firLive','replayB'):
        log=(D/(tag+'.log')).read_text(encoding='utf8',errors='replace')
        assert 'JX_LIVE_ACCEPTED' in log
        slots=re.findall(r'^SNOW_NEEDLE_SLOT index=(\d+) bytes=(\d+)',log,re.M)
        assert slots
        facade=re.search(r'^SNOW_FACADE_STREAM vertices=(\d+) stride=40 avoided=(\d+)',log,re.M)
        if tag=='replayB':assert facade and int(facade[1])*16==int(facade[2])
        rows={}
        for phase in ('dry','first','steady','squall','easing','deep','continued','settled'):
            # No tile or eaves mask, fixed rectangles on sheltered timber and stone.
            entry={}
            for key,view,box in [('beam','drip',(1560,981,2320,1051)),('wall','corner',(1950,44,2400,244))]:
                pix=read(tag,phase,view,box)
                cold=(pix[:,:,2]>pix[:,:,0]+4)&(pix[:,:,2]>92)
                entry[key]=dict(coolPct=float(cold.mean()*100),red=float(np.median(pix[:,:,0]-pix[:,:,2])),
                                lumaMedian=float(np.median(pix[:,:,1])))
            rows[phase]=entry
        report[tag]=dict(slots=len(slots),bytes=sum(int(amount) for _,amount in slots),
                         removed=int(facade[2]) if facade else 0,phases=rows)
        print(tag,'slots',len(slots),'beam cool pixels %',[round(v['beam']['coolPct'],3) for v in rows.values()])
    (B/'facade-test.json').write_text(json.dumps(report,indent=2))
    old,new=[report[name]['phases'] for name in ('firLive','replayB')]
    assert old['dry']['beam']['coolPct']>20.
    assert new['dry']['beam']['coolPct']<.1
    assert new['deep']['beam']['coolPct']<old['deep']['beam']['coolPct']*.33
if __name__=='__main__':main()
