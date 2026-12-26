"""Exercise the actual landing kernel under permuted contact arrival orders."""
import json,re,numpy as np
from compile13 import S,D,read
from relay_gpu import run

def kernel(ordered):
    s=read('SnowMPM.compute')
    state=read('MaterialState14.hlsl')
    body=s[s.index('uint orderedArrivals14'):s.index('// Texture coordinates of the powder')]
    if not ordered:body=body.replace('cur=orderedArrivals14(cur);','')
    state=state[:state.index('void storePoint14')]+state[state.index('void storePoint14'):].split('\n}',1)[0]+'\n}'
    state=state.replace('MaterialPoints;','MaterialPoints:register(u0);').replace('Fragments14;','Fragments14:register(u1);')
    return state+"""
RWStructuredBuffer<float2> LandingStock14:register(u2);
RWStructuredBuffer<uint> LandingAge14:register(u3);
StructuredBuffer<int4> Grid:register(t0);
static const uint PointCount=0, FragmentCount14=COUNT_HERE, TraceLand14=0;
ByteAddressBuffer Bed:register(t1);
RWStructuredBuffer<float4> LandingTrace14:register(u4);
float3 pos(uint key){return float3(0,1.5,0);}
uint bedOffset14(uint i){return i*16u;}
uint bedClearance14(uint i){return Bed.Load(bedOffset14(i)+12u);}
"""+body

def evaluate(seed,ordered):
    sizes=[1,2,3,7,8,15,16,27,64,126,129,257]
    n=sum(sizes)
    g=np.zeros((len(sizes),4),'i4')
    bed=np.zeros((len(sizes),4),'f4')
    p=np.zeros((n,20),'u4')
    p[:,3].view('f4')[:]=np.linspace(.0009,.0063,n,dtype='f4')
    p[:,7].view('f4')[:]=.74
    f=np.zeros((n,12),'u4')
    stock=np.zeros((len(sizes),2),'f4')
    age=np.zeros(len(sizes),'u4')
    stock[:,0]=.012
    rng=np.random.default_rng(seed)
    start=0
    for i,k in enumerate(sizes):
        chain=rng.permutation(np.arange(start,start+k))
        g[i,0]=chain[0]+1
        f[chain,0]=f[chain,3]=i+1
        f[chain[:-1],1]=chain[1:]+1
        bed[i,3]=.012+.00065*k
        start+=k
    code=kernel(ordered).replace('COUNT_HERE',str(n)+'u')
    out=run(code,'Land14',[(g,16),(bed,0)],[(p,80),(f,48),(stock,8),(age,4), (np.zeros((len(age),4),'f4'),16)],(n+127)//128)
    assert np.all(out[1][:,:2]==0)
    stored=out[2][:,0].astype('d')-.012
    remaining=out[0][:,3].view('f4').astype('d')
    returned=out[1][:,9].view('f4').astype('d')
    assert np.allclose(stored,bed[:,3]-.012,rtol=1.e-5,atol=1e-7)
    assert np.allclose(p[:,3].view('f4'),remaining+returned,atol=1e-7)
    assert abs(returned.sum()-stored.sum())<2e-6
    return np.concatenate([a.view('u4').ravel() for a in out])
if __name__=='__main__':
    report={}
    for mode in (False,True):
        variants=[evaluate(s,mode) for s in (31,59,61,97)]
        differences=[int(np.count_nonzero(a!=variants[0])) for a in variants[1:]]
        assert (not any(differences))==mode,differences
        report['stable' if mode else 'control']=differences
    print(report)
    (D/'bench/landing-order.json').write_text(json.dumps(report,indent=2))