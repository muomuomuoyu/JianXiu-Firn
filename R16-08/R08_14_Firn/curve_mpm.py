"""Differential replay on the native GPU. The indirect dispatch count is read
on CPU, the physics kernels run unchanged on DX11 with explicit register slots."""
from firn_replay import *
fixture=[0,.03,.13,.245,.21,.076,.008,0,.235,.12,.19,.04]
def simulate(sparse,whole=False):
    if whole:
        from curve_layers import ids,bed as survey
        from compile13 import release
        owners=ids()
        n=owners.size
        assert n==570533
        countBed=7746300
        capacity=1<<21
        frames='dry first steady squall easing deep continued settled'.split()
        assert sparse
    else:
        n=221
        countBed=n
        capacity=8192
        frames=fixture
    if whole and free_mb()<3800:raise RuntimeError('No space for full-grid replay')
    g=Hardware()
    try:
        s=re.sub(r'^#pragma kernel .*','',read('SnowMPM.compute'),flags=re.M)
        s='#define JX_GRID_TAIL14 1\n'+('#define JX_SPARSE14 1\n' if sparse else '')+s
        s=s.replace('uint Count,PointCount,HashMask,Strata;',f'static const uint Count={countBed},PointCount={n},HashMask={capacity-1},Strata=4;').replace('uint ShortBed14;','static const uint ShortBed14=0;').replace('uint FragmentCount14;','static const uint FragmentCount14=2;').replace('float2 WindMPM;','static const float2 WindMPM=float2(1.7,-.9);').replace('RWBuffer<uint> DispatchSize;','RWStructuredBuffer<uint> DispatchSize;')
        for tag,names in [('u','Grid Totals MaterialPoints Fragments14 Transport Upper14 DispatchSize LayerBuild14'),('t','Bed Owners Published History LayerRead14 UpperPrev14')]:
            for slot,name in enumerate(names.split()):
                s,c=re.subn(r'^((?:RW)?(?:ByteAddressBuffer|StructuredBuffer<\w+>) '+name+');',rf'\1:register({tag}{slot});',s,flags=re.M)
                assert c==1,(name,c)
        kernels={}
        def run(name,count=1):
            if name not in kernels:
                b=compile_shader(s,name,'SnowMPM.compute')
                kernels[name]=g.create(18,(P,C.c_char_p(b)),(C.c_size_t,len(b)),(P,None))
            call(g.c,69,None,(P,kernels[name]),(P,None),(U,0))
            call(g.c,41,None,(U,max(1,(count+127)//128)),(U,1),(U,1))
        def output(slot,rows,cols):
            data=np.zeros((rows,cols),'<u4')
            if slot==2 and not whole:
                data.view('<f4')[-2:,:8]=[[.01,1.39,.015,.001,0,-1.2,0,1],[.03,1.43,.04,.003,0,-1.5,0,1]]
            buf=g.buf(data.nbytes,128,data,cols*4)
            view=g.create(8,(P,buf),(P,(U*5)(0,1,0,rows,0)))
            call(g.c,68,None,(U,slot),(U,1),(P,C.byref(view)),(P,None))
            stage=g.buf(data.nbytes,0)
            return lambda:download(g,buf,stage,data.nbytes).view('<u4').reshape(rows,cols)
        if whole:
            g.input(survey(),0)
            g.input(owners,1,4)
        else:
            index=np.arange(n,dtype='i4')
            x=index%17
            z=index//17
            bed=np.zeros((n,11),'<f4')
            bed[:,0]=x*.02;bed[:,2]=z*.02;bed[:,1]=1+x*.003
            bed[:,7:].view('i4')[:]=np.stack([np.where(x>0,index-1,-1),np.where(x<16,index+1,-1),np.where(z>0,index-17,-1),np.where(z<12,index+17,-1)],axis=1)
            g.input(bed,0)
            g.input(index[::-1],1,4)
        output(0,2*capacity+4*n+2,4)
        totals=output(1,8,1)
        points=output(2,(n if sparse else 4*n)+2,20)
        output(3,2,12)
        transport=output(4,n,4)
        output(6,3,1)
        pages=output(7,n,2)
        prev=np.zeros((1,20),'<u4')
        old=np.zeros(n,'<u4')
        for frame,h in enumerate(frames):
            if whole:
                mark=len(g.refs)
                if free_mb()<2400:raise RuntimeError('Pause before next MPM fixture')
                published=np.memmap(D/'firCrest'/h/'current.bin','<f4','r').reshape(countBed,2)
                hist=np.memmap(D/'firCrest'/h/'ageClasses.bin','<u4','r')
                assert hist.size==countBed
            else:
                published=np.zeros((n,2),'<f4')
                published[:,0]=h*(.6+.4*np.cos(.47*x+.08*z+frame)**2)
                hist=np.stack([published[:,0]*.37,published[:,0]*(x%4)*.063],axis=1).astype('<f2').view('u4')
            g.input(published,2,8)
            g.input(hist,3,4)
            run('ResetCount')
            if sparse:
                run('PlanLayers14',n)
                p=pages()
                assert np.array_equal(p[:,0],old)
                old=p[:,1]
                extra=int(totals()[3,0])
                assert int((old&3).sum())==extra
                addresses=np.concatenate([(old[old%4>=l]>>2)+(l-1) for l in range(1,4)])
                assert np.array_equal(np.sort(addresses),np.arange(extra))
                g.input(p,4,8)
                g.input(prev,5,80)
                upper=output(5,max(1,extra),20)
            run('Seed',n)
            run('SeedFlight14')
            run('PrepareCount')
            count=int(totals()[0,0])
            assert (0 if whole else 2)<=count<=4*n+2
            for _ in range(8):
                run('ClearGrid',capacity)
                run('Scatter',count)
                run('AdvanceGrid',capacity)
                run('Gather',count)
            run('Finish',count)
            if whole:
                prev=upper()
                stats=totals().flatten()
                assert not stats[1:3].any()
                values=transport().view('f4')
                assert np.isfinite(values).all()
                assert (values[:,3]>0).sum()==stats[7]
                yield h,stats,extra,values
                while len(g.refs)>mark:release(g.refs.pop())
                continue
            buf=points()
            if sparse:
                prev=upper()
                logical=np.zeros((4*n+2,20),'<u4')
                logical[:n]=buf[:n]
                logical[-2:]=buf[-2:]
                for l in range(1,4):
                    idx=np.nonzero(old%4>=l)[0]
                    logical[idx+l*n]=prev[(old[idx]>>2)+l-1]
            else:logical=buf
            stats=totals().flatten()
            assert not stats[1:3].any()
            assert np.isfinite(transport().view('f4')).all()
            assert np.sum(logical[:,3]>0)==count
            yield stats,logical,transport()
    finally:g.close()
if __name__=='__main__':
    dense=list(simulate(False))
    report=[]
    for f,(ref,trial) in enumerate(zip(dense,simulate(True))):
        t,p,v=ref
        u,q,w=trial
        assert np.array_equal(t,u), (f,t,u)
        assert np.array_equal(p[:,3],q[:,3]) and np.array_equal(v[:,3],w[:,3])
        d=np.abs(p.view('f4')[:,:8]-q.view('f4')[:,:8])
        dx=float(d[:,:3].max())
        dv=float(d[:,4:7].max())
        flux=float(np.abs(v.view('f4')-w.view('f4')).max())
        assert dx < .00005 and dv < .001 and flux < .00001,(f,dx,dv,flux)
        report.append(dict(frame=f,active=int(t[0]),extra=int(t[0]-t[7]-2),moved=int(t[3]),airHeight=float(p.view('f4')[-1,1]),maxPositionM=dx,maxVelocityMps=dv,maxRemapM=flux,unequalMassWords=0))
        print(report[-1],flush=True)
    assert len(report)==len(fixture) and max(r['extra'] for r in report)>442
    (B/'curve-mpm.json').write_text(json.dumps(report,indent=2))
