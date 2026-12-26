"""Read the same world transforms as Abb104, collecting actual upright roof contact boards."""
import gzip,struct,numpy as np,json
from pathlib import Path
D=Path(__file__).resolve().parent
B=D/'bench'
source=D/'Lab/Assets/Snow104V4/Abb104.bytes'
def surfaces():
    with gzip.open(source,'rb') as f:
        def word():return int.from_bytes(f.read(4),'little')
        def text():return f.read(word()).decode('utf8')
        def floats(n,w):return np.frombuffer(f.read(n*w*4),'<f4').reshape(n,w)
        assert text()=='JX104ABB/1'
        signature=text()
        for template in range(word()):
            label=text();n=word();parts=word();copies=word()
            p=floats(n,3)
            f.read(20*n)
            groups=[]
            for j in range(parts):
                key=word();kind=word();material=text();f.read(12)
                idx=np.frombuffer(f.read(4*word()),'i4').reshape(-1,3)
                groups.append((kind,material,idx))
            mats=floats(copies,16)[:,:12].reshape(-1,3,4)
            # Skip brackets and carving. Only extended upright abutments.
            if np.linalg.norm(np.ptp(p,axis=0))*np.linalg.norm(mats[:,:,:3],axis=1).max()<.47:continue
            for which,matrix in enumerate(mats):
                v=(p@matrix[:,:3].T)+matrix[:,3]
                if v[:,1].max()<3. or max(np.ptp(v[:,[0,2]],axis=0))<.42:continue
                for kind,mat,t in groups:
                    tri=v[t]
                    lo=tri.min(1);hi=tri.max(1);r=hi-lo
                    whichone=(r[:,[0,2]].min(1)<.00025)&(r[:,[0,2]].max(1)>.38)&(r[:,1]>.024)
                    for j in np.flatnonzero(whichone):
                        yield template,which,label,mat,kind,tri[j],v.min(0),v.max(0)
        assert not f.read(1)
def main():
    rows=[];stats={}
    for t,i,name,mat,k,tri,a,b in surfaces():
        low,high=tri.min(0),tri.max(0)
        if ((low-[7.50,8.61,-3.81]<np.array([.06,.06,.04])) & (high-[7.50,8.61,-3.81]>np.array([-.06,-.06,-.04]))).all():
            print(t,i,name,mat,k,np.round(low,5),np.round(high,5),flush=True)
        if '压边' in name and len([1 for x in rows if x[:2]==(t,i)])==0:print(t,i,name,a,b)
        rows.append((t,i,name,mat,int(k),tri.tolist(),a.tolist(),b.tolist()))
        stats[mat]=stats.get(mat,0)+1
    print(len(rows),sorted(stats.items(),key=lambda x:-x[1])[:9],flush=True)
    (B/'temp/uprights.json').write_text(json.dumps(rows,ensure_ascii=False),'utf8')
if __name__=='__main__':main()