"""Bake four signed donor offsets in the unused ID bits. Does not alter the source."""
from pathlib import Path
import numpy as np, struct, shutil, argparse

def bake(root,verify):
    source=root/'Lab/Assets/StreamingAssets/Flight14.bytes'
    gallery=root.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin'
    with source.open('rb') as f, gallery.with_suffix('.bin.cells').open('rb') as c:
        magic=f.read(8)
        if magic not in (b'JXFLGT01',b'JXFLGT02'):raise ValueError('Unknown version')
        c.seek(16)
        if f.read(32)!=c.read(32):raise ValueError('Gallery receiver digest mismatch')
        level,n,m,tri,_,_,_,_,_,_,groups=struct.unpack('<4I6fI',f.read(44))
        off=84+28*groups
        if level!=0 or n==0 or off+52*n+24*m+12*tri!=source.stat().st_size:raise ValueError('Invalid flight')
    with gallery.open('rb') as f:
        version,count,faces,bodies,x,z,X,Z,_,_,grid,_=struct.unpack('<4I8f',f.read(48))
        base=48+bodies*(20+4*(8192+32))
        if base+44*count+4*faces!=gallery.stat().st_size or abs(grid-.02)>1e-7:
            raise ValueError('Incompatible bed spacing')
    bed=np.memmap(gallery,'<f4','r',offset=base,shape=(count,11))
    nodes=np.memmap(source,'<u4','r',offset=off,shape=(n,13))
    out=root/'bench/temp/new-flight.bin'
    if not verify:
        if out.resolve()!=Path('E:/剑修/暴雪/R16-08/R08_14_Firn/bench/temp/new-flight.bin'):raise ValueError(out)
        with out.open('xb') as f,source.open('rb') as src:shutil.copyfileobj(src,f)
        dst=np.memmap(out,'<u4','r+',offset=off,shape=(n,13))
    hist=np.zeros(16,dtype=np.int64)
    error=0.
    for i in range(0,n,32768):
        block=nodes[i:i+32768]
        links=block[:,4:8]
        key=links&(0xffffff if magic==b'JXFLGT01' else 0xfffff)
        if key.max()>=min(count,1<<20):raise ValueError('Cannot pack ID in 20 bits')
        if np.max(abs((links>>24).sum(axis=1).astype(int)-255))>1:raise ValueError('Need four donors')
        pos=block[:,:3].view('<f4')[:,[0,2]]
        offxz=pos[:,None,:]-bed[key,:3][:,:,[0,2]]
        if not np.isfinite(offxz).all():raise ValueError('Nonfinite coordinate')
        active=np.max(abs(offxz),axis=2)<.86*grid
        index=np.rint(offxz*2/grid).astype(np.int32)
        if np.any(np.max(abs(index),axis=2)[active]>1):raise ValueError('Unknown subcell')
        err=np.max(abs(offxz-.5*grid*index)[active],initial=0.)
        if err>2e-6:raise ValueError(('Not a half-grid contact',err))
        error=max(error,float(err))
        tag=np.where(active,5+index[:,:,0]+3*index[:,:,1],15).astype('<u4')
        hist+=np.bincount(tag.ravel(),minlength=16)
        packed=(links&0xff000000)|key|(tag<<20)
        if magic==b'JXFLGT02' and not np.array_equal(links,packed):
            raise ValueError('Stale tags')
        if not verify:dst[i:i+len(block),4:8]=packed
    if not verify:
        dst.flush()
        del dst
        with out.open('r+b') as f:f.write(b'JXFLGT02')
    print('flight',n,'donors',int(hist.sum()),'subcell',hist.tolist(),'maxResidualMicrons',round(1e6*error,4),'bytes',source.stat().st_size,'verifyOnly',verify)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('root',type=Path,help='Path to Firn working copy')
    p.add_argument('--verify-only',action='store_true')
    a=p.parse_args()
    bake(a.root.resolve(),a.verify_only)
