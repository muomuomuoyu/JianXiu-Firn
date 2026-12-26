"""DX11 readback tests of the exact relative link accessor and surface split."""
from joint_hardware import Hardware,dx,call,I,U,P,C
from compile13 import compile_shader,read,D
import numpy as np, json
import re
def run(program,kernel,inputs,outputs,groups,mode=None):
    device=Hardware()
    d=device.c
    try:
        if mode is not None:
            b=device.buf(16,4,np.array([mode,0,0,0],'u4'))
            call(d,71,None,(U,0),(U,1),(P,C.byref(b)))
        for k,(data,stride) in enumerate(inputs):
            if stride:device.input(data,k,stride)
            else:device.input(data,k)
        buffers=[]
        for i,(arr,stride) in enumerate(outputs):
            buf=device.buf(arr.nbytes,128,arr,stride)
            desc=(U*5)(0 if stride else 39,1,0,arr.nbytes//(stride or 4),0 if stride else 1)
            target=device.create(8,(P,buf),(P,desc))
            call(d,68,None,(U,i),(U,1),(P,C.byref(target)),(P,None))
            buffers.append((buf,arr))
        bytecode=compile_shader(program,kernel,'Frost14')
        obj=device.create(18,(P,C.c_char_p(bytecode)),(C.c_size_t,len(bytecode)),(P,None))
        call(d,69,None,(P,obj),(P,None),(U,0))
        call(d,41,None,(U,groups),(U,1),(U,1))
        data=[]
        for buf,arr in buffers:
            staging=device.buf(arr.nbytes,0)
            call(d,47,None,(P,staging),(P,buf))
            mapped=(P*2)()
            dx.check(call(d,14,I,(P,staging),(U,0),(U,1),(U,0),(P,mapped)))
            result=np.ctypeslib.as_array((C.c_uint*(arr.nbytes//4)).from_address(mapped[0])).copy()
            call(d,15,None,(P,staging),(U,0))
            data.append(result.view(arr.dtype).reshape(arr.shape))
        return data
    finally:device.close()

