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
        data=np.memmap(D/'firCoupled'/'steady'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    pos=nodes[:,:3].view('f4')
    x,y,z=pos.T
    line=np.flatnonzero((x>7.1449)&(x<7.365)&(abs(z+7.9)<.0002))
    line=line[np.argsort(x[line])]
    # Trace the wet cross section in both directions. Millimetres.
    grid=[line]
    for i in range(13):grid.insert(0,nodes[grid[0],10])
    for i in range(14):grid.append(nodes[grid[-1],11])
    ids=np.array(grid)
    print("xs",(x[line]*1000).round().astype(int),flush=True)
    run(chain[:-2])
    d=download(g,a,stage,n*4)
    run(chain[-2:])
    e=download(g,a,stage,n*4)
    w=download(g,b,stage,n*4)
    for k,data in (("bed",y),("before",y+d),("after",y+e),("stock",e),("limit",w)):
        print(k)
        for t,row in enumerate(ids):
            print('%+3d'%(t-13),' '.join('%4d'%round(v*1000) for v in data[row][:18]))
    print("deltaVol",(e-d).sum(dtype=np.float64)*.0001)
finally:g.close()
