"""Compare every native frame from the two fixed-stock draws.
Do not infer missing faces from a rectangular bounding box alone."""
from firn_paired import D,crop,Image,ImageDraw,np,label,find_objects
import json
def rail(root,phase,live=False):
    g=crop(root,('' if live else 'jx-apron-steps-')+phase+'-steps')
    mask=Image.new('1',(2560,1105))
    # Also include the thin dark drain along the inclined stone rail.
    ImageDraw.Draw(mask).polygon([(1820,136),(1997,86),(2117,212),(2395,505),(2465,597),(2058,740),(1820,671)],1)
    ink=np.asarray(mask)&(g<150)
    labels,_=label(ink,np.ones((3,3)))
    return dict(below150=int(ink.sum()),components=int(labels.max()),largest=int(np.max(np.bincount(labels.ravel())[1:],initial=0)))
def main():
    report={}
    for name,bbox,limits in json.loads((D/'bench/packed-pixel.json').read_text()):
        x,y=[np.array(Image.open(d/name).convert('RGB'),dtype=np.int16) for d in (D/'quick',D/'bench/focus-stage')]
        assert x.shape==y.shape==(1105,2560,3)
        delta=np.abs(x-y)
        assert np.array_equal(delta.max(axis=(0,1)),np.array(limits)[:,1])
        a=delta.max(axis=2)
        cc,_=label(a>=16,np.ones((3,3)))
        n=int(np.max(np.bincount(cc.ravel())[1:],initial=0))
        report[name]=dict(maximum=int(a.max()),mae=float(delta.mean()),count=int((a>0).sum()),large=int((a>=16).sum()),largest=n)
        if n>0:print(name,report[name])
    assert len(report)==27
    strip={phase:[rail(d,phase) for d in (D/'bench/compare',D/'quick')] for phase in ('first','steady','deep','settled')}
    print('wide',strip)
    live={}
    if (D/'bench/timber-live.json').exists():
        from contour_edge import SAMPLES
        from firn_paired import curve
        for p in ('first','steady','deep','settled'):
            live[p+'-steps']=[rail(D/x,p,True) for x in ('firCandidate','firCoupled')]
            if p in ('first','deep'):
                for view in ('edge','drip'):
                    live[p+'-'+view]=[curve(D/x,p,view,SAMPLES[view],True) for x in ('firCandidate','firCoupled')]
        print('live',live)
    (D/'bench/pixel-scan.json').write_text(json.dumps(dict(pairs=report,rail=strip,live=live),indent=2))
if __name__=='__main__':main()