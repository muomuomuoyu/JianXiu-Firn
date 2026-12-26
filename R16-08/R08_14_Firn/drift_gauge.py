"""Directional derivative at the first exposed eave from the actual DX11 output.
Indices identify observations only. No site or camera index enters the shader."""
from drift_probe import *
from firn_projection import pose
def main():
    data=np.load(B/'drift-firCrest-first.npz')
    ids,faces,nodes,fld=[data[k] for k in ('ids','faces','nodes','v')]
    region=np.linalg.norm(fld[:,:3]-np.array([7.538,8.62,-3.727]),axis=1)<.054
    active=np.unique(faces[region[faces].any(axis=1)])
    faces=np.searchsorted(active,faces[region[faces].any(axis=1)])
    ids,nodes,fld=[q[active] for q in (ids,nodes,fld)]
    views=VIEWS
    sites=[197436,199619,199620,201802,201803,201994,201995,202187,202188,202380,675247,675358,675359,675470]
    info=np.searchsorted(ids,sites)
    for k,i in zip(sites,info):
        if i>=len(ids) or ids[i]!=k:continue
        row=fld[i];p=row[:3];flags=nodes[i,3];b=nodes[i,:3].view('f4')
        projected=[]
        for v in views:
            eye,basis=pose(v)
            c=basis@(p-eye);loc=c[:2]*(552.5/np.tan(np.radians(17.)))/c[2]
            projected.extend([round(loc[0]+1279.5,2),round(552.-loc[1],2)])
        print(k,'pos',np.round(p*1e3,2),'n',np.round(row[3:6],2),'film clearance lift',(np.array([row[-1],float((flags>>16)&255)*.00002 if not flags&64 else 0.,p[1]-b[1]-row[-1]])*1e3).round(3),np.around(projected,1).tolist(),flush=True)
    # Reuse support projections for all perturbations. Clip hidden fragments
    # against the actual opaque frame before integrating the visible outline.
    fixed={v:np.concatenate([project(p,t,v,False) for p,t in supports()]) for v in views}
    def score(frame):
        ret=[]
        for v in views:
            snow=project(frame,faces,v,True)
            u={'edge':(741,764),'inside':(792,813),'outside':(708,731),'drip':(561,591)}[v]
            ix=np.arange(*u)
            top=np.array([visible(snow,fixed[v],x,*SAMPLES[v][2:])[0] for x in ix])
            length=np.r_[0,np.cumsum(np.hypot(np.diff(top),1.))]
            p=gaussian_filter1d(np.array([np.interp(np.arange(0,length[-1]),length,j) for j in (ix,top)]),1,axis=1)
            turn=abs(np.diff(np.arctan2(*np.diff(p,axis=1)[::-1])[2:-2]))*180/np.pi
            ret.extend([turn.max(),np.mean(turn**2)**.5])
        return np.array(ret)
    base=score(fld)
    print('base',base.round(2))
    for k,i in zip(sites,info):
        if i>=len(ids) or ids[i]!=k:continue
        for direction in (1,2):
            a=fld.copy();a[i,direction]+=.0005
            b=fld.copy();b[i,direction]-=.0005
            print(k,'yz'[direction-1], (score(a)-base).round(2),(score(b)-base).round(2))
if __name__=='__main__':main()
