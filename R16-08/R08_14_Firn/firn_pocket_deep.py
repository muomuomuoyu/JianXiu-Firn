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
    for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
        data=np.memmap(flow/'deep'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    pos=nodes[:,:3].view('f4')
    x,y,z=pos.T
    print('true phase',flow)
    xx=(x*100).round().astype(int)
    zz=(z*100).round().astype(int)
    band=(xx>=701)&(xx<=742)
    run(chain[:1])
    raw=download(g,a,stage,n*4)
    run(chain[1:-2])
    d=download(g,a,stage,n*4)
    run(chain[-2:])
    e=download(g,a,stage,n*4)
    w=download(g,b,stage,n*4)
    np.savez(B/'temp/rail-deep.npz',xx=xx[band],zz=zz[band],bed=y[band],a=raw[band],d=d[band],e=e[band],w=w[band],id=np.where(band)[0],nb=nodes[band,8:12])
    print("deltaVol",(e-d).sum(dtype=np.float64)*.0001)
finally:g.close()
