"""Compare projected DX11 triangles and their image silhouettes, with seam edits."""
from firn_projection import *
from firn_trace_edge import crop,trace
def patched(faces,n,m):
    src=flight.parent/'WetCorners14.bytes'
    with src.open('rb') as f,cells.open('rb') as c:
        assert f.read(8)==b'JXSEAM01' and f.read(32)==c.read(48)[16:]
        while True:
            l,ns,ms,t,count=struct.unpack('<5I',f.read(20))
            data=np.fromfile(f,'<u4',count*3).reshape(-1,3)
            if l==2:break
        assert (n,m,len(faces))==(ns,ms,t)
        ix,a,b=data.T
        assert np.array_equal(faces.ravel()[ix],a)
        out=faces.copy()
        out.ravel()[ix]=b
        return out
def one(slot,phase):
    def measure(field,faces,n,m):
        faces=patched(faces,n,m)
        results={}
        for view in ('edge','drip','outside'):
            x,X,y,Y=SAMPLES[view]
            rgb=crop(D/'quick','jx-'+slot+'-edge-'+phase+'-'+view)
            ref=trace(rgb[y:Y,x:X],128,1)[0]+y
            row=envelope(field,faces,view,ref.tolist())
            assert min(row['ids'])>=0
            results[view]=row
        return results
    return evaluate(phase=phase,stock=D/slot,compare=measure)
if __name__=='__main__':
    data={}
    for phase in ('first','deep'):
        for slot in ('firCandidate','firCoupled'):
            print(slot,phase,flush=True)
            data[slot+'-'+phase]=one(slot,phase)
            (B/'projected-contacts.json').write_text(json.dumps(data,indent=2))