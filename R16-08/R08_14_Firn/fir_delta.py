"""Diff by field using the binary layouts in MaterialState14.hlsl and FieldRecord14.cs."""
from pathlib import Path
import numpy as np,json,sys
D=Path(__file__).resolve().parent
OLD=D.parent/'R08_14_Relay'
PHASES=('dry','first','steady','squall','easing','deep','continued','settled')
FIELDS=['current.bin','deviation.bin','ageClasses.bin','previousLeaves.bin','fragments.bin','fragments.bin.apic','air.bin']
def decode(file,raw):
    if file=='fragments.bin.apic':
        a=raw.reshape(-1,20)
        yield 'position_mass',a[:,:4].view('<f4')
        yield 'velocity_compaction',a[:,4:8].view('<f4')
        # pair14 packs x,z in the first word and y,w in the second.
        h=a[:,8:].view('<f2').reshape(-1,6,4)[:,:,[0,2,1,3]]
        yield 'affine',h[:,:3,:3].reshape(-1,9)
        yield 'normal',h[:,:3,3]
        yield 'elastic_minus_I',h[:,3:,:3].reshape(-1,9)
        yield 'reference_offset',h[:,3:,3]
    elif file=='fragments.bin':
        a=raw.reshape(-1,12)
        yield 'contact',a[:,:4]
        yield 'counters',a[:,4:8]
        yield 'ledger',a[:,8:].view('<f4')
    elif file=='air.bin':
        a=raw.reshape(-1,9)
        yield 'motion',a[:,:8].view('<f4')
        yield 'seed',a[:,8:9]
    elif file=='current.bin':
        yield 'depth',raw.view('<f4').reshape(-1,2)[:,:1]
        yield 'prior_depth',raw.view('<f4').reshape(-1,2)[:,1:]
    elif file=='ageClasses.bin':
        yield 'packed_depth',raw.view('<f2').reshape(-1,2)
    else:yield 'deviation',raw.view('<f4').reshape(-1,4)
def difference(a,b):
    if a.samefile(b):return {}
    if a.stat().st_size!=b.stat().st_size:return {'bytes':[a.stat().st_size,b.stat().st_size]}
    if not a.stat().st_size:return {}
    x,y=[np.memmap(f,'<u4','r') for f in (a,b)]
    stride={'fragments.bin':12,'fragments.bin.apic':20,'current.bin':2,'ageClasses.bin':1,'air.bin':9}.get(a.name,4)
    assert len(x)%stride==0
    size=stride*65536
    results={}
    for off in range(0,len(x),size):
        ax,by=x[off:off+size],y[off:off+size]
        if np.array_equal(ax,by):continue
        for (k,l),(tag,r) in zip(decode(a.name,ax),decode(a.name,by),strict=True):
            assert k==tag and l.shape==r.shape and np.isfinite(l).all() and np.isfinite(r).all()
            tp='u'+str(l.itemsize)
            diff=l.view(tp)!=r.view(tp)
            if not diff.any():continue
            summary=results.setdefault(k,dict(unequal=0,maxAbs=-1.,l1=0.))
            summary['unequal']+=int(diff.sum())
            delta=np.abs(l.astype(float)-r.astype(float))
            summary['l1']+=float(delta.sum())
            i,j=np.unravel_index(np.argmax(np.where(diff,delta,-1.)),diff.shape)
            if delta[i,j]>summary['maxAbs']:
                summary.update(maxAbs=float(delta[i,j]),row=int(i+off//stride),component=int(j),values=[float(l[i,j]),float(r[i,j])])
        if a.name=='fragments.bin.apic':
            u,v=[part.reshape(-1,20) for part in (ax,by)]
            changed=np.any(u!=v,axis=1)
            live=(u[:,3].view('<f4')>0)|(v[:,3].view('<f4')>0)
            results['differentSlots']=results.get('differentSlots',0)+int(changed.sum())
            results['liveSlots']=results.get('liveSlots',0)+int((changed&live).sum())
    return results

def snapshot(old,new):
    report={}
    for phase in PHASES:
        row={}
        for file in FIELDS:
            delta=difference(old/phase/file,new/phase/file)
            if delta:row[file]=delta
        if row:report[phase]=row
        print(phase,'different',list(row),'depth',row.get('current.bin',{}).get('depth',{}).get('maxAbs',0),flush=True)
    return report
if __name__=='__main__':
    tag=sys.argv[1]
    a,b={'prior':(OLD/'rimeCheck',OLD/'firLive'),'migration':(OLD/'firLive',D/'firLive'),'repeat':(D/'firLive',D/'replayB')}[tag]
    (D/'bench'/('delta-'+tag+'.json')).write_text(json.dumps(snapshot(a,b),indent=2))
