"""Use the discrete DX11 device explicitly for production-kernel checks."""
import relay_dx as dx
from compile13 import C,P,I,U,call
from compile13 import release
import uuid
class Hardware(dx.Replay):
    def __init__(self):
        guid=(C.c_byte*16).from_buffer_copy(uuid.UUID('770aae78-f26f-4dba-a829-253c83d1b387').bytes_le)
        factory=P()
        dx.check(C.WinDLL('dxgi.dll').CreateDXGIFactory1(C.byref(guid),C.byref(factory)))
        try:
            for j in range(16):
                a=P()
                status=call(factory,12,I,(U,j),(P,C.byref(a)))
                if status&0xffffffff==0x887a0002:break
                dx.check(status)
                try:
                    desc=C.create_string_buffer(1024)
                    dx.check(call(a,10,I,(P,C.byref(desc))))
                    name=C.wstring_at(C.addressof(desc)).strip()
                    if 'NVIDIA' not in name:continue
                    d=P();c=P()
                    dx.check(C.WinDLL('d3d11.dll').D3D11CreateDevice(a,0,None,0,None,0,7,C.byref(d),None,C.byref(c)))
                    self.d=d;self.c=c;self.refs=[d,c]
                    print('hardware',name,flush=True)
                    return
                finally:release(a)
        finally:release(factory)
        raise RuntimeError('No discrete NVIDIA adapter')
