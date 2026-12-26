"""Native conifer replay and subpixel coverage at real whorl poses.
No TAA, material or sun. Coverage only, not a Unity image or an FPS test."""
from firn_replay import *
home=D.parent/'R08_14_SnowCore'
scene=home/'climate'
out=D/'bench'
joints=D/'quick/jx-twig-whorl.bin.joints'
offsets=[0,102,366,558,750,918,1080,1212]
def camera(view):
    w=json.loads((scene/'deep/weather.json').read_text())
    target=np.array(list(w['tree'].values()))+[.54,-.35,.48]
    a,e=np.radians([view,19])
    f=np.array([np.sin(a)*np.cos(e),-np.sin(e),np.cos(a)*np.cos(e)])
    x=np.array([np.cos(a),0,-np.sin(a)])
    return target-1.34*f,np.stack([x,np.cross(f,x),f])
def replay(control=False):
    s=re.sub(r'^#pragma kernel .*','',read('CanopySnow.compute'),flags=re.M)
    if control=='axial':
        start=s.index('        // A radial blade does not grow')
        s=s[:start]+(B/'axial-control.txt').read_text('utf8')+s[s.index('        BladeVerts.Store3(v*20u',start):]
    elif control:
        start=s.index('        // A radial blade does not grow')
        s=s[:start]+s[s.index('        BladeVerts.Store3(v*20u',start):]
    slot=int((home/'bench/tree.txt').read_text())
    w=json.loads((scene/'deep/weather.json').read_text())
    wind=np.array(list(w['drift'].values()),'f4')*w['speed']
    s=s.replace('uint Count,ResetAll;','static const uint Count=86625u,ResetAll=0u;')
    s=s.replace('uint PerTree,ShowSnow,GeometricTrees,CrownPage14;','static const uint PerTree=0u,ShowSnow=1u,GeometricTrees=1u,CrownPage14=11u;')
    s=s.replace('uint FirstShoot;','static const uint FirstShoot=0u;')
    s=s.replace('uint VisibleShoots;','static const uint VisibleShoots=1320u;')
    s=s.replace('float Dt,Incoming,Clock;',f"static const float Dt=0.,Incoming=0.,Clock={w['age']:.10f};")
    s=s.replace('float2 Wind;','static const float2 Wind=float2(%.10f,%.10f);'%tuple(wind))
    s=s.replace('float3 Eye;','static const float3 Eye=float3(%.10f,%.10f,%.10f);'%tuple(camera(69)[0]))
    ins=['Trees','NearTrees','Rest','Branch','Areas','SpraySource']
    outputs=['Surface','Storage','Ejected','TwigIntake14','Remainder','ShootVerts','BladeVerts']
    for letter,names in [('t',ins),('u',outputs)]:
        for i,k in enumerate(names):
            s,num=re.subn(r'^((?:RW)?(?:ByteAddressBuffer|StructuredBuffer<\w+>) )'+k+r';',r'\1'+k+f':register({letter}{i});',s,flags=re.M)
            assert num==1,(k,num)
    g=Hardware()
    try:
        for i,(name,stride) in enumerate([('forest',16),('slot',4),('rest',12),('branch',16),('areas',4)]):
            g.input(np.array([slot],'u4') if name=='slot' else np.fromfile(scene/(name+'.bin'),'<u4'),i,stride)
        def rw(size,slot,stride=0,data=None):
            buf=g.buf(size,128,data,stride)
            desc=(U*5)(0 if stride else 39,1,0,size//(stride or 4),0 if stride else 1)
            view=g.create(8,(P,buf),(P,desc))
            call(g.c,68,None,(U,slot),(U,1),(P,C.byref(view)),(P,None))
            return buf
        n=86625
        rw(n*36*24,0)
        data=np.fromfile(scene/'deep/storage.bin','<u4')
        assert data.nbytes==n*16
        rw(n*16,1,16,data)
        rw(n*16,2,16)
        rw(n*16,3,16,np.zeros(4*n,'u4'))
        rw(n*12,4,12,np.zeros(3*n,'u4'))
        size=1344*43*32
        twig=rw(size,5)
        total=1320*1650*20
        verts=rw(total,6)
        for k,m in [('LoadBranches',(n+127)//128),('Shoots',21),('Needles',165),('FitCanopy',660),('JoinMantles14',13),('BladeCoverage14',5280)]:
            code=compile_shader(s,k,'CanopySnow.compute')
            obj=g.create(18,(P,C.c_char_p(code)),(C.c_size_t,len(code)),(P,None))
            call(g.c,69,None,(P,obj),(P,None),(U,0))
            call(g.c,41,None,(U,m),(U,1),(U,1))
            if k=='Shoots':
                g.input(download(g,twig,g.buf(size,0),size),5)
        v=download(g,verts,g.buf(total,0),total).reshape(1320,1650,5)[:,:,:3].copy()
    finally:g.close()
    assert np.isfinite(v).all()
    ref=np.fromfile(joints,'<f4').reshape(1320,66,3)
    rings=np.array(offsets)[:,None]+np.arange(0,12,4)
    axis=.5*(v[:,rings.ravel()]+v[:,rings.ravel()+2])
    diff=np.linalg.norm(ref[:,:24]-axis,axis=2)*1000
    print('axis mm',np.percentile(diff,[0,50,95,99,100]),flush=True)
    return v,diff
def sprigs():
    starts=[];tips=[]
    for base,num,twins in zip(offsets,[60,168,120,120,102,99,78,78],[10,28,20,20,16,16,12,12]):
        start=base+12
        for r in range(num//3-twins):
            count=6 if r<twins else 3
            starts.extend([start]*count)
            tips.extend(range(start+3,start+3+count))
            start+=count+3
    return np.array(starts),np.array(tips)
def coverage(base,tip):
    # Union coverage of the two rendered triangles over the last 25% of
    # a visible needle. Exactly the same set of subpixel camera phases.
    keep=np.linalg.norm(tip-base.mean(axis=1),axis=1)
    subset=np.flatnonzero((keep>=5)&(keep<=48))[::4]
    base=base[subset];tip=tip[subset]
    hist=[]
    for start in range(0,len(base),1024):
        p=tip[start:start+1024]
        q=p[:,None]+.25*(base[start:start+len(p)]-p[:,None])
        low=np.floor(np.minimum(p,q.min(axis=1)))
        box=np.ceil(np.maximum(p,q.max(axis=1))-low).astype(int)+1
        size=box[:,0]*box[:,1]
        z=np.repeat(np.arange(len(p)),size)
        at=np.arange(len(z))-np.repeat(np.cumsum(size)-size,size)
        xy=np.stack([at%box[z,0],at//box[z,0]],axis=1)+low[z]-p[z]
        def cross(x,y):return x[:,0]*y[:,1]-x[:,1]*y[:,0]
        a,b,c=(q-p[:,None]).transpose(1,0,2)[:,z]
        def owns(l,r,x):
            den=cross(l,r)
            orient=np.sign(den)
            u=cross(l,x)*orient;v=cross(x,r)*orient
            return (u>=0)&(v>=0)&(u+v<=abs(den))&(orient!=0)
        hits=[]
        for j in range(12):
            point=xy+np.array([(j+.5)/12.,((j*7)%12+.5)/12.])
            hit=owns(a,b,point)|owns(b,c,point)
            hits.append(np.bincount(z[hit],minlength=len(p)))
        hist.append(np.stack(hits,axis=1))
    h=np.vstack(hist)
    return dict(sampled=len(h),emptyFraction=float((h==0).mean()),countCv=float(h.std(axis=1).mean()/max(.0001,h.mean())),meanSamples=float(h.mean()))
def metrics(v,angle):
    eye,basis=camera(angle)
    bases,end=sprigs()
    # Restrict to individually resolvable tips inside the actual view.
    def proj(a):
        vc=(a-eye)@basis.T
        return np.concatenate([vc[...,:2]*1806.8/np.maximum(.001,vc[...,2:3]),vc[...,2:]],-1)
    tip=proj(v[:,end])
    ok=(abs(tip[:,:,0])<1260)&(abs(tip[:,:,1])<530)&(tip[:,:,2]>.20)
    shoot,idx=np.where(ok)
    tip=tip[ok,:2]
    base=proj(v[shoot[:,None],bases[idx,None]+np.arange(3)])[:,:,:2]
    sideId=(end[idx]-bases[idx]-3)%3
    base=base[np.arange(len(idx))[:,None],(sideId[:,None]+np.arange(3))%3]
    spine=tip-base.mean(axis=1)
    length=np.linalg.norm(spine,axis=1)
    valid=length>4.
    side=spine[:,::-1]*[1,-1]/np.maximum(.001,length[:,None])
    width=np.ptp((base*side[:,None]).sum(2),axis=1)[valid]
    tipWidth=width*.25
    return dict(coverage=coverage(base,tip),angle=angle,n=int(valid.sum()),medianLengthPx=float(np.median(length[valid])),medianQuarterWidthPx=float(np.median(tipWidth)),
                subpixelQuarter=int((tipWidth<1).sum()),belowHalfQuarter=int((tipWidth<.5).sum()))
if __name__=='__main__':
    for _ in range(25):
        if free_mb()>2050:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for twig geometry check')
    report={}
    for name in ('control','axial','updated'):
        v,diff=replay(False if name=='updated' else name)
        assert diff.max()<.01
        if name=='control':
            old=v
        else:
            assert np.array_equal(old[:,1344:],v[:,1344:])
            roots,tips=sprigs()
            assert np.array_equal(old[:,tips],v[:,tips])
        report[name]={'axisMaxMm':float(diff.max()),'views':[metrics(v,a) for a in [54,69,84,38,103]]}
        for item in report[name]['views']:print(name,item['angle'],item['medianQuarterWidthPx'],item['coverage'],flush=True)
    (out/'twig-geometry.json').write_text(json.dumps(report,indent=2))
