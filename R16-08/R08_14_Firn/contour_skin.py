"""Run both versions of the actual Skin Form and Shade kernels on the same D3D11 device."""
from relay_gpu import run,read,D
from compile13 import S
import json,re,numpy as np
rng=np.random.default_rng(12659)
shape=(8,32)
stock=rng.uniform(0.,.21,(*shape,4)).astype('f4')
stock[:,:,3]=rng.uniform(.1,.98,shape)
sites=np.zeros_like(stock)
sites[:,16:,0]=.08
def test(path,kind,words):
    src=read("Skin.compute",path)
    src=re.sub(r'^#pragma kernel .*','',src,flags=re.M)
    # Bind the original shader globals as constants, omitting unused Bake.
    for declaration,value in (
        ('int2 Count, Samples;','static const int2 Count=int2(32,8), Samples=int2(32,8);'),
        ('float2 Size, SeatInset;','static const float2 Size=float2(.87,.41), SeatInset=.002;'),
        ('float Height, Blend, Seed, Wind, Packing;','static const float Height=.14, Blend=.63, Seed=.351, Wind=.421, Packing=0;'),
        ('int Kind, ShaftContactEnabled;',f'static const int Kind={kind}, ShaftContactEnabled=0;'),
        ('RWByteAddressBuffer Vertex;','RWByteAddressBuffer Vertex:register(u0);'),
        ('RWStructuredBuffer<float4> Sites;','RWStructuredBuffer<float4> Sites:register(u1);'),
        ('StructuredBuffer<float4> Stocks;','StructuredBuffer<float4> Stocks:register(t0);')):
        assert src.count(declaration)==1,declaration
        src=src.replace(declaration,value)
    data=np.full((256,words),np.nan,dtype='f4')
    data=run(src,'Form',[(stock,16)],[(data,0),(sites,16)],4)[0]
    data=run(src,'Shade',[],[(data,0)],4)[0]
    assert np.isfinite(data).all()
    assert abs(np.linalg.norm(data[:,3:6],axis=1)-1.).max()<.001
    if words==10:np.testing.assert_allclose(data[:,words-2],.421,rtol=1.e-6)
    return data
results=[]
for kind in range(4):
    a=test(D.parent/'R08_14_Contour'/S.relative_to(D),kind,10)
    encoded=test(S,kind,8)
    b=np.column_stack([encoded[:,:6],np.zeros(256,'f4'),encoded[:,6],np.full(256,.421,'f4'),encoded[:,7]])
    comparable=a
    delta=abs(comparable-b)
    assert np.array_equal(comparable.view('u4'),b.view('u4')),(kind,delta.max())
    results.append(dict(kind=kind,vertices=len(a),values=b.size,delta=float(delta.max())))
print('D3D11 verified',results)
(D/'bench/skin.json').write_text(json.dumps(results,indent=2))