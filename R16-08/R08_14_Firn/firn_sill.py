from firn_projection import *
def inspect():
    root=cells.with_suffix('.facade')
    with root.open('rb') as f:
        tag,n,t,building,faces,boxes=struct.unpack('<6I',f.read(24))
        f.seek(56+36*boxes)
        data=np.fromfile(f,'f4',n*10).reshape(-1,10)
        tri=np.fromfile(f,'u4',t*3).reshape(-1,3)
    print(hex(tag),n,t,building,faces)
    p=data[tri[:faces],:3]
    q=np.array([7.5,8.608,-3.81])
    sel=((p.min(1)-q<.052)&(q-p.max(1)<.052)).all(1)
    print('faces near timber',sel.sum())
    print(np.round(p[sel][:4],4))
    a=np.fromfile(B/'apron-deep.bin','f4').reshape(-1,2200,4)
    for i in range(10,26):print(i,np.round(a[34,i],6),np.round(a[35,i],5))
    r=np.fromfile(B/'rime-toe.raw','f4').reshape(-1,13)
    for i in r[(abs(r[:,2]-1647)<8)&(r[:,3]>713)&(r[:,3]<748)][:8]:print('vertex',i[:2].view('i4'),np.round(i[2:8],4),np.round(i[11:],5))
    for k in (34,36):
        print('side',k,'non-empty',np.count_nonzero(a[k,:,0]),np.unique(np.round(abs(a[k,:,0]),3))[:20])
if __name__=='__main__':inspect()