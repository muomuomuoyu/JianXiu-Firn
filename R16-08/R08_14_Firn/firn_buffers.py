"""Independent D3D11 test of both lossless memory changes on the surveyed hall."""
from firn_replay import *
from compile13 import S
def run(g,s,k,n):
    code=compile_shader(s,k,k+'.compute')
    obj=g.create(18,(P,C.c_char_p(code)),(C.c_size_t,len(code)),(P,None))
    call(g.c,69,None,(P,obj),(P,None),(U,0))
    call(g.c,41,None,(U,(n+127)//128),(U,1),(U,1))
def buffer(g,a,slot,stride=0):
    a=np.ascontiguousarray(a)
    out=g.buf(a.nbytes,128,a,stride)
    desc=(U*5)(0 if stride else 39,1,0,a.nbytes//(stride or 4),0 if stride else 1)
    view=g.create(8,(P,out),(P,desc))
    call(g.c,68,None,(U,slot),(U,1),(P,C.byref(view)),(P,None))
    return out
def rank(ids,packed):
    n=len(ids)
    if packed:
        starts=ids[::256]
        d=ids-np.repeat(starts,256)[:n]
        assert d.max()<=65535
        words=np.empty(len(starts)+(n+1)//2,'<u4')
        words[::129]=starts
        words[np.arange(len(words))%129!=0]=np.pad(d,(0,n%2)).astype('<u2').view('<u4')
    else:words=ids
    g=Hardware()
    try:
        g.input(words,0,4)
        buf=allocate(g,n*4,0)
        s=read('BuildingTransport.hlsl')
        fun=s[s.index('uint parentIndex14('):].split('\n}',1)[0]+'\n}'
        code='StructuredBuffer<uint> GroupOwner:register(t0); RWByteAddressBuffer Test:register(u0);\n'
        code+='static const uint PairedOwners14='+str(int(packed))+'u;\n'+fun
        code+='\n[numthreads(128,1,1)]void ProbeOwner(uint g:SV_DispatchThreadID){if(g<'+str(n)+'u)Test.Store(4u*g,parentIndex14(g));}'
        run(g,code,'ProbeOwner',n)
        check=download(g,buf,g.buf(n*4,0),n*4).view('<u4')
        assert np.array_equal(check,ids)
    finally:g.close()
    return dict(rows=n,words=len(words),saved=4*(n-len(words)),packed=packed)
def facadeInputs():
    path=cells.with_suffix('.facade')
    with path.open('rb') as f:
        version,n,faces,_,_,boxes=struct.unpack('<6I',f.read(24))
        assert version==0x3246584a and n==278493
        f.seek(32+boxes*36,1)
        data=np.fromfile(f,'<u4',n*10).reshape(n,10)
        f.seek(12*faces,1)
        aperture=np.fromfile(f,'<u4',n*4)
        assert not f.read(1)
    with path.with_suffix('.facade.wind').open('rb') as f:
        magic,version,lanes,count=struct.unpack('<4I',f.read(16))
        assert count==n and lanes==28 and version in (1,2)
        assert hashlib.sha256(path.read_bytes()).digest()==f.read(32)
        sky=(data[:,8]&1)|(np.fromfile(f,'<u4')<<1)|(0xc0000000 if version==2 else 0x80000000)
    return data,aperture,sky
def surface(data,aperture,sky,current):
    n=len(sky)
    s=read('FacadeFilm.compute',S if current else D.parent/'R08_14_Contour'/S.relative_to(D))
    s=re.sub(r'^#pragma kernel .*','',s,flags=re.M)
    s=s.replace('uint Count,StartNode;',f'static const uint Count={n}u,StartNode=0u;')
    s=s.replace('float DriftX,DriftZ,Incident,Seconds,SettlingSpeed;', 'static const float DriftX=.52,DriftZ=-.41,Incident=.004,Seconds=.84,SettlingSpeed=3.5;')
    for slot,key in [('t0','Source'),('t1','Sky'),('t2','Aperture'),('u0','Output'),('u1','Stock')]:
        s,num=re.subn(r'^((?:RW)?(?:ByteAddressBuffer|StructuredBuffer<\w+>) )'+key+r';',r'\1'+key+':register('+slot+');',s,flags=re.M)
        assert num==1 or (key=='Stock' and current)
    width=10 if current else 14
    initial=np.zeros((n,width),'<u4')
    if current:
        initial[:,:6]=data[:,:6]
        initial[:,7]=data[:,6]
        initial[:,-1]=np.float32(.1).view('u4')
    g=Hardware()
    try:
        g.input(data[:,[0,1,2,7] if current else [0,1,2,6,3,4,5,7]],0,16)
        g.input(sky,1,4);g.input(aperture,2,16)
        buf=buffer(g,initial,0)
        if not current:buffer(g,np.zeros(n,'<u4'),1,4)
        stage=g.buf(initial.nbytes,0)
        result=[]
        for k in ('Reset','Step','StepAngular','StepAngular','Step','Reset'):
            run(g,s,k,n)
            a=download(g,buf,stage,initial.nbytes).reshape(n,width)
            if not current:a=np.c_[a[:,:6],a[:,10:]]
            assert np.isfinite(a).all() and (a[:,-1]>=0).all()
            assert np.array_equal(a[:,3:6].view('<u4'),data[:,3:6])
            assert np.array_equal(a[:,7].view('<u4'),data[:,6])
            assert (a[:,-1].max()==0)==(k=='Reset')
            result.append((k,hashlib.sha256(a.tobytes()).hexdigest(),float(a[:,-1].max())))
        assert result[0]==result[-1]
        return result
    finally:g.close()
if __name__=='__main__':
    if free_mb()<1650:raise RuntimeError('No space for short memory check')
    with cells.open('rb') as f:
        f.seek(12);size,=struct.unpack('<I',f.read(4));f.seek(48)
        ids=np.fromfile(f,'<u4',size)
    r={'regular':rank(ids,True),'wide':rank(ids,False)}
    for n in (1,2,255,256,257,32767,32768,32769):
        rank(ids[:n],True)
    print('Owner recovery',r,flush=True)
    data,ap,sky=facadeInputs()
    a=surface(data,ap,sky,False)
    b=surface(data,ap,sky,True)
    assert a==b,(a,b)
    r.update(facadeSaved=len(data)*20,matched=a,totalSaved=len(data)*20+r['regular']['saved'])
    print('Facade identical',len(a),len(data),r['totalSaved'],flush=True)
    (B/'buffers-tested.json').write_text(json.dumps(r,indent=2))
