"""Independent CPU control of physical links and one finite-volume step on archived weather states.
For run-time totals use the editor's actual GPU ledger, not the sum of these separate probes.
"""
from firn_timber_bake import D,F,asset,bed,np,struct,json
from hashlib import sha256
import sys
def verify():
    out=D if D!=F else F/'bench'
    binary=(D if D!=F else F/'Lab/Assets/StreamingAssets')/'TimberFlux14.bytes'
    reference=sys.argv[1] if len(sys.argv)>1 else 'firSplice'
    with binary.open('rb') as f,asset.with_suffix('.bin.cells').open('rb') as g:
        assert f.read(8)==b'JXWOOD01' and f.read(32)==g.read(48)[16:]
        sites,groups,n=struct.unpack('<3I',f.read(12))
        sizes=np.fromfile(f,'<u4',groups)
        table=np.fromfile(f,'<u4').reshape(n,4)
        assert sizes.sum()==n and 0<groups<=8
    for lane in np.split(table[:,:2],sizes.cumsum()[:-1]):assert np.unique(lane).size==lane.size
    i,j=table[:,:2].T
    assert len(np.intersect1d(i,j))==0
    m=np.fromfile(out/'timber-map.bin','<u2').reshape(n,4)
    h,w=table[:,2:].copy().view('f4').T
    b=bed()
    assert len(b)==sites and np.max(np.r_[i,j])<sites
    assert 0<w.min()<=w.max()<=1
    assert np.unique(table[:,:2],axis=0).shape[0]==n
    _,inv=np.unique(i,return_inverse=True)
    assert np.bincount(inv.ravel(),weights=w).max()<=1.00001
    u=b[i];v=b[j]
    di=(u[:,7:11].copy().view('i4')==j[:,None])
    dj=(v[:,7:11].copy().view('i4')==i[:,None])
    assert np.all((di.sum(1)==1)&(dj.sum(1)==1)) and (di==dj[:,[1,0,3,2]]).all()
    dist=np.linalg.norm(u[:,[0,2]]-v[:,[0,2]],axis=1)
    assert abs(dist-.02).max()<.00001 and abs(u[:,1]-v[:,1]).max()<.034
    assert ((h-np.maximum(u[:,1],v[:,1]))>.00119).all()
    soffit=m[:,3]==3
    assert (abs(u[soffit,1]+u[soffit,3]-h[soffit])<=.00065).all()
    cap=m[:,3]==2
    assert (u[cap,1]>v[cap,1]).all() and (h[cap]<=np.minimum(u[cap,1]+u[cap,3],v[cap,1]+v[cap,3])+1e-6).all()
    data=dict(input=reference,edges=n,lanes=sizes.tolist(),sha256=sha256(binary.read_bytes()).hexdigest(),
              uniqueEndpoints=len(np.unique(table[:,:2])),maxElevationDeltaMm=float(abs(u[:,1]-v[:,1]).max()*1e3),
              peakSpacingErrorMm=float(abs(dist-.02).max()*1e3),levels={})
    for lv in range(1,5):
        ids=m[:,0]==lv
        assert ids.any()
        data['levels'][lv]=dict(edges=int(ids.sum()),templates=np.unique(m[ids,1]).tolist(),
              instances=len(np.unique(m[ids,1:3],axis=0)),byType=dict(zip(('side','top','under'),np.bincount(m[ids,3],minlength=4)[1:].tolist())),phases={})
    family=np.fromfile(out/'timber-class.bin','u1')
    assert len(family)==n and family.max()<=8
    data['families']={int(k):dict(edges=int((family==k).sum()),phases={}) for k in np.unique(family)}
    for phase in ('dry','first','steady','squall','easing','deep','continued','settled','dryReceiver','thickSource','frozen','full'):
        control=phase in ('dryReceiver','thickSource','frozen','full')
        base=F/reference/('first' if control else phase)
        raw=np.memmap(base/'current.bin','<f4','r').reshape(-1,2)
        a,p=raw[i].copy().T
        r=raw[j,0].copy()
        age=np.memmap(base/'ageClasses.bin','<f2','r').reshape(-1,2)[i,0].astype('f4')
        if phase in ('dryReceiver','thickSource'):
            a[:]=np.minimum(.006 if phase=='dryReceiver' else .012,u[:,3])
            p[:]=0;r[:]=0;age[:]=0.
        if phase=='frozen':age[:]=1.
        if phase=='full':r[:]=v[:,3]
        floor=np.maximum(age,.0012)
        available=np.minimum(a,h-u[:,1])-floor
        room=np.minimum(v[:,3],h-v[:,1])-r
        head=np.minimum(h,u[:,1]+a)-v[:,1]-r
        fresh=np.minimum(np.maximum(0.,a-p),np.maximum(0.,head)*.5)
        release=np.maximum(fresh,np.maximum(0.,head-.61*dist)*.21)
        move=np.minimum(room,np.minimum(available,release)*w)
        move[move<1.e-7]=0.
        debit=a-(a-move);credit=r+debit-r
        active=(debit>0)&(credit>0)
        assert np.all(a[active]-debit[active]>=floor[active]-1.e-7)
        assert np.all(r[active]+credit[active]<=v[active,3]+1.e-7)
        totals=[]
        groups=[(data['levels'][lv],m[:,0]==lv,False) for lv in range(1,5)]
        groups.extend((entry,family==int(k),True) for k,entry in data['families'].items())
        for entry,mask,perFamily in groups:
            valid=mask&active
            d,c=[float(f[valid].sum(dtype='d')*.4) for f in (debit,credit)]
            err=abs(d-c)/max(1e-12,d)
            assert err<.001
            if phase in ('dry','frozen','full'):assert d==c==0.
            # Classify the first limiting term of the finite-volume update.
            # Keep lower-priority constraints out of earlier counts so each
            # contact appears once, including dormant contacts under soffits.
            remaining=mask.copy()
            reasons={}
            for name,condition in (
                ('sourceThin',a<=.0012),
                ('bondedOrLowCeiling',available<=0.),
                ('receiverFull',room<=0.),
                ('noDownhillHead',head<=0.),
                ('withinRepose',release<=0.),
                ('subThreshold',~active),
                ('moved',active)):
                reasons[name]=int((remaining&condition).sum())
                remaining&=~condition
            assert not remaining.any() and reasons['moved']==int(valid.sum())
            entry['phases'][phase]=dict(events=int(valid.sum()),debitL=d,creditL=c,relative=err,
                limitingTerm=reasons,maxSourceMm=float(a[mask].max())*1000,medianSourceMm=round(float(np.median(a[mask]))*1000,4),
                medianTargetMm=round(float(np.median(r[mask]))*1000,4),
                medianStepMm=round(float(np.median((v[:,1]-u[:,1])[mask]))*1000,4))
            if not perFamily:totals.append((int(valid.sum()),round(d,7)))
        print(phase,totals,flush=True)
    for r in data['levels'].values():
        assert any(v['events'] for k,v in r['phases'].items() if k not in ('dryReceiver','thickSource','frozen','full'))
        assert r['phases']['thickSource']['events']>=r['phases']['dryReceiver']['events']
    target={'firSplice':'crest-timber.json','firCrest':'crest-timber-current.json'}[reference]
    (out/target).write_text(json.dumps(data,indent=2))
    print(data['sha256'])
if __name__=='__main__':verify()