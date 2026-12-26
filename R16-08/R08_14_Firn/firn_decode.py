"""Exercise the application's shared survey decoding, including the final unpadded node."""
from relay_gpu import run,D,np
from compile13 import S
import json
s=(S/'SnowSolid.compute').read_text('utf-8-sig')
f=s[s.index('StructuredBuffer<uint4> SharedSurvey14;'):s.index('#else',s.index('StructuredBuffer<uint4> SharedSurvey14;'))]
f=f.replace('SharedSurvey14;','SharedSurvey14:register(t0);')
out=[]
for n in [1,2,127,128,129,20167,65537]:
    rng=np.random.default_rng(n)
    data=rng.integers(0,4294967296,(n,13),dtype='u4')
    i=np.arange(n,dtype='u4')
    d=np.minimum(np.stack([i,n-1-i,i,n-1-i],1),rng.integers(0,[2,2,32768,32768],size=(n,4),dtype='u4'))
    data[:,8:12]=i[:,None]+d*np.array([0xffffffff,1,0xffffffff,1],'u4')
    code=d[:,0]|(d[:,1]<<1)|(d[:,2]<<2)|(d[:,3]<<17)
    packed=np.column_stack([data[:,:8],code,data[:,12]])
    for mode,src in enumerate([data,packed]):
        test=f.replace('uint PackedLinks14;',f'static const uint PackedLinks14={mode}u;')+"""
RWByteAddressBuffer result:register(u0);
[numthreads(128,1,1)]
void Check(uint k:SV_DispatchThreadID){
    if(k>=SIZE)return;
    uint a=52*k;
    result.Store3(a,readTriple14(a));
    result.Store(a+12,readWord14(a+12));
    result.Store4(a+16,readQuad14(a+16));
    result.Store4(a+32,readQuad14(a+32));
    result.Store(a+48,readWord14(a+48));
}""".replace('SIZE',str(n)+'u')
        gpu=run(test,'Check',[(np.pad(src.ravel(),(0,-src.size%4)).reshape(-1,4),16)],[(np.zeros_like(data),0)],(n+127)//128)[0]
        np.testing.assert_array_equal(gpu,data)
        out.append(dict(nodes=n,packed=mode,words=int(data.size)))
print('decoded words',sum(p['words'] for p in out))
(D/'bench/packed-links.json').write_text(json.dumps(out,indent=2))
