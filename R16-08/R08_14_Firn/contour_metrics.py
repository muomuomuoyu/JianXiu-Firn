"""Project the same surveyed foot onto two cameras. Read native pixels, no enhanced captures."""
from relay_look import *
from scipy.ndimage import map_coordinates
def project(points,view):
    yaw,pitch,x,y,z=(25,32,3.65,.68,-7.18) if view=='steps' else (-24,21,6.26,.42,-8.30)
    a,b=np.deg2rad([yaw,pitch])
    f=np.array([np.sin(a)*np.cos(b),-np.sin(b),np.cos(a)*np.cos(b)])
    r=np.array([np.cos(a),0.,-np.sin(a)])
    q=points-[x,y,z]+5.25*f
    return q@np.array([r,-np.cross(f,r)]).T/(q@f)[:,None]*(552.5/np.tan(np.deg2rad(17)))+[1279.5,552.]
def toe(data,root,phase,view):
    m=(abs(data[:,2]+8.66)<.004)&(data[:,0]>=3.595)&(data[:,0]<5.795)
    p=project(data[m,:3],view)
    p=p[(p[:,1]>88)&(p[:,1]<1017)&(p[:,0]>5)&(p[:,0]<2555)]
    if not len(p):return {}
    path=root+('/quick/jx-apron-steps-'+phase+'-'+view if not view.startswith('hall') else '/firLive/'+phase+'-steps')
    img=read(path)
    t=np.arange(-80,81)
    values=map_coordinates(img,[p[:,1,None]+t,p[:,0,None]+t*0],order=1,mode='nearest')
    line=values.mean(0)
    # Use a wide band so moving the line by a few pixels cannot erase it from this audit.
    center=line[28:-28]
    return dict(n=len(p),minPosition=int(np.argmin(center)-52),range=float(np.ptp(center)),ramp4=float(abs(center[4:]-center[:-4]).max()/4),
                outerRamp4=float(abs(line[4:]-line[:-4]).max()/4),gradient=float(abs(np.diff(center)).max()),curvature=float(np.max(abs(.5*(center[:-18]+center[18:])-center[9:-9]))))
def landing():
    results={}
    for phase in ('deep','settled','first'):
        saved=D/'bench'/('apron-'+phase+'.bin.profile')
        points=D/'bench'/('foot-points-'+phase+'.npy')
        if saved.exists():
            g=np.fromfile(saved,'<f4').reshape(-1,8)
            use=(abs(g[:,2]+8.66)<.004)&(g[:,0]>=3.595)&(g[:,0]<5.795)
            np.save(points,g[use])
        else:
            g=np.load(points,allow_pickle=False)
        m=(abs(g[:,2]+8.66)<.004)&(g[:,0]>=3.595)&(g[:,0]<5.795)
        for v in ('steps','toe'):
            r=[toe(g,folder,phase,v) for folder in (OLD,'.')]
            results[phase+'-'+v]=r
            print(phase,v,[[round(row[k],3) for k in ('n','minPosition','range','ramp4','outerRamp4','curvature')] for row in r])
        if all((D/f/'firLive'/(phase+'-steps.png')).exists() for f in (OLD,'.')):
            import functools
            r=[]
            for folder in (OLD,'.'):
                path=folder+'/firLive/'+phase+'-steps'
                p=project(g[m,:3],'steps')
                p=p[(p[:,1]>88)&(p[:,1]<1017)&(p[:,0]>5)&(p[:,0]<2555)]
                t=np.arange(-80,81)
                line=map_coordinates(read(path),[p[:,1,None]+t,p[:,0,None]+t*0],order=1,mode='nearest').mean(0)
                c=line[28:-28]
                r.append(dict(n=len(p),range=float(np.ptp(c)),ramp4=float(abs(c[4:]-c[:-4]).max()/4),
                              curvature=float(np.max(abs(.5*(c[:-18]+c[18:])-c[9:-9])))))
            results[phase+'-hall']=r
            print('hall',phase,r)
    (D/'bench/landing.json').write_text(json.dumps(results,indent=2))
if __name__=='__main__':
    landing()
    main()
    if (D/'bench/rime-edge.raw').exists():
        from contact_trace import trace
        trace()
