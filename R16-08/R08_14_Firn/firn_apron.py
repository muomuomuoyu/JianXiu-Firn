"""Use the published DX11 column kernel on the same step, landing, dry and obstructed controls."""
from relay_gpu import run,D,np
from compile13 import S
import json
s=(S/'SnowSolid.compute').read_text('utf-8-sig')
f=s[s.rindex('[numthreads',0,s.index('void ContinueApron14')):s.index('// A buried nosing has a unilateral obstacle')]
cs="""
RWByteAddressBuffer A:register(u0);
RWByteAddressBuffer B:register(u1);
float loadB(uint k){return asfloat(B.Load(k*4));}
StructuredBuffer<float2> Record:register(t0);
static const uint N=8192u;
uint kind(uint k){return k%64u<17u?2u:0u;}
uint4 adjacent(uint k){return uint4(k>=64u?k-64u:k,k+64u<N?k+64u:k,k%64u>0u?k-1u:k,k%64u<63u?k+1u:k);}
float3 anchor(uint k){return float3((k/64u)*.01,Record[k].x,(k%64u)*.01);}
float pitchOf(uint k){return .01;}
float loadA(uint k){return asfloat(A.Load(k*4));}
"""+f
rng=np.random.default_rng(16)
r,q=np.mgrid[:128,:64]
bed=np.float32(.15*(q>=17))
z=.123+.00135*q+.000045*q**2+.004*np.exp(-((q-15)/4)**2)
wet=z-bed+rng.uniform(-.000045,.000045,q.shape)
wet[:8,:]=.0
wet[8:16,:]=.002
wet[16:24,12]=0
wet[24:32,17]=.001
wet[32:40,:]=(.14+.005*q-bed)[32:40,:]
wet=np.float32(np.maximum(0,wet))
rec=np.stack([bed,wet],axis=-1)
h,scratch=run(cs,'ContinueApron14',[(rec,8)],[(wet.copy(),0),(np.zeros_like(wet),0)],64)
assert np.array_equal(h,wet)
h=run(cs,'JoinApron14',[(rec,8)],[(h,0),(scratch,0)],64)[0]
assert np.isfinite(h).all() and np.min(h)>=0
assert np.array_equal(h[:32],wet[:32])
assert np.array_equal(h[:,32:],wet[:,32:])
delta=np.sum(h.astype('f8')-wet,axis=1)
err=float(np.max(abs(delta)/np.maximum(.00001,wet.sum(1))))
def curvature(a):
    s=a[40:,:32]+bed[40:,:32]
    return np.sqrt(np.mean(np.diff(s,n=2,axis=1)**2)).item()
report=dict(relative=err,changed=int((wet!=h).sum()),before=curvature(wet),after=curvature(h),unchangedControls=32)
print(report)
assert err<.001 and report['changed']>0 and report['after']<report['before']
(D/'bench/toe-closed.json').write_text(json.dumps(report,indent=2))
