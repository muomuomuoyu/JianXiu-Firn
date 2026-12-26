"""Replay a recorded stock on the original DX11 kernels, independently of HDRP lighting.
Uses WARP to avoid competing with concurrent hardware rendering. No edits to captured pixels.
"""
from compile13 import *
import numpy as np
def check(hr):
    if hr<0:raise OSError(hex(hr&0xffffffff))
class Replay:
    def __init__(self):
        d=P();c=P()
        check(C.WinDLL('d3d11.dll').D3D11CreateDevice(None,5,None,0,None,0,7,C.byref(d),None,C.byref(c)))
        self.d=d;self.c=c;self.refs=[d,c]
    def create(self,idx,*args):
        o=P();check(call(self.d,idx,I,*args,(P,C.byref(o))))
        self.refs.append(o)
        return o
    def close(self):
        for v in reversed(self.refs):release(v)
        self.refs=[]
    def buf(self,size,flags,src=None,stride=0):
        desc=(U*6)(size,0 if flags else 3,flags,0 if flags else 0x20000,0 if flags==4 or not flags else (64 if stride else 32),stride)
        data=(P*3)(src.ctypes.data,0,0) if src is not None else None
        return self.create(3,(P,desc),(P,data))
    def input(self,data,slot,stride=0):
        data=np.ascontiguousarray(data)
        buf=self.buf(data.nbytes,8,data,stride)
        srv=(U*6)(0 if stride else 39,1 if stride else 11,0,data.nbytes//(stride or 4),0 if stride else 1,0)
        obj=self.create(7,(P,buf),(P,srv))
        call(self.c,67,None,(U,slot),(U,1),(P,C.byref(obj)))
