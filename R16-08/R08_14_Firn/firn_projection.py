"""DX11 roof mesh projection, measured contacts and all cut/crest passes.
These are mathematical silhouettes of the published triangles, not HDRP captures."""
from firn_replay import *
from contour_edge import SAMPLES,gaussian_filter1d
def roof_nodes(target=2):
    file=cells.with_suffix('.volume14')
    with file.open('rb') as f:
        magic,version,charts,sites,w,h=struct.unpack('<6I',f.read(24))
        assert magic==0x56343153 and version==4
        digest=f.read(32)
        f.seek(w*h*10,1)
        for _ in range(charts):
            level,n,m,tri,x,y,z,X,Y,Z,batches=struct.unpack('<4I6fI',f.read(44))
            f.seek(28*batches,1)
            if level==target:break
            f.seek(52*n+24*m+12*tri,1)
        assert level==target and (target!=2 or n==660904)
        off=f.tell()
    nodes=np.memmap(file,'<u4','r',offset=off,shape=(n,13))
    cuts=np.memmap(file,'<u4','r',offset=off+52*n,shape=(m,6))
    faces=np.memmap(file,'<u4','r',offset=off+52*n+24*m,shape=(tri,3))
    with (flight.parent/'Measured14.bytes').open('rb') as f:
        assert f.read(8)==b'JXWALL03' and f.read(32)==digest
        for _ in range(4):
            i,ns,ms,size,cc=struct.unpack('<5I',f.read(20))
            if i==level:break
            f.seek(32*size+64*cc,1)
        assert i==level and ns==n and ms==m
        wall=np.fromfile(f,'<u4',size*8).reshape(-1,8)
        crest=np.fromfile(f,'<u4',cc*16).reshape(-1,16)
    assert np.array_equal(cuts[wall[:,0]],wall[:,1:7])
    table=np.concatenate((cuts.ravel(),crest.ravel()))
    table[wall[:,0]*6+np.where(wall[:,4]==0xffffffff,2,5)]=wall[:,7]
    print('level',level,n,m,tri,size,cc,flush=True)
    return nodes,table,m,cc,faces
def pose(view):
    a,e,r={'outside':(-67,8,2.4),'inside':(-93,8,2.4),'drip':(-86,4,1.7),'edge':(-81,8,2.4)}[view]
    a,e=np.radians([a,e])
    f=np.array([np.sin(a)*np.cos(e),-np.sin(e),np.cos(a)*np.cos(e)])
    x=np.array([np.cos(a),0,-np.sin(a)])
    return np.array([7.7,8.33,-3.04])-f*r,np.stack([x,np.cross(f,x),f])
def supports(corrected=True):
    s=asset=D.parent/'R08_14_SnowCore/bench/edge.solid'
    with s.open('rb') as f:
        n,=struct.unpack('<I',f.read(4))
        for _ in range(n):
            num,tri,mat,kind,_,_,_,size=struct.unpack('<4i3fi',f.read(32))
            label=f.read(size).decode()
            v=np.fromfile(f,'f4',num*8).reshape(-1,8)[:,:3]
            t=np.fromfile(f,'<u4',tri*3).reshape(-1,3)
            if corrected and '退朱顺纹' in label:
                x,y,z=v.T
                cap=(abs(x)>=7.5364)&(abs(x)<=7.5401)&(y>=8.4499)&(y<=8.6201)&(np.minimum(abs(z+3.7388115),abs(z-6.3011665))<=.0671)
                v[cap,0]+=np.sign(x[cap])*.0007
            yield v,t
        assert f.tell()==s.stat().st_size
def project(v,t,view,snow):
    eye,basis=pose(view)
    x0,x1,y0,y1=SAMPLES[view]
    # Restrict to triangles in the camera frustum about the joint.
    if snow:
        active=(v[:,0]>6.8)&(v[:,0]<8.5)&(v[:,1]>7.95)&(v[:,1]<9.15)&(v[:,2]>-4.7)&(v[:,2]<-3.1)
        t=t[active[t].all(axis=1)]
        ids,inv=np.unique(t,return_inverse=True)
        v=v[ids];t=inv.reshape(-1,3)
    vcam=(v[:,:3]-eye)@basis.T
    z=vcam[:,2]
    xp,yp=(vcam[:,:2]*(552.5/np.tan(np.radians(17.)))/np.maximum(.001,z[:,None])).T
    xp+=1279.5;yp=552.-yp
    flags=(xp<x0).astype('u1')+2*(xp>=x1)+4*(yp<y0)+8*(yp>y1)
    t=t[(np.bitwise_and.reduce(flags[t],axis=1)==0)&((z>.07)[t].all(axis=1))]
    if not len(t):return np.empty((0,3,4))
    return np.stack((xp[t],yp[t],1/z[t],ids[t] if snow else np.zeros_like(t)),axis=-1)
def spans(tri,x):
    has=tri[:,:,0]>x
    active=tri[has.any(axis=1)&(~has).any(axis=1)]
    a,b=active.reshape(-1,4),active[:,[1,2,0]].reshape(-1,4)
    cross=(a[:,0]>x)^(b[:,0]>x)
    a=a[cross];b=b[cross]
    vals=a+(b-a)*((x-a[:,0])/(b[:,0]-a[:,0]))[:,None]
    vals[:,3]=np.where(a[:,0]>x,b[:,3],a[:,3])
    lo=vals[::2];hi=vals[1::2]
    flip=lo[:,1]>hi[:,1]
    lo[flip],hi[flip]=hi[flip].copy(),lo[flip].copy()
    keep=hi[:,1]-lo[:,1]>1e-8
    return lo[keep],hi[keep]
def visible(snow,solid,x,low,high):
    a,b=spans(snow,x)
    c,d=spans(solid,x)
    near=np.argsort(a[:,1])
    # Clip each projected snow triangle to the visible intervals. Depth
    # comparisons use perspective-correct inverse distance along the ray.
    best=high
    vertex=-1
    for i in near:
        start=a[i,1]
        if start>=best:break
        end=min(best,b[i,1])
        if start<low or start>=end:continue
        slope=(b[i,2]-a[i,2])/(b[i,1]-a[i,1])
        left=np.maximum(c[:,1],start)
        right=np.minimum(d[:,1],end)
        rate=(d[:,2]-c[:,2])/(d[:,1]-c[:,1])-slope
        gap=c[:,2]-a[i,2]+(start-c[:,1])*(rate+slope)
        hit=(left<right)&(np.maximum(gap+(left-start)*rate,gap+(right-start)*rate)>0)
        if hit.any():
            cross=start-gap/np.where(rate==0,1e-18,rate)
            left=np.where(rate>0,np.maximum(left,cross),left)
            right=np.where(rate<0,np.minimum(right,cross),right)
            for j in np.argsort(left):
                if hit[j] and left[j]<=start+1e-6:start=max(start,right[j])
        if start+1e-5<end:
            best=start;vertex=int(a[i,3])
    return best,vertex
def envelope(field,faces,view,reference=None):
    x0,x1,y0,y1=SAMPLES[view]
    snow=project(field,faces,view,True)
    solid=np.concatenate([project(v,t,view,False) for v,t in supports()])
    ref=reference if reference is not None else json.loads((B/'chords.json').read_text())['quick/jx-chord05-edge-deep-'+view][1]['profile']
    vals=[];ids=[]
    for x in range(x0,x1):
        y,idx=visible(snow,solid,x,y0,y1)
        vals.append(float(y));ids.append(idx)
    y=np.array(vals);err=y-ref
    length=np.r_[0,np.cumsum(np.hypot(np.diff(y),1.))]
    t=np.arange(0,length[-1])
    q=gaussian_filter1d(np.array([np.interp(t,length,a) for a in (np.arange(len(y)),y)]),1,axis=1)
    turn=np.arctan2(*np.diff(q,axis=1)[::-1])
    turn=abs(np.diff(turn[2:-2]))*180/np.pi
    peak=int(np.searchsorted(length,turn.argmax()+3))
    print(view,'max/rms',round(float(turn.max()),3),round(float((turn**2).mean()**.5),3),'vs Unity Y diff',np.round(np.percentile(err,[0,50,100]),3),'crest',x0+peak,ids[peak],np.round(field[ids[peak],:3],4),flush=True)
    return dict(peak=float(turn.max()),rms=float((turn**2).mean()**.5),unityYAbsPx=float(abs(err).mean()),xy=[x0+peak,y[peak]],ids=ids,profile=vals,ref=ref)
def evaluate(modifier=None,phase="deep",stock=flow,compare=None):
    if phase not in ("deep","first"):raise ValueError(phase)
    for _ in range(30):
        if free_mb()>2300:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for the DX11 roof')
    _,_,table,rows,domain=load()
    nodes,cuts,m,cc,faces=roof_nodes()
    n=len(nodes)
    g=Hardware()
    try:
        g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
        capacity=(n+7*m)*32
        a=allocate(g,n*4,0);b=allocate(g,max(m,n,4*cc)*4,1);output=allocate(g,capacity,2)
        points=g.buf(capacity,0)
        run,chain=compile_chain(g,n,m,rows,domain,cc,modifier)
        for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
            data=np.memmap(stock/phase/(name+'.bin'),'<u4','r')
            assert data.nbytes==stride*count
            g.input(data,slot,stride)
        run(chain)
        field=download(g,output,points,capacity).reshape(-1,8)
    finally:g.close()
    if 'trace' in sys.argv:
        k=np.arange(660904)
        xyz=nodes[:,:3].view('f4')
        for idx in [201993,201994,202186,202187,202379,202380]:
            print('neighbor',idx,xyz[idx],field[idx])
        # Trace members of the actual fan contributing to this contour.
        nearby=np.array([201802,201803,201994,201995,202187,202188])
        tri=faces[np.isin(faces,nearby).any(axis=1)]
        for idx in np.unique(tri):
            if idx>=n:print('fan',idx, (idx-n)//7,(idx-n)%7,np.round(field[idx,:3],6),field[idx,7])
        print('tris',tri,flush=True)
        focus=(abs(field[:,0]-7.5375)<.44)&(abs(field[:,1]-8.6207)<.33)&(abs(field[:,2]+3.72)<.5)
        ids=np.flatnonzero(focus)
        local=faces[focus[faces].all(axis=1)]
        np.savez(B/'temp/join.npz',p=field[ids],tri=np.searchsorted(ids,local),ids=ids)
    if 'inspect' in sys.argv:
        center=201994
        xyz=nodes[:,:3].view('f4')
        near=np.flatnonzero((abs(xyz[:,0]-xyz[center,0])<.018)&(abs(xyz[:,2]-xyz[center,2])<.018)&(abs(xyz[:,1]-xyz[center,1])<.09))
        print('mesh: id x z native_y height lift depth extra neighbor_ids')
        for idx in near:
            p=xyz[idx];q=field[idx];clr=((int(nodes[idx,3])>>16)&255)*.02
            print(idx,*np.round([p[0],p[2],p[1],q[1],clr*.001,q[7],q[1]-p[1]-q[7]],6),*nodes[idx,8:12])
        for v,t in supports():
            use=(v[t].min(axis=1)<field[center,:3]+.025).all(axis=1)&(v[t].max(axis=1)>field[center,:3]-.025).all(axis=1)
            if use.any():print('blocker',v[t[use][:2]])
    if compare is not None:return compare(field,faces,n,m)
    return {view:envelope(field,faces,view) for view in ('outside','drip','edge')}
if __name__=='__main__':
    report=evaluate()
    (B/'roof-replay.json').write_text(json.dumps(report,indent=2))