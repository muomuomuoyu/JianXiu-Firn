"""Short paired D3D11 timestamp experiment. Not a frame-time estimate."""
from firn_attribute_bed import *
from relay_gpu import Hardware,dx,C,P,U,I,call,compile_shader
from statistics import median
import struct
profile="""
StructuredBuffer<uint> Indices:register(t1);
RWStructuredBuffer<uint> Out:register(u0);
[numthreads(256,1,1)]
void Probe(uint k:SV_DispatchThreadID){
#ifdef NEIGHBOURS
    if(k>=570533u)return;
    uint i=Indices[k];
#else
    if(k>=7746300u)return;
    uint i=k;
#endif
    uint4 site=asuint(bedSite14(i));
    int4 links=bedLinks14(i);
    uint v=asuint(bedColumn14(bedOffset14(i)))^site.x^site.y^site.z^site.w;
    v^=asuint(links.x+links.y+links.z+links.w);
    v^=bedFlags14(i)^bedSkies14(i);
#ifdef NEIGHBOURS
    [unroll]for(int j=0;j<4;j++)if(links[j]>=0){
        uint4 other=asuint(bedSite14(links[j]));
        v^=other.x^other.y^other.z^other.w;
    }
#endif
    Out[k]=v;
}
"""
def prepare(g,work):
    # Mesh support and sampled neighbour gathers are measured together.
    flow=np.memmap(root/'Lab/Assets/StreamingAssets/Flow14.bytes',dtype='u4',mode='r')
    faces=flow[-917424*4:].reshape(-1,4)
    ids,first=np.unique(faces[:,:2].ravel(),return_index=True)
    ids=ids[np.argsort(first)]
    assert len(ids)==570533 and ids[-1]<n
    g.input(ids,1,4)
    modes={}
    for mode in (4,5):
        space()
        sub=work/str(mode)
        sub.mkdir()
        _,_,_,size,h=cpu(sub,mode)
        assert h=='0C05CB817A047521F891FD1A2C65C47D230087F462EBF0C81111E508F56A00D0'
        data=np.memmap(sub/'bed.raw',dtype='u4',mode='r')
        assert len(data)*4==int(size)==(188832448 if mode==4 else 150862048)
        g.input(data,0)
        modes[mode]=(g.refs[-1],g.buf(16,4,np.array([mode,0,0,0],'u4')))
        del data
    return modes
def data(d,q,kind):
    output=kind()
    while True:
        r=call(d,29,I,(P,q),(P,C.byref(output)),(U,C.sizeof(output)),(U,0))
        dx.check(r)
        if r==0:return output
        time.sleep(.0005)
def probe(g,modes,neighbours):
    d=g.c
    count=570533 if neighbours else n
    code=('#define NEIGHBOURS 1\n' if neighbours else '')+'ByteAddressBuffer Bed:register(t0);\n'+access.read_text('utf8')+profile
    blob=compile_shader(code,'Probe','BedProbe')
    shader=g.create(18,(P,C.c_char_p(blob)),(C.c_size_t,len(blob)),(P,None))
    call(d,69,None,(P,shader),(P,None),(U,0))
    buf=g.buf(count*4,128,None,4)
    desc=(U*5)(0,1,0,count,0)
    target=g.create(8,(P,buf),(P,desc))
    call(d,68,None,(U,0),(U,1),(P,C.byref(target)),(P,None))
    readback=g.buf(count*4,0)
    def digest():
        call(d,47,None,(P,readback),(P,buf))
        mapped=(P*2)()
        dx.check(call(d,14,I,(P,readback),(U,0),(U,1),(U,0),(P,mapped)))
        h=hashlib.sha256(C.string_at(mapped[0],count*4)).hexdigest()
        call(d,15,None,(P,readback),(U,0))
        return h
    frame,t1,t2=[g.create(24,(P,(U*2)(kind,0))) for kind in (3,2,2)]
    def step(mode):
        view,cb=modes[mode]
        call(d,67,None,(U,0),(U,1),(P,C.byref(view)))
        call(d,71,None,(U,0),(U,1),(P,C.byref(cb)))
        call(d,27,None,(P,frame))
        call(d,28,None,(P,t1))
        call(d,41,None,(U,(count+255)//256),(U,1),(U,1))
        call(d,28,None,(P,t2))
        call(d,28,None,(P,frame))
        freq,disjoint=data(d,frame,C.c_uint64*2)
        assert not disjoint and freq>0
        return (data(d,t2,C.c_uint64).value-data(d,t1,C.c_uint64).value)*1000/freq
    step(4);h=digest();step(5);assert digest()==h
    rows={4:[],5:[]}
    for i in range(24):
        for mode in ((4,5) if i%2 else (5,4)):
            dt=step(mode)
            if i>=4:rows[mode].append(dt)
    result={str(k):round(median(v),6) for k,v in rows.items()}
    print('Probed',count,result,flush=True)
    return dict(count=count,outputSha256=h,medianMs=result,samplesMs=rows)
def main():
    space()
    with tempfile.TemporaryDirectory(dir=here) as name:
        work=Path(name)
        g=Hardware()
        try:
            modes=prepare(g,work)
            report={'scan':probe(g,modes,False),'gather':probe(g,modes,True)}
        finally:g.close()
    out=here/'bench' if root==here else here
    (out/'attribute-time14.json').write_text(json.dumps(report,indent=2),'utf-8')
if __name__=='__main__': main()