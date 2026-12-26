"""Identify the triangles that touch the oblique wall in the actual native camera."""
import firn_projection as f
from firn_projection import *
from PIL import Image
def pixels(phase):
    im=np.asarray(Image.open(D/'quick'/('jx-zlook-edge-'+phase+'-outside.png')).convert('RGB')).astype('f4')
    x=np.arange(532,595)
    signal=(im[:,:,0]-im[:,:,2])[:,x]
    mask=signal[308:408]>28
    z=407-mask[::-1].argmax(0)
    assert np.min(z)>309 and np.max(z)<406
    a=np.arange(len(x))
    y=z+(signal[z,a]-28)/(signal[z,a]-signal[z+1,a])
    return x,y
def gather(v,t,snow):
    eye,basis=pose('outside')
    vv=(v[:,:3].astype('f8')-eye)@basis.T
    z=vv[:,2]
    xp,yp=(vv[:,:2]*(552.5/np.tan(np.radians(17.)))/np.maximum(.001,z[:,None])).T
    xp+=1279.5;yp=552.-yp
    flags=(xp<526).astype('u1')+2*(xp>=602)+4*(yp<294)+8*(yp>414)
    out=[]
    for k in range(0,len(t),131072):
        part=t[k:k+131072]
        part=part[(np.bitwise_and.reduce(flags[part],axis=1)==0)&((z>.07)[part].all(axis=1))]
        if len(part):out.append(np.stack((xp[part],yp[part],1/z[part],part if snow else np.zeros_like(part)),axis=-1))
    return np.concatenate(out) if out else np.empty((0,3,4))
def trace(field,faces,view):
    if view!='outside':return
    nodes=roof_nodes()[0];n=len(nodes)
    x,y=pixels('deep')
    snow=gather(field,faces,True)
    solid=np.concatenate([gather(v,t,False) for v,t in supports()])
    print('triangles',len(snow),len(solid),flush=True)
    data=[]
    for xi,yi in zip(x,y):
        a,b=spans(snow,xi);u,v=spans(solid,xi)
        def front(a,b,yy):
            ids=np.flatnonzero((a[:,1]<=yy)&(b[:,1]>yy))
            if not len(ids):return -1,0
            depth=a[ids,2]+(yy-a[ids,1])*(b[ids,2]-a[ids,2])/(b[ids,1]-a[ids,1])
            return int(a[ids[depth.argmax()],3]),float(depth.max())
        def hit(yy):
            idx,d=front(a,b,yy);w,s=front(u,v,yy)
            return idx,d,s
        row=np.arange(yi-8,yi+10,.125)
        q=[hit(r) for r in row]
        j=next((k for k,(i,d,s) in enumerate(q) if d>s),None)
        if j==None:continue
        idx,d,s=q[j]
        if xi%5==0:print(xi,round(yi,2),round(row[j],2),idx,np.round(field[idx,:3],4),np.round(field[idx,6:],5),round(1./s if s else 0.,4),flush=True)
        data.append([int(xi),float(yi),float(row[j]),idx])
    print('valid',len(data),'mae',np.mean([abs(a-b) for _,a,b,_ in data]),flush=True)
    if data:
        ids=np.asarray([r[3] for r in data])
        mid=field[ids[len(ids)//2],:3]
        use=(np.linalg.norm(field[:,:3]-mid,axis=1)<.25)
        actual=np.flatnonzero(use)
        sel=faces[use[faces].all(axis=1)]
        print('mid',mid,'n',len(actual),'faces',len(sel),'fan',sum(ids>=n),flush=True)
        sids=ids[ids<n]
        for j in np.unique(sids)[::max(1,len(np.unique(sids))//6)]:
            near=nodes[j,8:12]
            print('bed',j,np.round(nodes[j,:3].view('f4'),5),nodes[j,3]&3,near,np.round(field[near,1],4),np.round(field[near,7],4))
    (B/'timber-hit.json').write_text(json.dumps(data))
if __name__=='__main__':
    f.envelope=trace
    f.evaluate()
