from firn_projection import *
from firn_planes import source
import gzip
def templates():
    with gzip.open(source,'rb') as f:
        def word():return int.from_bytes(f.read(4),'little')
        def txt():return f.read(word()).decode('utf8')
        def floats(n,w):return np.frombuffer(f.read(n*w*4),'<f4').reshape(n,w)
        assert txt()=='JX104ABB/1'
        signature=txt()
        for t in range(word()):
            name=txt();n=word();parts=word();copies=word()
            p=floats(n,3)
            f.read(20*n)
            materials=[]
            for j in range(parts):
                key=word();kind=word();material=txt();f.read(12)
                idx=np.frombuffer(f.read(4*word()),'i4').reshape(-1,3)
                materials.append(material)
            mats=floats(copies,16)[:,:12].reshape(-1,3,4)
            if '平座' not in name:continue
            yield t,name,n,p,materials,mats
def bench():
    with (D.parent/'R08_14_SnowCore/bench/edge.solid').open('rb') as f:
        n,=struct.unpack('<I',f.read(4))
        for group in range(n):
            num,tri,mat,kind,_,_,_,size=struct.unpack('<4i3fi',f.read(32))
            label=f.read(size).decode()
            v=np.fromfile(f,'f4',num*8).reshape(-1,8)[:,:3]
            t=np.fromfile(f,'<u4',tri*3).reshape(-1,3)
            if group in (3,13):
                k=13514 if group==3 else 719
                print(group,label,v[t[k]],flush=True)
                yield group,label,v,t
def main():
    blocks=list(bench())
    for i,name,n,p,labels,mats in templates():
        if np.ptp(p,axis=0).max()<8:continue
        print(i,name,n,labels,np.round(p.min(0),5),np.round(p.max(0),5))
        for mat in mats:
            pos=p@mat[:,:3].T+mat[:,3]
            print(' world',np.round(pos.min(0),5),np.round(pos.max(0),5))
            for j,label,v,t in blocks:
                if label not in labels:continue
                idx=abs(v-[7.54,8.61,-3.69])
                ids=(idx<np.array([.008,.24,.14])).all(axis=1)
                if ids.sum()==0:continue
                a=np.linalg.norm(v[ids,None]-pos[None],axis=-1).min(1)
                print(j,label,'matches',(a<.00001).sum(),len(a))
if __name__=='__main__':main()
