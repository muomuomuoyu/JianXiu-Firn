from firn_projection import *
nodes,cuts,table,rows,domain=load()
n,m=len(nodes),len(cuts)
g=Hardware()
try:
    g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
    capacity=(n+7*m)*32
    a=allocate(g,(n+3&~3)*8,0);b=allocate(g,max(m,n)*4,1);output=allocate(g,capacity,2)
    stage=g.buf(n*4,0)
    run,chain=compile_chain(g,n,m,rows,domain)
    for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
        data=np.memmap(D/'firCrest'/'steady'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    run(chain)
    run(['ResetBanks','Surface'])
    out=download(g,output,g.buf(capacity,0),capacity).reshape(-1,8)[:n].copy()
    import firn_replay as replay
    real=replay.read
    src=real('SnowSolid.compute')
    # Preserve ordinary node encoding while selecting the court scratch layout.
    old=src.replace('static const uint SplitBytes14=0u;',f'static const uint SplitBytes14={(n+3&~3)*4}u;').replace('#define ScratchB14 B','#define ScratchB14 A')
    assert old!=src and '#define ScratchB14 B' not in old
    replay.read=lambda key:old if key=='SnowSolid.compute' else real(key)
    run2,chain2=replay.compile_chain(g,n,m,rows,domain)
    assert chain==chain2
    run2(chain2)
    run2(['ResetBanks','Surface'])
    prev=download(g,output,g.buf(capacity,0),capacity).reshape(-1,8)[:n].copy()
    neq=int((prev.view('u4')!=out.view('u4')).sum())
    report=dict(count=n,bytes=int(out.nbytes),different=neq,phase='firCrest/steady',kernels=len(chain)+2)
    (B/'drift-shared.json').write_text(json.dumps(report,indent=2))
    print(report)
    assert neq==0 and np.isfinite(out).all()
finally:g.close()
