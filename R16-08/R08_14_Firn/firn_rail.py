from pathlib import Path
import numpy as np,json,struct
D=Path(__file__).resolve().parent
P=D.parent/'R08_14_Firn'
flight=P/'Lab/Assets/StreamingAssets/Flight14.bytes'
cells=P.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin.cells'
with flight.open('rb') as f:
    magic=f.read(8)
    assert magic in (b'JXFLGT01',b'JXFLGT02')
    digest=f.read(32)
    level,n,m,tri,x,y,z,X,Y,Z,batches=struct.unpack('<4I6fI',f.read(44))
    off=f.tell()+28*batches
with cells.open('rb') as f:
    f.read(8)
    count,rows=struct.unpack('<II',f.read(8))
    assert f.read(32)==digest and count==7746300 and rows*16==27866576
    ids=np.fromfile(f,'<u4',rows)
# Collect each run independently of the GPU. Same decoded four donors
# for both branches, so only BankFlight can account for the difference.
v=np.memmap(flight,'<u4','r',offset=off,shape=(n,13))
cuts=np.memmap(flight,'<u4','r',offset=off+52*n,shape=(m,6))
x,y,z=v[:,:3].view('f4').T
kind=v[:,3]&3
dx=(v[:,3]>>24)*.0001
a=v[:,8:12]
k=np.arange(n)
names=v[:,4:8]&0xfffff
w=(v[:,4:8]>>24).astype('f4')

path=cells.with_suffix('')
with path.open('rb') as f:
    version,count,faces,bodies,x0,z0,X0,Z0,_,_,grid,_=struct.unpack('<4I8f',f.read(48))
    start=48+bodies*(20+4*(8192+32))
g=np.memmap(path,'<f4','r',offset=start,shape=(count,11))
place=np.stack([x,z],1)
def s(l,h,t):
    b=((t-l)/(h-l)).clip(0,1)
    return b*b*(3-2*b)
def sample(phase):
    root=P/'firCandidate'/phase
    mix=json.loads((root/'weather.json').read_text())['blend']
    q=np.memmap(root/'current.bin','<f4','r').reshape(-1,2)[names]
    val=(q[:,:,1]*(1-mix)+q[:,:,0]*mix).clip(0,None)
    for j in range(4):
        r=np.searchsorted(ids,names[:,j]).clip(0,rows-1)
        of=np.rint((place-g[names[:,j],:3][:,[0,2]])*100)*.5
        use=np.flatnonzero((names[:,j]==ids[r])&(np.max(abs(of),1)<=.5))
        leaf=np.memmap(root/'deviation.bin','<f4','r').reshape(-1,4)[r[use]]*mix+np.memmap(root/'previousLeaves.bin','<f4','r').reshape(-1,4)[r[use]]*(1-mix)
        u,t=(.5+2*of[use]).clip(0,1).T
        e=(1-t)*((1-u)*leaf[:,0]+u*leaf[:,1])+t*((1-u)*leaf[:,2]+u*leaf[:,3])
        e*=(1-s(.38,.86,abs(of[use]).max(1)))*(.66-.34*s(.011,.082,val[use,j]))
        val[use,j]=np.maximum(val[use,j]+e,0)
    return (w*val).sum(1)/w.sum(1).clip(1,None)
def diffuse(d,step):
    diff=np.zeros_like(d)
    for j in range(4):
        b=a[:,j];c=a[b,j];e=a[c,j] if step==4 else b;f=a[e,j]
        ok=(b!=k)&(c!=b)&((step==2)|((e!=c)&(f!=e)))
        z=d[f];dh=y[f]-y
        pack=np.minimum(z,d)
        hi=np.maximum(z,d)
        low=np.where(dh>0,d,z);bar=abs(dh)
        ridge=np.maximum.reduce([y[c],y[b],y[e]])-np.maximum(y,y[f]) if step==4 else y[b]-np.maximum(y,y[f])
        contact=(1+(s(0,.027,low-bar+.012)-1)*s(.022,.076,bar))*(1-s(.009,.051,ridge-pack))
        diff+=np.clip(.217*(z-d+dh*s(.003,.051,pack)),-.225*d,.225*z)*s(.002,.047,hi)*contact*ok
    return d+diff
def relax(d):
    assert set(np.unique(kind))=={0,2}
    diff=np.zeros_like(d)
    for j in range(4):
        b=a[:,j];dh=y[b]-y;z=d[b]
        diff+=np.clip(.17*(z-d+dh*s(.004,.065,np.minimum(z,d))),-.218*d,.218*z)*(1+(s(-.012,.025,np.where(dh>0,d,z)-abs(dh))-1)*s(.021,.055,abs(dh)))*(.4+.6*s(.0008,.029,np.maximum(z,d)))
    return d+diff
starts=np.flatnonzero(a[:,2]==k)
seq=[starts]
for _ in range(311):seq.append(a[seq[-1],3])
seq=np.array(seq).T
end=np.argmax(seq[:,1:]==seq[:,:-1],axis=1)
print(n,len(starts),np.unique(end,return_counts=True),np.unique(dx))
def scan(d):
    pooled=d.copy()
    for col,t in zip(seq,end):
        col=col[:t+1];rise=np.diff(y[col]);ns=len(col)
        risers=np.flatnonzero(rise>.072)+1
        if rise.size==0 or rise.min()<-.02 or rise.max()>.255 or len(risers)<3 or not(.15<=dx[col[0]]*ns/len(risers)<=.63):continue
        first,last=risers[0],risers[-1];dist=np.arange(ns)
        wet=np.where(kind[col]==2,s(.015,.125,np.minimum(dist,ns-1-dist)*dx[col[0]]),1)
        mean=(d[col]*wet).sum()/wet.sum()
        relief=(rise[risers[1:]-1]*np.diff(risers)).sum()
        donate=(dist>=last)*(1-s(.19,.54,(dist-last)*dx[col[0]]))
        donors=(wet*donate).sum();need=max(0,.5*relief/(last-first)+.003-mean)
        mobile=max(0,mean-.014)*s(.031,.062,mean)
        moved=min(mobile*donors,need*(last-first)) if kind[col[-1]]==2 and ns>last+8 else 0
        target=mean-moved/max(.0001,donors)*donate+((dist>=first)&(dist<last))*moved/(last-first)
        pooled[col]=d[col]+(target-d[col])*s(.011,.034,np.array(d[col].mean()))*wet
    return pooled

def across(i,j):return (i!=j)&(kind[i]==0)&(kind[j]==0)&(abs(y[i]-y[j])<.003)
def bank(d,modern):
    result=d.copy()
    valid=across(k,a[:,1])&(a[a[:,1],0]==k)
    left=across(k,a[:,0])&(a[a[:,0],1]==k)
    starts=np.flatnonzero((kind==0)&~left);starts=starts[np.argsort(starts)]
    ends=np.flatnonzero((kind==0)&~valid)
    assert len(starts)==len(ends) and np.all(ends>=starts) and np.all((a[valid,1]-k[valid])==1)
    paid=0.;error=[]; active=0; films=0
    for i,j in zip(starts,ends):
        if j-i<3:continue
        pos=i
        rise=0.;it=pos
        for _ in range(72):
            nxt=a[it,3]
            if nxt==it or (modern and a[nxt,2]!=it):break
            rise=y[nxt]-y[pos]
            if abs(rise)>.018:break
            it=nxt
        if rise<.072 or rise>.255:continue
        row=np.arange(i,j+1)
        if not modern:
            if min(d[row])<=.003:continue
            groups=[row]
        else:
            if np.all(d[row]>.0007):groups=[row]
            else:
                wet=(d[row]>.0007)
                groups=[g for g in np.split(row,np.flatnonzero(np.diff(wet))+1) if d[g[0]]>.0007]
        for g in groups:
            if len(g)<4:continue
            s0=d[g]
            mean=s0.mean()
            full=s(.22,.47,mean/rise)
            narrow=rise*2/11
            mobility=s(.5,.94,(mean-.003)/narrow) if modern else full
            if mobility==0:continue
            target=min(mean*.992,.5*rise+.0025 if not modern else (.003+narrow)*(1-full)+(.5*rise+.0025)*full)
            p=s(.0007,.0022,s0) if modern else np.ones_like(s0)
            surplus=np.maximum(0,s0-target).sum()
            need=(np.maximum(0,target-s0)*p).sum()
            transfer=min(surplus,need)*mobility
            if transfer<=1e-7:continue
            result[g]=s0+(target-s0)*np.where(s0>target,transfer/surplus,p*(transfer/need))
            assert np.min(result[g])>0
            error.append(abs(result[g].astype('f8').sum()-s0.astype('f8').sum())/s0.astype('f8').sum())
            paid+=transfer*.1
            active+=1
    assert np.array_equal(result[d<=.0007],d[d<=.0007])
    assert max(error,default=0)<.001
    assert np.isfinite(result).all() and np.min(result)>=0
    print('new' if modern else 'old','wet runs',active,'transferred L',round(float(paid),4),'maxRel',max(error,default=0),'delta L',round(float((result-d).sum(dtype='f8')*.1),7))
    return result
def inspect(phase):
    print(phase)
    d=diffuse(diffuse(sample(phase),4),2)
    for _ in range(4):d=relax(d)
    b=scan(d)
    o=bank(b,False);r=bank(b,True)
    p=abs(o-r)
    print('change max mm',round(float(1000*max(p)),3),'changed',np.sum(p>1e-6),'out of',len(r))
    loc=np.flatnonzero((kind==0)&(x>6.2)&(x<7.19)&(y[a[:,3]]-y>.072)&(z>-8.5))
    inspect=loc.reshape(-1,len(np.unique(x[loc])))
    assert np.all(np.diff(x[inspect],axis=1)>.009)
    ids=[inspect]
    for _ in range(33):ids.append(a[ids[-1],2])
    ids=np.array(ids)
    if phase in ('first','deep'):assert np.array_equal(o,r)
    if phase=='steady':
        assert np.sum(o[ids].mean(0)<.023)>0
        assert np.sum(r[ids].mean(0)<.023)==0
    for C in (o,r):
        mean=C[ids].mean(0)
        print('avg per tread outer m,mm',np.round(mean.mean(1)*1e3,1),'below 23mm',np.sum(mean<.023),'of',mean.size)
if __name__=='__main__':
    for p in ('steady','first','deep'):inspect(p)
