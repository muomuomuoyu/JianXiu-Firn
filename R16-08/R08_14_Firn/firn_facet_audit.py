"""Independent facet geometry witness and class-wise one-step replays.
Transfers reported here are distinct probes, never an accumulated ledger.
Usage: python firn_facet_audit.py firSplice
"""
from firn_facets import D,F,asset,bed,model,source,ASSETS,FAMILY,BASE_COUNT,base,digest,keys
import numpy as np, struct,json,sys,hashlib
V=D if D!=F else F/'bench'
W=D if D!=F else ASSETS

def supports(t,xyz,triangle):
    # Solve the barycentric 2x2 directly in world coordinates. Independent
    # of the projection raster and broad-phase implementation in the bake.
    a=t[triangle]
    assert np.all((triangle>=0)&(triangle<len(t)))
    edge0=a[:,1]-a[:,0];edge1=a[:,2]-a[:,0]
    normal=np.cross(edge0,edge1);normal/=np.linalg.norm(normal,axis=1)[:,None]
    assert (normal[:,1]>.15).all()
    lhs=np.stack([edge0[:,[0,2]],edge1[:,[0,2]]],axis=2)
    uv=np.linalg.solve(lhs,(xyz-a[:,0])[:,[0,2],None])[:,:,0]
    assert (uv>-.0002).all() and (uv.sum(1)<1.0002).all()
    point=a[:,0]+uv[:,0,None]*edge0+uv[:,1,None]*edge1
    err=abs(point[:,1]-xyz[:,1])
    assert (err<.000151).all()
    return normal,err.max()

def verify(ref):
    folder=F/ref
    assert folder.parent.resolve()==F.resolve() and folder.is_dir()
    meta=json.loads((V/'timber-facets.json').read_text('utf8'))
    assert meta['family']==FAMILY and meta['base']==BASE_COUNT
    for name in ['TimberFlux14.bytes','timber-map.bin','timber-class.bin','timber-proof.bin']:
        assert digest(((W if name=='TimberFlux14.bytes' else V)/name).read_bytes())==meta['sha256'][name]
    with source.open('rb') as f:
        assert (hashlib.file_digest(f,'sha256').hexdigest() if hasattr(hashlib,'file_digest') else digest(f.read()))==meta['abb104Sha256']
    b=bed();g=(W/'TimberFlux14.bytes').read_bytes()
    g0,m0,wet=base()
    n=meta['edges'];offset=BASE_COUNT
    assert struct.unpack_from('<4I',g,40)==(len(b),1,n,n)
    assert g[:40]==g0[:40] and g[56:len(g0)]==g0[56:] and (V/'timber-map.bin').read_bytes()[:len(m0)]==m0
    table=np.frombuffer(g,'<u4',offset=56).reshape(n,4)
    i,j=table[:,:2].T;h,w=table[:,2:].copy().view('<f4').T
    assert len(np.unique(table[:,:2]))==2*n and max(i.max(),j.max())<len(b)
    assert not np.isin(keys(i[offset:],j[offset:]),wet).any()
    assert np.isfinite(w).all() and np.isfinite(h).all() and w.min()>0 and w.max()<=1
    lv,t,c,tag=np.fromfile(V/'timber-map.bin','<u2').reshape(n,4).T
    fam=np.fromfile(V/'timber-class.bin','u1').reshape(n)
    assert not fam[:offset].any() and np.all(fam[offset:]>0) and fam.max()<len(FAMILY)
    u,v=b[i],b[j]
    di=(u[:,7:].copy().view('i4')==j[:,None])
    dj=(v[:,7:].copy().view('i4')==i[:,None])
    assert (di.sum(1)==1).all() and (di==dj[:,[1,0,3,2]]).all()
    distance=np.linalg.norm(u[:,[0,2]]-v[:,[0,2]],axis=1)
    assert abs(distance-.02).max()<.00001
    assert (abs(u[:,1]-v[:,1])<.034).all()
    assert ((h-np.maximum(u[:,1],v[:,1]))>.00119).all()
    assert (h[offset:]<=np.minimum(u[:,1]+u[:,3],v[:,1]+v[:,3])[offset:]+1e-6).all()
    assert (u[offset:,1]>v[offset:,1]).all() and (tag[offset:]==2).all()
    proof=np.fromfile(V/'timber-proof.bin',dtype=[('donor','<i4'),('other','<i4'),('width','u1')])
    assert len(proof)==n-offset
    mask=proof['width'];assert np.all((mask&4)!=0)
    width=np.unpackbits(mask[:,None],axis=1).sum(1)/5.
    verified=0;worst=0.
    for a,z,label,mat,group,tri in model():
        k=np.flatnonzero((t[offset:]==a)&(c[offset:]==z))
        if not len(k):continue
        row=k+offset
        assert np.all(fam[row]==FAMILY.index(group))
        n1,err=supports(tri,u[row,:3],proof['donor'][k])
        worst=max(worst,err)
        folds=proof['other'][k]>=0
        ratio=np.ones(len(row))
        if folds.any():
            n2,err=supports(tri,v[row[folds],:3],proof['other'][k[folds]])
            worst=max(worst,err)
            ratio[folds]=np.linalg.norm(np.cross(n1[folds],n2),axis=1)
        assert np.max(abs(ratio*width[k]-w[row]))<1e-6
        verified+=len(row)
    assert verified==n-offset
    summary=dict(input=ref,scope='isolated one-step parent flux with each measured stock',
                 proofChecked=verified,maxHeightErrorMm=worst*1000.,edges=n,
                 distinctEndpoints=2*n,independentGroups=1,phases={})
    for phase in ('dry','first','steady','squall','easing','deep','continued','settled','dryReceiver','thickSource','frozen','full'):
        control=phase in ('dryReceiver','thickSource','frozen','full')
        sub=folder/('first' if control else phase)
        raw=np.memmap(sub/'current.bin','<f4','r').reshape(-1,2)
        a,p=raw[i].copy().T
        r=raw[j,0].copy()
        age=np.memmap(sub/'ageClasses.bin','<f2','r').reshape(-1,2)[i,0].astype('f4')
        if phase in ('dryReceiver','thickSource'):
            a[:]=np.minimum(.006 if phase=='dryReceiver' else .012,u[:,3]);r[:]=0.;p[:]=0.;age[:]=0.
        if phase=='frozen':age[:]=1.
        if phase=='full':r[:]=v[:,3]
        bonded=np.maximum(age,.0012)
        available=np.minimum(a,h-u[:,1])-bonded
        room=np.minimum(v[:,3],h-v[:,1])-r
        head=np.minimum(h,u[:,1]+a)-v[:,1]-r
        loose=np.minimum(np.maximum(0.,a-p),np.maximum(0.,head)*.5)
        release=np.maximum(loose,np.maximum(0.,head-.61*distance)*.21)
        move=np.minimum(room,np.minimum(available,release)*w)
        move[move<1.e-7]=0.
        debit=a-(a-move);credit=r+debit-r
        active=(debit>0)&(credit>0)
        assert np.all(a[active]-debit[active]>=bonded[active]-1.e-7)
        assert np.all(r[active]+credit[active]<=v[active,3]+1.e-7)
        if phase in ('dry','frozen','full'):assert not active.any()
        if phase=='thickSource':assert active.all()
        def account(k):
            d,s=[float(x[k].sum(dtype='d')*.4) for x in (debit,credit)]
            return dict(size=int(k.sum()),events=int((active&k).sum()),debitL=d,creditL=s,
                        relative=abs(d-s)/max(1e-12,d))
        total=account(lv>0);assert total['relative']<.001
        classes={name:account(fam==f) for f,name in enumerate(FAMILY)}
        levels={level:account(lv==level) for level in range(1,5)}
        assert sum(o['events'] for o in classes.values())==total['events']
        assert sum(o['events'] for o in levels.values())==total['events']
        summary['phases'][phase]=dict(**total,byClass=classes,byStorey=levels)
        print(phase,total['events'],{k:v['events'] for k,v in classes.items() if v['size']},flush=True)
    (V/('timber-facet-check-'+ref+'.json')).write_text(json.dumps(summary,indent=2))
    print('verified',verified,'worst support error mm',worst*1.e3)
if __name__=='__main__':verify(sys.argv[1] if len(sys.argv)>1 else 'firSplice')
