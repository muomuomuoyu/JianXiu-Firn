"""Check the real DX11 compute entry points without modifying the project."""
from pathlib import Path
import ctypes as C,re,sys
D=Path(__file__).resolve().parent
S=D/'Lab/Assets/JianXiuSnow/Resources/ContinuousSnow'
P=C.c_void_p
U=C.c_uint
I=C.c_int
def call(obj,slot,ret,*args):
    v=C.cast(obj,C.POINTER(C.POINTER(P)))[0]
    func=C.WINFUNCTYPE(ret,P,*[a[0] for a in args])(v[slot])
    return func(obj,*[a[1] for a in args])
def release(blob):
    if blob:call(blob,2,U)
def blobdata(blob):
    text=call(blob,3,P)
    size=call(blob,4,C.c_size_t)
    return C.string_at(text,size)
def compile_shader(src,entry,name):
    f=C.WinDLL('d3dcompiler_47.dll').D3DCompile
    # Unity resolves local variants before sending source to D3DCompile.
    src=re.sub(r'^#pragma multi_compile_local .*$','',src,flags=re.M).encode()
    code=P();msg=P()
    hr=f(src,C.c_size_t(len(src)),str(S/name).encode(),None,P(1),entry.encode(),b'cs_5_0',1<<11,0,C.byref(code),C.byref(msg))
    try:
        log=blobdata(msg).replace(b'\x00',b'').decode('utf8','replace') if msg else ''
        if hr<0:raise ValueError((entry,log))
        if log:print(entry,log[:320])
        return blobdata(code)
    finally:
        release(msg);release(code)
def read(name,root=S):
    source=(root/name).read_text('utf-8-sig')
    source=re.sub(r'^#include "(.*)"',lambda m:read(m[1],root),source,flags=re.M)
    return source
if __name__=='__main__':
    count=0
    for name in ['Vista.compute','Eave.compute','ForestFall.compute','CanopySnow.compute','MeshClimate.compute','Seated.compute','Extract14.compute','SnowSolid.compute']:
        src=read(name)
        kernels=re.findall(r'^#pragma kernel (\w+)',src,re.M)
        src=re.sub(r'^#pragma kernel .*','',src,flags=re.M)
        for label in kernels:
            bytecode=compile_shader(src,label,name)
            count+=1
            print(name,label,len(bytecode))
    print('DX11 PASS',count)