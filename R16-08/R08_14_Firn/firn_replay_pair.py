"""Isolate storage from rendering: both inputs use this build, frozen lights and cameras."""
from firn_trace_edge import D, SAMPLES, crop, trace, np, json
def audit():
    out={}
    for phase in ('first','deep'):
        for view,(x,X,y,Y) in SAMPLES.items():
            src=['jx-'+k+'-edge-'+phase+'-'+view for k in ('firCandidate','firCoupled')]
            g=[crop(D/'quick',v)[y:Y,x:X] for v in src]
            rows=[]
            for sigma in (1,2,4):
                a,b=[trace(v,128,sigma) for v in g]
                d=abs(a[0]-b[0])
                rows.append(dict(sigma=sigma,old=a[1]['angle'],new=b[1]['angle'],maxOffsetPx=float(d.max()),meanOffsetPx=float(d.mean())))
            out[phase+'-'+view]=rows
            print(phase,view,rows[0],flush=True)
    (D/'bench/weather-pair.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':audit()