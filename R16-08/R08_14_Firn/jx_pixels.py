"""Read native Unity pixels, never resample or retouch captures. These ROIs
measure local contrast/shape only; they cannot classify every dark pixel as a bug."""
from pathlib import Path
import numpy as np,json
from PIL import Image
D=Path(__file__).parent
def read(name):
    with Image.open(D/(name+'.png')) as im:
        assert im.size==(2560,1105)
        return np.array(im)[:,:,1].astype(float)
def details(prefix):
    roof=read(prefix+'first-edge')
    corner=read(prefix+'first-corner')
    windows=[(404,495,445,515),(459,494,491,514),(620,443,650,467),(742,359,770,382)]
    under=[int((roof[y:Y,x:X]<62).sum()) for x,y,X,Y in windows]
    # Subpixel crossing on the lit leading arc of the drum.
    curve=corner[570:670,1050:1450]
    j=np.arange(curve.shape[1])
    i=(curve<135).argmax(axis=0)
    assert i.min()>1
    high=curve[i-1,j];low=curve[i,j]
    edge=i-1+(high-135)/(high-low)
    bend=np.abs(np.diff(edge,n=2))
    return dict(hipDark=under,hipDarkSum=sum(under),arcP95=float(np.percentile(bend,95)),arcPeak=float(bend.max()),
        arcOverHalfPixel=int((bend>.5).sum()),greyGreen=[int(roof[y,x]) for x,y in [(1993,470),(2143,469),(2374,469),(2226,476)]])
def slope(file):
    g=read(file)
    inner=g[245:910,620:1710]
    dip=.5*(g[245:910,617:1707]+g[245:910,623:1713])-inner
    return dict(contrastOver15=int((dip>15).sum()),contrastPeak=float(dip.max()))
if __name__=='__main__':
    data={name:details(prefix) for name,prefix in [('before','bench/jx-interim-'),('fixed','quick/jx-hall-'),('live','jxLive/')]}
    data.update(slopePrevious=slope('bench/jx-joined-risers'),slopeLive=slope('jxLive/deep-steps'))
    print(json.dumps(data,ensure_ascii=False))
    (D/'bench/jx-pixels.json').write_text(json.dumps(data,indent=2))
