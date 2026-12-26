"""Reduce contacts measured at roof resolution to true, equal-area weather sites."""
from firn_projection import *
def bed():
    path=cells.with_suffix('')
    with path.open('rb') as f:
        version,n,faces,bodies,x,z,X,Z,_,_,dx,_=struct.unpack('<4I8f',f.read(48))
        off=48+bodies*(20+4*(8192+32))
    assert n==7746300 and off+44*n+4*faces==path.stat().st_size and abs(dx-.02)<1e-8
    return np.memmap(path,'<f4','r',offset=off,shape=(n,11))
def contact(level):
    nodes,_,m,_,_=roof_nodes(level)
    seats=timber_seats(len(nodes),m)
    return nodes,seats
def study():
    b=bed()
    for level in range(1,5):
        nodes,seats=contact(level)
        if not len(seats):continue
        pos=nodes[:,:3].view('f4')
        a=nodes[seats[:,:5],4:7]
        k=a&0xffffff
        print(len(seats),'effective',np.sum(k[:,:,0]!=k[:,0:1,0],axis=0),'owner weight',np.percentile(a[:,:,0]>>24,[0,50,100]))
        k0=k[:,:,0]
        print('parent mismatch',np.percentile(abs(b[k0,:3]-pos[seats[:,:5]]),[10,50,95,100],axis=(0,1)))
        if level==2:
            for t in (177781,177788):
                where=np.flatnonzero(seats[:,1]==t)
                if not len(where):continue
                q=where[0]
                print('contact',t,seats[q,5:].view('f4'))
                print(pos[seats[q,:5]],k[q],a[q]>>24)
                ids=np.unique(k[q][a[q]>>24>0])
                for i in ids:
                    print(i,b[i,:4],np.memmap(D/'firCandidate/first/current.bin','f4','r').reshape(-1,2)[i],np.memmap(D/'firCandidate/first/ageClasses.bin','f2','r').reshape(-1,2)[i])
if __name__=='__main__':study()
