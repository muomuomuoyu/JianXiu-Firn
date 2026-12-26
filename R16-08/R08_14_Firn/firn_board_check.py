"""Paired DX11 stock test over the four measured roof levels. No HDRP renderer."""
# No linear algebra threads are needed to dispatch and read the GPU.
import os
os.environ['OPENBLAS_NUM_THREADS']='1'
os.environ['MKL_NUM_THREADS']='1'
from firn_projection import *
def switch(s):
    needle='if(id>=SeatCount14)return;'
    assert s.count(needle)==1
    return 'cbuffer Switch14:register(b13){uint enabled14;}\n'+s.replace(needle,'if(enabled14==0u || id>=SeatCount14)return;')
def memory(mb):
    for _ in range(25):
        if free_mb()>=mb:return
        time.sleep(1)
    if free_mb()<mb:raise RuntimeError('No space for next DX11 stage')
def chart(target,table,rows,domain):
    memory(2120)
    nodes,cuts,m,cc,faces=roof_nodes(target)
    n=len(nodes)
    g=Hardware()
    report={}
    try:
        g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
        capacity=(n+7*m)*32
        a=allocate(g,n*4,0);b=allocate(g,max(m,n,4*cc)*4,1);output=allocate(g,capacity,2)
        stage=g.buf(n*4,0)
        run,chain=compile_chain(g,n,m,rows,domain,cc,switch)
        chain=chain[:chain.index('ResetBanks')]
        seats=timber_seats(n,m)
        stencil=seats[:,:5]
        cb=[g.buf(16,4,np.array([i,0,0,0],'<u4')) for i in [0,1]]
        pitch=(nodes[:,3]>>24)
        assert np.all(pitch==pitch[0])
        area=float(pitch[0]*.0001)**2
        for phase in ('first','deep','dry','steady','squall','easing','continued','settled'):
            memory(1200)
            start=len(g.refs)
            for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
                data=np.memmap(flow/phase/(name+'.bin'),'<u4','r')
                assert data.nbytes==stride*count
                g.input(data,slot,stride)
            active=[]
            for mode in [0,1]:
                call(g.c,71,None,(U,13),(U,1),(P,C.byref(cb[mode])))
                run(chain)
                active.append(download(g,a,stage,n*4))
            pairError=0.;transferCount=0
            if len(seats):
                run(chain[:chain.index('TimberSeat14')])
                direct=download(g,a,stage,n*4)
                run(['TimberSeat14'])
                fitted=download(g,a,stage,n*4)
                diff=fitted.astype('f8')-direct
                volume=diff[stencil]
                assert np.isfinite(fitted).all() and (fitted>=0).all()
                assert np.count_nonzero(diff)==np.count_nonzero(volume)
                assert (volume[:,:3]>=0).all() and (volume[:,3:]<=0).all()
                assert (direct[fitted!=direct]>.0012).all() and (fitted[fitted!=direct]>=.0012).all()
                moved=abs(volume).sum(1)>0
                transferCount=int(moved.sum())
                if transferCount:
                    pairError=float(np.max(abs(volume[moved].sum(1))/direct[stencil[moved]].sum(axis=1,dtype='f8')))
                assert pairError<.000001
            old,new=active
            assert np.isfinite(new).all() and (new>=0.).all()
            delta=new.astype('f8')-old
            err=abs(delta.sum())/max(.000001,old.sum(dtype='f8'))
            before=old.sum(dtype='f8')*area
            row=dict(maxLocalRelative=pairError,stencils=transferCount,beforeM3=float(before),deltaM3=float(delta.sum()*area),relative=float(err),movedM3=float(abs(delta).sum()*.5*area),
                     maxMm=float(abs(delta).max()*1000),changed=int(np.count_nonzero(delta)),
                     newDry=int(((new<.0002)&(old>=.0002)).sum()),newWet=int(((old==0)&(new!=0)).sum()),
                     lossAtThinFilm=int(((old>=.0012)&(new<.0012)).sum()))
            print(target,phase,row['changed'],row['newDry'],row['newWet'],row['lossAtThinFilm'],round(row['maxMm'],5),err,flush=True)
            assert err<.001 and row['newDry']==row['newWet']==row['lossAtThinFilm']==0
            if phase=='dry':assert row['changed']==0
            report[phase]=row
            unbind=(P*1)()
            for slot in (2,4,5):call(g.c,67,None,(U,slot),(U,1),(P,unbind))
            while len(g.refs)>start:dx.release(g.refs.pop())
    finally:g.close()
    return dict(level=target,nodes=n,pitchMm=round(1000*area**.5,4),phases=report)
if __name__=='__main__':
    memory(2120)
    _,_,table,rows,domain=load()
    report={}
    for i in [int(v) for v in sys.argv[1:]] or (2,1,3,4):
        report[i]=chart(i,table,rows,domain)
    if len(report)==4:
        (B/'seat-audit.json').write_text(json.dumps(report,indent=2))
    else:
        (B/'seat-subset.json').write_text(json.dumps(report,indent=2))
