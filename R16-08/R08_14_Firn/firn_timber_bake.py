from pathlib import Path
import numpy as np, struct,sys,json
D=Path(__file__).resolve().parent
F=D if (D/'Lab').is_dir() else D.parent/'R08_14_Firn'
sys.path.insert(0,str(F))
from firn_planes import surfaces
asset=F.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin'
def bed():
    with asset.open('rb') as f:
        version,n,faces,bodies,x,z,X,Z,_,_,dx,_=struct.unpack('<4I8f',f.read(48))
        off=48+bodies*(20+4*(8192+32))
    assert n==7746300 and off+44*n+4*faces==asset.stat().st_size and abs(dx-.02)<1e-8
    return np.memmap(asset,'<f4','r',offset=off,shape=(n,11))
def roof(level):
    file=asset.with_suffix('.bin.volume14')
    with file.open('rb') as f:
        magic,version,charts,sites,w,h=struct.unpack('<6I',f.read(24))
        assert magic==0x56343153 and version==4
        digest=f.read(32)
        f.seek(w*h*10,1)
        for _ in range(charts):
            lv,n,m,tri,x,y,z,X,Y,Z,batches=struct.unpack('<4I6fI',f.read(44))
            f.seek(28*batches,1)
            if lv==level:break
            f.seek(52*n+24*m+12*tri,1)
        assert lv==level
        off=f.tell()
    return np.memmap(file,'<u4','r',offset=off,shape=(n,13))

from collections import Counter,defaultdict
def boards():
    # Keep both faces irrespective of the world-space origin.
    group={}
    for t,i,name,mat,k,tri,lo,hi in surfaces():
        if not any(w in mat for w in ('顺纹','护壁','栗壳木','青黛栱木','旧朱柱漆')):continue
        axis=2 if np.ptp(tri[:,2])<np.ptp(tri[:,0]) else 0
        span=2-axis
        # Narrow upright strips only. Reject cylindrical forms,
        # isolated triangles, sloping supports, compound ornaments.
        r=hi-lo
        if not (.020<r[axis]<.55 and .025<r[1]<.62 and r[span]>.38):continue
        if np.ptp(tri[:,span])<.9*r[span] or np.ptp(tri[:,1])<.8*r[1]:continue
        val=tri[:,axis].mean()
        sign=1 if abs(val-lo[axis])<abs(val-hi[axis]) else -1
        if abs(val-(lo[axis] if sign>0 else hi[axis]))>.00025:continue
        key=t,i,axis,sign
        group.setdefault(key,[name,lo,hi,[]])[3].append(tri)
    for (t,i,ax,sign),(name,lo,hi,tris) in group.items():
        if len(tris)!=2:continue
        # Demand two triangles covering the whole face rectangle,
        # removing the thin chamfer near each of its four sides.
        span=2-ax
        p=np.stack(tris).astype('d')
        a=p.min(axis=(0,1));b=p.max(axis=(0,1))
        if b[ax]-a[ax]>.00025:continue
        A=np.abs(np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0])[:,ax]).sum()*.5
        if abs(A-(b[span]-a[span])*(b[1]-a[1]))>A*1.e-4:continue
        yield (t,i,name,ax,sign,a,b,lo.astype('d'),hi.astype('d'))
def supported(nodes,fine,b,pitch):
    # Evaluate each *weighted* parent at its own plan position against
    # a local tangent plane. A donor sampled through another tile, even
    # inside the same 60 mm corridor, must not slip onto this level.
    pos=nodes[:,:3].view('f4')
    row,idx=np.nonzero(nodes[fine,4:7]>>24)
    sample=fine[row]
    ids=nodes[sample,4+idx]&0xffffff
    dp=b[ids,:3].astype('d')-pos[sample]
    test=(np.abs(dp[:,0])<=.010002)&(np.abs(dp[:,2])<=.010002)
    correction=0.
    for axis in (0,2):
        k=nodes[sample,8+axis+(dp[:,axis]>0)]
        near=pos[k]-pos[sample]
        slope=np.divide(near[:,1],near[:,axis],out=np.zeros(len(k)),where=(abs(near[:,axis])>1.e-6))
        correction+=dp[:,axis]*np.clip(slope,-1.65,1.65)
    return np.unique(ids[test&(abs(dp[:,1]-correction)<.012)])
def survey(nodes,slabs,bed,lv):
    pitch=float(nodes[0,3]>>24)*.0001
    pos=nodes[:,:3].view('f4')
    low,high=pos[:,1].min(),pos[:,1].max()
    data=[]
    for ax in [0,2]:
        span=2-ax
        index=np.argsort(pos[:,ax],kind='stable')
        x=pos[index,ax]
        for t,i,name,axis,sign,a,b,lo,hi in slabs:
            if axis!=ax or hi[1]<low or lo[1]>high+.030:continue
            val=a[ax]
            ra,rb=np.searchsorted(x,[val-.06,val+.06])
            if ra==rb:continue
            near=index[ra:rb];pp=pos[near]
            # Three fine samples may share one parent. Recover every
            # parent under this part of the survey using nonzero links.
            mask=(pp[:,span]>a[span]-.01)&(pp[:,span]<b[span]+.01)&(pp[:,1]>a[1]-.045)&(pp[:,1]<b[1]+.030)
            if not mask.any():continue
            fine=near[mask]
            keys=supported(nodes,fine,bed,pitch)
            if not len(keys):continue
            p=bed[keys,:4].astype('d')
            u=(p[:,ax]-val)*sign
            k=bed[keys,7+ax+int(sign>0)].view('i4')
            # Predict geometric type from support height and ceiling.
            vertical=(p[:,1]>a[1])&(p[:,1]<b[1]-.0012)
            cap=abs(p[:,1]-hi[1])<.00025
            soffit=(abs(p[:,1]+p[:,3]-lo[1])<.00065)&(p[:,3]>.0012)&(p[:,3]<.050)
            typ=np.select([vertical,cap,soffit],[1,2,3])
            # Crossing fraction of the parent under the solid.
            partial=np.clip(.5+u/.02,0.,1.)
            partial*=np.minimum(1.,np.maximum(0.,np.minimum(p[:,span]-a[span],b[span]-p[:,span])/.02+.5))
            # Keep only adjacent receivers with centres on the open side.
            # When they straddle the edge, only their uncovered section
            # accepts snow. One pair can consume at most one footprint.
            partial*=np.clip((.030-u)/.020,0.,1.)
            test=(partial>.001)&(u<.019999)&(typ>0)&(k>=0)
            if not test.any():continue
            v=bed[k,:4].astype('d')
            back=bed[k,7+ax+int(sign<0)].view('i4')
            direct=(back==keys)&(abs(v[:,span]-p[:,span])<.00001)&(abs(p[:,ax]-v[:,ax]-sign*.02)<.00001)
            dest=(abs(v[:,1]-p[:,1])<.034)&(v[:,3]>.0012)&(p[:,3]>.0012)
            # A surveyed top at the timber elevation can shed onto a
            # downhill neighbour. Its headroom is bounded by both survey
            # clearances, never the timber top on which the snow rests.
            dest&=(~cap)|(p[:,1]>v[:,1])
            h=np.where(cap,np.minimum(p[:,1]+p[:,3],v[:,1]+v[:,3]),np.where(soffit,lo[1],hi[1]))
            dest&=(h>np.maximum(p[:,1],v[:,1])+.0012)
            hit=np.isin(k,keys)
            for style,tag in [(1,'wall'),(2,'cap'),(3,'soffit')]:
                use=test&(typ==style)
                ok=use&direct&dest&hit

                for e in np.flatnonzero(ok):
                    data.append((int(keys[e]),int(k[e]),float(h[e]),float(partial[e]),t,i,tag,lv,ax,sign))
    return data
def reduce(rows,b):
    # Select the outer unblocked outlet. Overlapping trim/beam templates
    # are not independent fluxes and cannot pay for the same snow twice.
    unique={}
    for e in sorted(rows,key=lambda a:(a[0],a[1],a[2],-a[3],a[4],a[5])):
        i,j,h,f,t,c,tag,lv,ax,sign=e
        if (i,j) in unique:assert unique[i,j][7]==lv
        unique.setdefault((i,j),e)
    donors={i for i,j in unique}
    valid=[e for e in unique.values() if e[1] not in donors]
    count=defaultdict(float)
    for i,j,h,f,*_ in valid:count[i]+=f
    lanes=[];used=[]
    for i,j,h,f,t,c,tag,lv,ax,sign in valid:
        assert i!=j and h>max(b[i,1],b[j,1])+.00119 and f>0
        assert b[i,7+ax+int(sign>0)].view('i4')==j
        assert b[j,7+ax+int(sign<0)].view('i4')==i
        for g,seen in enumerate(used):
            if i not in seen and j not in seen:break
        else:
            g=len(used);used.append(set());lanes.append([])
        used[g].update((i,j))
        lanes[g].append((i,j,h,f/max(1.,count[i]),t,c,tag,lv,ax,sign))
    assert 0<len(lanes)<=8
    return lanes
def main():
    b=bed()
    slabs=list(boards())
    print('slabs',len(slabs))
    raw=[]
    for lv in range(1,5):
        d=survey(roof(lv),slabs,b,lv)
        print('LEVEL',lv,'faces',len(d),'unique',len(set((i,j) for i,j,*_ in d)),Counter((t,tag) for k,j,h,f,t,i,tag,*_ in d),flush=True)
        raw+=d
    lanes=reduce(raw,b)
    final=[e for g in lanes for e in g]
    print('matching sizes',list(map(len,lanes)),flush=True)
    for lv in range(1,5):
        rows=[e for e in final if e[7]==lv]
        print('published',lv,len(rows),Counter(e[6] for e in rows),Counter((e[8],e[9]) for e in rows),flush=True)
    with asset.with_suffix('.bin.cells').open('rb') as f:digest=f.read(48)[16:]
    with asset.with_suffix('.bin.volume14').open('rb') as f:assert f.read(56)[24:]==digest
    data=bytearray(b'JXWOOD01'+digest+struct.pack('<3I',len(b),len(lanes),len(final)))
    for group in lanes:data.extend(struct.pack('<I',len(group)))
    for e in final:data.extend(struct.pack('<2I2f',*e[:4]))
    out=D if D!=F else F/'bench/temp'
    (out/'TimberFlux14.bytes').write_bytes(data)
    np.array([[e[7],e[4],e[5],{'wall':1,'cap':2,'soffit':3}[e[6]]] for e in final],dtype='<u2').tofile(out/'timber-map.bin')
if __name__=='__main__':main()