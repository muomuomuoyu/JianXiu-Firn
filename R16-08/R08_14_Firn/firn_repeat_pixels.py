"""Quantify uncertainty from repeat capture. No changes to the chosen main run."""
from firn_trace_edge import D,trace,crop,SAMPLES,json,np
from firn_pixels import rail
from PIL import Image
def main():
    dirs=[D/'firCandidate',D/'firCoupled',D/'firMeter']
    out={}
    for phase in ('first','deep'):
        for view in ('edge','drip'):
            x,X,y,Y=SAMPLES[view]
            key=phase+'-'+view
            q=[trace(crop(d,key)[y:Y,x:X],128,1) for d in dirs]
            out[key]=dict(angles=[i[1]['angle'] for i in q],repeatMaxPx=float(abs(q[1][0]-q[2][0]).max()),repeatAvgPx=float(abs(q[1][0]-q[2][0]).mean()))
    out['steady-steps']=[rail(d,'steady',True) for d in dirs]
    print(out,flush=True)
    deltas={}
    for f in sorted(dirs[1].rglob('*.png')):
        key=f.relative_to(dirs[1])
        a,b=[np.array(Image.open(d/key).convert('RGB'),dtype=np.int16) for d in dirs[1:]]
        assert a.shape==b.shape==(1105,2560,3)
        delta=np.abs(a-b)
        deltas[key.as_posix()]=[round(float(delta.mean()),6),int(delta.max())]
    assert len(deltas)==84
    print('median / maximum MAE',np.percentile([x[0] for x in deltas.values()],[50,100]),flush=True)
    out['maeAndPeak']=deltas
    (D/'bench/replicate-pixels.json').write_text(json.dumps(out,indent=2))
if __name__=='__main__':main()