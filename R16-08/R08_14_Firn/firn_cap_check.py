from firn_caps import *
def verify():
    pos=[]
    for i,name,n,p,labels,mats in templates():
        if name!='104 平座·檐口压边':continue
        for mat in mats:pos.append(p@mat[:,:3].T+mat[:,3])
    pos=np.concatenate(pos)
    v=next(v for j,label,v,t in bench() if j==3)
    x,y,z=v.T
    chosen=(abs(x)>=7.5364)&(abs(x)<=7.5401)&(y>=8.4499)&(y<=8.6201)&(np.minimum(abs(z+3.7388115),abs(z-6.3011665))<=.0671)
    ids=np.flatnonzero(chosen)
    subset=v[ids]
    a=np.linalg.norm(subset[:,None]-pos[None],axis=-1).min(1)
    print('survey',len(ids),'true contact',sum(a<1e-5),np.unique(subset[a>1e-5],axis=0),flush=True)
if __name__=='__main__':verify()
