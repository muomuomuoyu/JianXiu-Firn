"""Locate the timber-side apex independently of the outer roll measurement."""
from firn_projection import *
import firn_projection as f
from PIL import Image
def sample(field,faces,view):
    if view!='outside':return
    nodes,cuts,m,cc,_=roof_nodes()
    n=len(nodes)
    SAMPLES[view]=(596,754,285,416)
    snow=project(field,faces,view,True)
    solid=np.concatenate([project(v,t,view,False) for v,t in supports()])
    raw=np.array(Image.open(D/'quick'/('jx-zlook-edge-'+phase+'-outside.png')).convert('RGB'))
    def pose_at(x):
        y,idx=visible(snow,solid,x,285,416)
        if idx<0:return [x,y,idx,0]
        pix=raw[288:420,x,:].astype(float)
        valid=(pix.min(1)>124)&((pix[:,0]-pix[:,2])<30)
        t=np.flatnonzero(valid)
        py=(288+t[0] if len(t) else -1)
        return [x,y,idx,int(py)]
    data=[pose_at(x) for x in range(596,754)]
    print(phase,'first peak',min(data[:61],key=lambda t:t[1]))
    for x,y,i,py in data:
        if i<0 or (x%5 and not 643<=x<=658):continue
        print(x,round(y,2),py,i,np.round(field[i,:3],5),np.round(field[i,6:8],5),'dir',-1 if i<n else (i-n)%7)
    a=np.array([i for x,y,i,py in data if 643<=x<=657 and i>=0])
    if not len(a):return
    ctr=np.median(field[a,:3],axis=0)
    crop=(np.abs(field[:,:3]-ctr)<np.array([.25,.25,.32])).all(1)
    ids=np.flatnonzero(crop)
    print('center',ctr,'ids',len(ids))
    selected=ids[ids<n]
    np.savez(B/'temp'/('notch-'+phase+'.npz'),ids=ids,field=field[ids],faces=faces[crop[faces].all(1)],nodes=nodes[selected],data=np.array(data),ctr=ctr,snow=snow,solid=solid)
    for i in np.unique(a):
        if i>=n:print('cut',i,cuts[((i-n)//7)*6:((i-n)//7+1)*6])
        else:print('vertex',i,nodes[i,:3].view('f4'),nodes[i,8:12],np.round(field[nodes[i,8:12],1],5))
    for v,tris in supports():
        x=v[tris]
        keep=((x.min(1)-ctr<.028)&(ctr-x.max(1)<.028)).all(1)
        if keep.any():print('near support',np.round(x[keep][:1],4))
if __name__=='__main__':
    f.envelope=sample
    for phase in sys.argv[1:] or ['first','deep']:f.evaluate(phase=phase)
