"""Offline DX compiler, all dynamic canopy quad indices, all fixed sprays. No Unity or GPU."""
import json,re,sys
from pathlib import Path
import numpy as np
dest=Path(__file__).resolve().parent
firn=dest
sys.path.insert(0,str(firn))
from compile13 import compile_shader
shader=(dest/'Lab/Assets/JianXiuSnow/Resources/ContinuousSnow/CanopySnow.compute').read_text('utf-8')
code='#pragma kernel VisibleCrowns\n'+shader[shader.index('float4 Planes'):shader.index('// One thread owns a tuft.')]
length=len(compile_shader(code.replace('#pragma kernel VisibleCrowns\n',''),'VisibleCrowns','CanopySnow.compute'))
assert length>300
trees,pads,chunk,shoots=527,165,11,1320
a=np.array([[0,1],[3,4]],dtype=np.uint32).reshape(-1)
stride=np.tile(a,4)+np.repeat(np.arange(4,dtype=np.uint32)*9,4)
max_i=total=draws=0
for origin in range(0,trees,chunk):
    first=origin*pads
    end=min(trees,origin+chunk)*pads
    draw_source=np.arange(first,end,dtype=np.uint32)
    base=origin*pads*36
    v=draw_source*36
    k=((draw_source//165%chunk)*165+draw_source%165)*36
    assert np.array_equal(v,base+k)
    j=k[:,None]+stride
    max_i=max(max_i,int(j.max())+4)
    packed=np.stack([j|((j+3)<<16),(j+1)*65537,(j+3)|((j+4)<<16)],axis=-1)
    old=(v[:,None]+stride)[:,:,None]+[0,3,1,1,3,4]
    assert np.array_equal(packed.view('<u2').astype('u4')+base,old)
    for mode in (1,2,3,4):
        cut=np.full(16,mode in [2,4])
        if mode==3:cut[4:12]=True
        encoded=packed.copy();encoded[:,cut]=0
        restored=encoded.view('<u2').astype('u4')+base
        assert np.array_equal(restored[:,~cut],old[:,~cut])
        assert (np.diff(restored[:,cut],axis=2)==0).all()
        total+=int(restored.size)
    draws+=1
assert draws==48 and max_i<65535 and total==4*trees*pads*96
axes=[]
for first,w in ((0,3),(9,3),(18,5)):
    for z in range(w-1):
        for x in range(w-1):
            t=first+w*z+x
            axes+=[t,t+w,t+1,t+1,t+w,t+w+1]
assert len(axes)==144 and max(axes)==42
fixed=np.arange(1320)[:,None]*43+axes
assert fixed.max()<65535
for i in range(12):
    recovered=fixed.astype('u2').astype('i4')+i*1320*43
    assert np.array_equal(recovered,(np.arange(1320)[:,None]+i*1320)*43+axes)
out=dict(dynamicCorners=total,staticCorners=1320*12*144,largestLocalIndex=max_i,bytecode=length,reportedSavings=trees*pads*96*2+1320*12*144*2,temporarySavings=1320*12*144*4-1320*144*2)
print(out)
(dest/'bench/canopy14-indices.json').write_text(json.dumps(out,indent=2))
