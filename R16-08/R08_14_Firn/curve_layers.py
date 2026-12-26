from firn_timber_bake import F,bed
import numpy as np,struct,json
D=F
def ids():
    with (D/'Lab/Assets/StreamingAssets/Flow14.bytes').open('rb') as f:
        assert f.read(8)==b'JXFLOW01'
        f.seek(40);n,g,m=struct.unpack('<III',f.read(12))
        f.seek(4*g,1)
        links=np.fromfile(f,'<u4').reshape(-1,4)
        assert n==7746300 and len(links)==m
        p=links[:,:2].ravel()
        u,j=np.unique(p,return_index=True)
        return u[np.argsort(j)]
if __name__=='__main__':
    ix=ids()
    b=bed()
    print(ix.size)
    cap=b[ix,3].copy();assert np.isfinite(cap).all()
    print('cap',np.quantile(cap,[0,.02,.1,.25,.5,.75,.9,1]),(cap<0.061).sum())
    levels=np.clip(np.ceil((cap-.0013)/.06016),1,4)
    print('static',np.bincount(levels.astype('i4')),float((4-levels).sum()*80/1048576))
    summary={}
    for phase in 'dry first steady squall easing deep continued settled'.split():
        d=np.memmap(D/'firCrest'/phase/'current.bin','f4','r').reshape(-1,2)[ix,0]
        hist=np.memmap(D/'firCrest'/phase/'ageClasses.bin','f2','r').reshape(-1,2)[ix].astype('f4')
        settled=np.minimum(d,hist[:,0]);dense=np.minimum(settled,hist[:,1]);mobile=d-.0013-.12*settled-.62*dense
        real=np.clip(np.ceil(mobile/.06016),0,4)
        real[mobile<.0004]=0
        summary[phase]=dict(distribution=np.bincount(real.astype('i4'),minlength=5).tolist(),extra=int(np.maximum(0,real-1).sum()),maxStock=float(d.max()),overCap=int((d>cap+.0001).sum()))
        print(phase,summary[phase])
    (D/'bench/curve-layers.json').write_text(json.dumps(summary,indent=2))
