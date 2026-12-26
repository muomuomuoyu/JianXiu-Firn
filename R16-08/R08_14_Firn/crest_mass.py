from firn_projection import *
nodes,cuts,table,rows,domain=load()
n,m=len(nodes),len(cuts)
g=Hardware()
try:
    g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
    capacity=(n+7*m)*32
    a=allocate(g,n*4,0);b=allocate(g,max(m,n)*4,1);output=allocate(g,capacity,2)
    stage=g.buf(n*4,0)
    run,chain=compile_chain(g,n,m,rows,domain)
    report={}
    for phase in ('dry','first','steady','squall','easing','deep','continued','settled'):
        start=len(g.refs)
        for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
            data=np.memmap(D/'firSplice'/phase/(name+'.bin'),'<u4','r')
            g.input(data,slot,stride)
    
        run(chain[:1])
        a0=download(g,a,stage,n*4)
        checks=[]
        lower=(abs(nodes[:,0].view('f4'))>7.06)&(abs(nodes[:,0].view('f4'))<7.26)
        for startPass in [0,chain.index('BridgeNose14')+1]:
            end=chain.index('Obstacle14',startPass)
            run(chain[startPass:end])
            pre=download(g,a,stage,n*4)
            run(chain[end:end+2])
            post=download(g,a,stage,n*4)
            assert np.isfinite(post).all() and (post>=0).all()
            change=post.astype('d')-pre
            total=post.sum(dtype='d')
            rem=abs(change.sum())/max(1e-10,total)
            moved=.05*abs(change).sum()
            assert rem<.001 and (phase!='dry' or total==0)
            checks.append(dict(error=rem,movedL=moved,deltaM3=change.sum()*.0001,thinSide=int(((post<.00045)&lower).sum()),maxMm=1000.*float(abs(change).max())))
        report[phase]=checks
        print(phase,checks,flush=True)
        unbind=(P*1)()
        for slot in (2,4,5):call(g.c,67,None,(U,slot),(U,1),(P,unbind))
        while len(g.refs)>start:dx.release(g.refs.pop())
    (B/'crest-rail-mass.json').write_text(json.dumps(report,indent=2))
finally:g.close()
