"""Use the production pair operator on a closed wet roof, dry gaps and level controls."""
from relay_gpu import run,D,read
import json,numpy as np
from compile13 import S
def kernel(path):
    code=read('SnowSolid.compute',path)
    pair=code[code.index('float pocket14(uint k)'):code.index('void SlumpAB(uint k:')].rsplit('[numthreads',1)[0]
    pair=pair.replace('float4 CrestResponse14;','static const float4 CrestResponse14=0;')
    if 'float4 CrestResponse14;' not in code[code.index('float pocket14(uint k)'):code.index('void SlumpAB(uint k:')]:
        pair='static const float4 CrestResponse14=0;\n'+pair
    return """
StructuredBuffer<float2> values:register(t0);
RWStructuredBuffer<float> result:register(u0);
float loadA(uint i){return values[i].y;}
float loadB(uint i){return values[i].y;}
uint kind(uint i){return 1u;}
float3 anchor(uint i){return float3((i%64)*.0075,values[i].x,(i/64)*.0075);}
uint4 adjacent(uint i){
    return uint4(i%64==0?i:i-1,i%64==63?i:i+1,i<64?i:i-64,i>=4032?i:i+64);
}
float pitchOf(uint i){return .0075;}
float rimDistance14(uint i){return min(min(i%64,63-i%64),min(i/64,63-i/64))*.0075;}
"""+pair+"""
[numthreads(128,1,1)]
void Check(uint k:SV_DispatchThreadID){result[k]=slumpTile14(k,true);}
"""
def test(path):
    rng=np.random.default_rng(814)
    z,x=np.mgrid[:64,:64]
    y=.003*x+.001*z + .010*abs(x-31)+.0023*np.sin(z*1.1)
    y+=.025*(z>36)
    # The control surface must be below the existing slip threshold
    # (0.34 +/- 0.28 times pitch), including the open boundary.
    y[:9,:]=.00025*x[:9,:]
    d=rng.uniform(.0014,.021,x.shape)
    d[:9,:]=.013
    d[9,:]=0
    d[24:,32:35]=0
    src=kernel(path)
    state=np.stack([y,d],axis=-1).astype('f4')
    initial=state[:,:,1].copy()
    old=float(initial.sum(dtype='f8'))
    for i in range(12):
        h=run(src,'Check',[(state,8)],[(np.zeros(x.shape,'f4'),4)],32)[0]
        assert np.isfinite(h).all() and h.min()>=0 and not h[d==0].any()
        assert np.array_equal(h[:9,3:-3],initial[:9,3:-3])
        state[:,:,1]=h
    new=float(h.sum(dtype='f8'))
    err=abs(new-old)/old
    assert err<=.001 and np.abs(h-initial).max()>.0001
    return h,dict(finalRelative=err,initial_m3=old*.0075**2,final_m3=new*.0075**2,steps=12,vertices=x.size,dry=int((d==0).sum()))
if __name__=='__main__':
    a,old=test(D.parent/'R08_14_Contour'/S.relative_to(D))
    b,new=test(S)
    changed=int((a!=b).sum())
    # The evolution operator is retained. The change to the survey
    # clearance is applied at publication and must not affect stored flux.
    assert changed==0
    results=dict(Contour=old,Firn=new,changed=changed)
    print(results)
    (D/'bench/flux.json').write_text(json.dumps(results,indent=2))