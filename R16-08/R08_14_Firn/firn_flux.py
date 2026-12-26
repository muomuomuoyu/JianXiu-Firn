"""Build directed finite-volume faces at the measured timber / tile intersection."""
from firn_coupling import *
from collections import defaultdict
from pathlib import Path
def pairs(b,level):
    nodes,seats=contact(level)
    xyz=nodes[:,:3].view('f4')
    if not len(seats):return []
    support=seats[:,:5]
    ids=(nodes[support,4:7]&0xffffff).reshape(-1,15)
    active=(nodes[support,4:7]>>24).reshape(-1,15)>0
    p=b[ids,:3].astype('d')
    pitch=float(nodes[0,3]>>24)*1.e-4
    h,d,cover=seats[:,5:].view('f4').T
    center=xyz[support[:,1]].astype('d')
    direction=np.rint((center-xyz[support[:,0]])/pitch)
    direction[:,1]=0.
    local=p-center[:,None,:]
    u=(local*direction[:,None,:]).sum(2)-pitch*d[:,None]
    v=abs(local[:,:,0]*direction[:,None,2]-local[:,:,2]*direction[:,None,0])
    # Match the surveyed support locally. A hidden vertex can have its best
    # parent on a different storey, or share it with the visible shoulder.
    slope=(xyz[support[:,2],1]-xyz[support[:,0],1])/(pitch*2)
    err=abs(local[:,:,1]-(u+pitch*d[:,None])*slope[:,None])
    active &= (err<.012)&(p[:,:,1]<h[:,None]-.0012)&(v<.010001)
    # Intersect against actual 20 mm footprints. At least part of the buried
    # cell must overlap the wall. Only a separate, exposed footprint may receive.
    edge=(u>-.009999)&(u<.02999)&active
    openSide=(u<-.009999)&(u>-.03001)&active
    total=defaultdict(float)
    clearance={}
    for i in np.flatnonzero(edge.any(1)&openSide.any(1)):
        donors=np.unique(ids[i,edge[i]])
        recv=np.unique(ids[i,openSide[i]])
        for j in donors:
            delta=b[j,:3]-b[recv,:3]
            tangent=np.abs(delta[:,0]*direction[i,2]-delta[:,2]*direction[i,0])
            ok=(tangent<.0001)&(abs(delta[:,1])<.034)&(np.sum(delta*direction[i],axis=1)<.0401)
            if not ok.any():continue
            k=recv[ok][np.argmin(np.linalg.norm(delta[ok],axis=1))]
            f=np.clip(.5+u[i,ids[i]==j][0]/.020,0.,1.)
            a=(int(j),int(k))
            total[a]+=pitch/.020*cover[i]*f
            clearance[a]=min(clearance.get(a,1.e6),float(h[i]))
    print('level',level,'stencils',len(seats),'mapped',len(total),flush=True)
    return [(i,j,clearance[i,j],min(1.,v)) for (i,j),v in total.items()]
def build():
    b=bed()
    rows=[row for i in range(1,5) for row in pairs(b,i)]
    donors={i for i,j,h,f in rows}
    counts=defaultdict(float)
    for i,j,h,f in rows:
        if j not in donors:counts[i]+=f
    lanes=[];used=[]
    for i,j,h,f in sorted(rows):
        if j in donors:continue
        assert i!=j and h>max(b[i,1],b[j,1])+.00119 and f>0
        for g,seen in enumerate(used):
            if i not in seen and j not in seen:break
        else:
            g=len(used);used.append(set());lanes.append([])
        used[g].update((i,j))
        lanes[g].append((i,j,h,f/max(1.,counts[i])))
    assert 0<len(lanes)<=8
    with cells.open('rb') as f:digest=f.read(48)[16:]
    data=bytearray(b'JXWOOD01'+digest+struct.pack('<3I',len(b),len(lanes),sum(map(len,lanes))))
    for group in lanes:data.extend(struct.pack('<I',len(group)))
    for group in lanes:
        for record in group:data.extend(struct.pack('<2I2f',*record))
    dest=Path(__file__).resolve().parent/'bench/temp/seat-physics.bin'
    if dest.resolve()!=Path('E:/剑修/暴雪/R16-08/R08_14_Firn/bench/temp/seat-physics.bin'):raise ValueError(dest)
    with dest.open('xb') as f:f.write(data)
    print('wrote',len(data),'matchings',list(map(len,lanes)),flush=True)
if __name__=='__main__':build()
