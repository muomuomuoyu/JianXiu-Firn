from firn_weather_mesh import *
import firn_projection as pr
def getfield(field,faces,n,m):
    faces=patched(faces,n,m)
    c=field[201994]
    mask=np.max(abs(field[:,:3]-c[:3]),axis=1)<.25
    faces=faces[mask[faces].all(axis=1)]
    ids,inv=np.unique(faces,return_inverse=True)
    np.savez(B/'diag-field.npz',p=field[ids],faces=inv.reshape(-1,3),ids=ids)
def probe():
    data=np.load(B/'diag-field.npz')
    ids,p,f=(data[k] for k in ('ids','p','faces'))
    aim=[201801,201802,201803,201994,201995,202187,202380]
    idx=np.searchsorted(ids,aim)
    views=['edge','drip','outside','inside']
    obstacles={v:np.concatenate([project(q,t,v,False) for q,t in supports()]) for v in views}
    def show(point,faces,tag):
        metrics=[]
        for v in views:
            x,X,y,Y=SAMPLES[v]
            ice=project(point,faces,v,True)
            row=np.array([visible(ice,obstacles[v],i,y,Y)[0] for i in range(x,X)])
            length=np.r_[0,np.cumsum(np.hypot(np.diff(row),1.))]
            t=np.arange(0,length[-1])
            q=gaussian_filter1d(np.array([np.interp(t,length,a) for a in (np.arange(len(row)),row)]),1,axis=1)
            turn=abs(np.diff(np.arctan2(*np.diff(q,axis=1)[::-1])[2:-2]))*180/np.pi
            metrics.append(round(float(turn.max()),2))
        print(tag,metrics,flush=True)
    print('ids',list(zip(aim,idx)),flush=True)
    for direction in ([0,1,0],[1,0,-1],[1,0,1]):
        for step in (0,-.4,-.8,-1.,.4,.8):
            pp=p.copy()
            pp[idx[3],:3]+=np.array(direction)*step*.001
            show(pp,f,str(direction)+' '+str(step))
    for select in ([3,5],[0,3],[2,3],[1,3],[3,4],[1,2]):
        for transfer in (.4,.8,1.1):
            pp=p.copy()
            pp[idx[select[0]],1]-=transfer*.001
            pp[idx[select[1]],1]+=transfer*.001
            show(pp,f,str(select)+' '+str(transfer))
if __name__=='__main__':
    if 'raw' in sys.argv:evaluate(phase='first',stock=D/'firCoupled',compare=getfield)
    probe()