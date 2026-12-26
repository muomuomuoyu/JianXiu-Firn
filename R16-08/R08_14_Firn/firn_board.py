"""Bake disjoint contact stencils against extended timber risers, in building space.
No image samples, weather data or camera enter this file. Reads Abb104 transform geometry."""
from pathlib import Path
from firn_projection import *
from firn_planes import surfaces
def boards():
    seen=set()
    for t,i,name,mat,k,tri,lo,hi in surfaces():
        if (t,i) in seen:continue
        axis=0 if hi[0]-lo[0]<hi[2]-lo[2] else 2
        span=2-axis
        # Reject railings, posts, small details, compound panels and deep pieces.
        size=hi-lo
        if not (.045<size[axis]<.34 and .054<size[1]<.55 and size[span]>2.):continue
        if not any(w in mat for w in ('顺纹','护壁','栗壳木','青黛栱木')):continue
        if np.ptp(tri[:,span])<.9*size[span] or np.ptp(tri[:,1])<.83*size[1]:continue
        front=tri[:,axis].mean()
        if min(abs(front-lo[axis]),abs(front-hi[axis]))>.00025:continue
        seen.add((t,i))
        if name=='104 平座·檐口压边' and abs(hi[0]-7.54)<.0001 and abs(lo[0]+7.54)<.0001:
            lo[0]-=.0007;hi[0]+=.0007
        yield t,i,name,axis,lo,hi
def bake(nodes,boards):
    pos=nodes[:,:3].view('f4')
    pitch=float(nodes[0,3]>>24)*.0001
    assert (nodes[:,3]>>24==round(pitch*1e4)).all()
    loY=pos[:,1].min();hiY=pos[:,1].max()
    used=set()
    entries=[]
    totals={}
    # When a coping overlaps its backing, the outer exposed face owns the stencil.
    for t,i,name,axis,lo,hi in sorted(boards,key=lambda w:-max(abs(w[4][w[3]]),abs(w[5][w[3]]))):
        if hi[1]<loY or lo[1]>hiY:continue
        span=2-axis
        for sign,edge in ((1,lo[axis]),(-1,hi[axis])):
            if edge*sign>=0:continue
            # The first site outside the solid. Walk a *connected* stencil
            # through the face (one receiver behind it, three buried sites).
            d=(edge-pos[:,axis])*sign
            ids=np.flatnonzero((d>=0)&(d<pitch)&(pos[:,span]>lo[span]-.5*pitch)&(pos[:,span]<hi[span]+.5*pitch)&
                (pos[:,1]>lo[1])&(pos[:,1]<hi[1]))
            if not len(ids):continue
            inward=axis+int(sign>0)
            outward=inward^1
            near=nodes[ids,8+outward]
            one=nodes[ids,8+inward]
            two=nodes[one,8+inward]
            three=nodes[two,8+inward]
            chain=np.stack([near,ids,one,two,three],axis=1)
            p=pos[chain]
            valid=(((nodes[chain,3]&3)==1).all(1)&
                (nodes[chain[:,1:],8+outward]==chain[:,:-1]).all(1)&
                (nodes[chain[:,:-1],8+inward]==chain[:,1:]).all(1)&
                (abs(sign*np.diff(p[:,:,axis])-pitch)<.00001).all(1)&
                (abs(np.diff(p[:,:,1]))<pitch*1.65).all(1)&
                (p[:,2:,1]>lo[1]+.0005).all(1)&(p[:,2,1]<hi[1]-.0002))
            for line in chain[valid]:
                if any(j in used for j in line):continue
                center=line[1]
                width=min(pos[center,span]-lo[span],hi[span]-pos[center,span])
                partial=np.clip(.5+width/pitch,0.,1.)
                if partial<.01:continue
                if width<pitch:
                    # At an end return the original rear column is visible
                    # from the side. Draw from a connected, fully internal
                    # column beyond the backing row of the next stencil.
                    lateral=span+int(pos[center,span]<.5*(lo[span]+hi[span]))
                    prev=line[-1];extension=[]
                    for step in (lateral,inward,inward):
                        k=nodes[prev,8+step]
                        if (k==prev or nodes[k,8+(step^1)]!=prev or (nodes[k,3]&3)!=1 or
                            abs(pos[k,1]-pos[prev,1])>=pitch*1.65 or not
                            ((lo[span]+.5*pitch<pos[k,span]<hi[span]-.5*pitch) and
                             lo[axis]<pos[k,axis]<hi[axis] and lo[1]<pos[k,1]<hi[1])):break
                        prev=k
                        extension.append(k)
                    if len(extension)!=3 or any(k in used for k in extension[1:]):continue
                    line[3:]=extension[1:]
                used.update(line)
                data=np.array([hi[1],d[center]/pitch,partial],'<f4').view('<u4')
                entries.append([*line,*data])
                totals[name]=totals.get(name,0)+1
    print('contacts',len(entries),totals,flush=True)
    rows=np.asarray(entries,dtype='<u4').reshape(-1,8)
    assert np.unique(rows[:,:5]).size==5*len(rows)
    return rows
def main():
    planks=list(boards())
    print('solid boards',len(planks),flush=True)
    buf=bytearray(b'JXSEAT01')
    with flight.open('rb') as f:buf.extend(f.read(40)[8:])
    count=0
    for level in range(1,5):
        nodes,_,m,_,_=roof_nodes(level)
        rows=bake(nodes,planks)
        buf.extend(struct.pack('<4I',level,len(nodes),m,len(rows)))
        buf.extend(rows.tobytes())
        count+=len(rows)
        if level==2:
            for a in rows[(rows[:,1]>=177780)&(rows[:,1]<177793)]:print(a[:5],a[5:].view('<f4'))
    assert count>0
    path=Path(__file__).resolve().parent/'bench/temp/seat-final.bin'
    if path.resolve()!=Path('E:/剑修/暴雪/R16-08/R08_14_Firn/bench/temp/seat-final.bin'):
        raise RuntimeError('Preview outside isolated working folder')
    with path.open('xb') as f:f.write(buf)
    print('total',count,len(buf))
if __name__=='__main__':main()
