"""Paired projected silhouettes on the exact Flow stock used for fixed native shots.
The roof code delta is the conservative tangent pass. Keep the same crest, shadow
independent occluders, views and fitted corner topology on the two paths.
"""
from firn_splice_mesh import *
def fixed(phase,mode):
    root=D/('bench/passBase' if mode=='previous' else 'quick')
    def disable(source):
        key='if(!first && kind(k)==1u && kind(j)==1u && adjacent(j)[side^1u]==k)'
        assert source.count(key)==1
        return source.replace(key,'if(false)')
    def measure(field,faces,n,m):
        faces=patched(faces,n,m)
        rows={}
        for view in ('edge','drip','outside','inside'):
            x,X,y,Y=SAMPLES[view]
            prefix='jx-liveprobe-' if view in ('edge','drip') else 'jx-zlook-'
            image=crop(root,prefix+'edge-'+phase+'-'+view)
            ref=trace(image[y:Y,x:X],128,1)[0]+y
            row=envelope(field,faces,view,ref.tolist())
            assert min(row['ids'])>=0
            rows[view]=row
        return rows
    return evaluate(disable if mode=='previous' else None,phase=phase,stock=flow,compare=measure)
if __name__=='__main__':
    for _ in range(90):
        if free_mb()>3680:break
        time.sleep(2)
    if free_mb()<=3500:raise RuntimeError('Insufficient memory for the fixed projection')
    data={}
    for phase in ('first','deep'):
        for mode in ('previous','current'):
            print(mode,phase,flush=True)
            data[mode+'-'+phase]=fixed(phase,mode)
    (B/'fixed-projection.json').write_text(json.dumps(data,indent=2))
