from firn_projection import *
import firn_projection as f
def diag(field,faces,view):
    if view!='outside':return
    nodes,*_=roof_nodes()
    print('id, x y z, clearance (mm), top, snow, neighbors')
    for idx in [201994,201802,202187,177789]:
        for j in np.unique(np.r_[idx,nodes[idx,8:12]]):
            print(j,np.round(nodes[j,:3].view('f4'),5),round(float(((nodes[j,3]>>16)&255)*.02),3),np.round(field[j,[1,7]],6),nodes[j,8:12])
f.envelope=diag
if 'roof' in sys.argv:f.evaluate(phase='first')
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
        data=np.memmap(flow/'steady'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    pos=nodes[:,:3].view('f4')
    x,y,z=pos.T
    i=np.flatnonzero((x>7.065)&(x<7.365)&(y[nodes[:,11]]-y>.072)&(y>.25)&(y<.56))
    print('rail',i.size,np.unique(z[i]))
    i=np.flatnonzero((x>7.145)&(x<7.36)&(abs(z+7.90)<.0002))
    i=i[np.argsort(x[i])]
    for t in range(-9,6,2):
        line=np.flatnonzero((x>7.145)&(x<7.36)&(abs(z+7.90-t*.01)<.0002))
        line=line[np.argsort(x[line])]
        print('sill',t,np.rint(y[line]*1000).astype(int))
    print('coordinates',i,nodes[i,9])
    j=nodes[i,11]
    print('x',np.round(x[i],3),'y',np.round(y[i],3),'z',z[i[0]],'kind',nodes[i,3]&3)
    print('high end',np.round(y[j],3),'same?',nodes[j,10]==i)
    for name in chain:
        run([name])
        if name in ['BankFlight','SettleFlight','Obstacle14','BridgeNose14','SettleToe14','FuseBA','BankCommit14']:
            v=download(g,b if name=='Obstacle14' else a,stage,n*4)
            print(name,'bottom',np.round(1000*v[i],1),'top',np.round(1000*v[j],1))
finally:g.close()
