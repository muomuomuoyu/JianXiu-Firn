"""Unfitted obliques. Compare geometric silhouettes after clipping by the measured timber."""
import firn_projection as f
from firn_projection import *
from firn_adhesion import scan
angles=[(-78.,5.,2.05),(-74.,10.,2.4),(-70.,7.,2.65),(-83.,6.,1.95),(-85.,9.,2.55),(-80.,12.,2.35)]
def eye(view):
    a,e,r=view
    a,e=np.radians([a,e])
    fwd=np.array([np.sin(a)*np.cos(e),-np.sin(e),np.cos(a)*np.cos(e)])
    x=np.array([np.cos(a),0,-np.sin(a)])
    return np.array([7.7,8.33,-3.04])-fwd*r,np.stack([x,np.cross(fwd,x),fwd])
def analyze(field,faces,view):
    x0,x1,y0,y1=SAMPLES[view]
    snow=project(field,faces,view,True)
    solid=f.project(None,None,view,False)
    profile=[visible(snow,solid,x,y0,y1) for x in range(x0,x1)]
    y=np.array([a for a,_ in profile])
    length=np.r_[0,np.cumsum(np.hypot(np.diff(y),1.))]
    t=np.arange(0,length[-1])
    q=gaussian_filter1d(np.array([np.interp(t,length,a) for a in (np.arange(len(y)),y)]),1,axis=1)
    turn=abs(np.diff(np.arctan2(*np.diff(q,axis=1)[::-1])[2:-2]))*180/np.pi
    return dict(peak=float(turn.max()),rms=float((turn**2).mean()**.5),profile=y.tolist(),
                missed=int(np.sum(y>=y1)),width=len(y))
def main():
    f.pose=eye
    for v in angles:
        p,basis=eye(v)
        x,y,z=basis@(np.array([7.5375,8.6196,-3.72])-p)
        x0,y0=np.rint([1279.5,552]+np.array([x,-y])*552.5/np.tan(np.radians(17.))/z).astype(int)
        SAMPLES[v]=(x0-23,x0+24,y0-48,y0+64)
    configs=[(.085,.48,.00245,0.),(.10,.29,.00135,1.)]
    if 'split' in sys.argv:
        import firn_adhesion as fscan
        import firn_split
        fscan.modify=firn_split.modify
        configs=[(0.,.48,.00245,.085),(.65,.29,.00135,.1)]
    if 'production' in sys.argv:
        # Keep the actual channel gate, including both ends of a second-hop
        # spill. Project production geometry without injecting trial code.
        def all_views(field,faces,view):
            if view!='outside':return
            original=f.project
            try:
                for v in angles:
                    solid=np.concatenate([project(pts,tri,v,False) for pts,tri in supports()])
                    f.project=lambda pts,tri,key,snow: solid
                    report[str(v)]=analyze(field,faces,v)
                    print(v,report[str(v)]['peak'],report[str(v)]['rms'],flush=True)
            finally:f.project=original
        report={}
        f.envelope=all_views
        f.evaluate()
        (B/'roof-obliques-native.json').write_text(json.dumps(report,indent=2))
        return
    result=scan((angles,configs,analyze))
    report={}
    for v in angles:
        data=[result[str(c)][v] for c in configs]
        report[str(v)]=data
        print(v,[(r['missed'],round(r['peak'],3),round(r['rms'],3)) for r in data])
    (B/('roof-obliques-split.json' if 'split' in sys.argv else 'roof-obliques.json')).write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
