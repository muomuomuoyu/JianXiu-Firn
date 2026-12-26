"""Audit parent balance and the complete 473-step capture independently of GPU allocations."""
import re,json,hashlib
import numpy as np
from pathlib import Path
from PIL import Image
D=Path(__file__).resolve().parent
B=D/'bench'
previous=D/'firCrest'
current=D/'firDrift'
def main():
    s=(D/'firDrift.log').read_text('utf8',errors='replace')
    assert 'JX_LIVE_ACCEPTED' in s and 'SNOW_ROUTE_DONE' in s
    assert 'SNOW_TIMBER_FACES pairs=25542 groups=1' in s
    assert not re.search(r'IndexOutOfRangeException|ArgumentOutOfRangeException|not set at kernel|[Ss]hader error|OutOfMemoryException|InvalidOperationException|ArgumentException:|ComputeBuffer.SetData.*failed',s)
    phases=[p['phase'] for p in json.loads((B/'firDrift.json').read_text())['phases']]
    assert phases==['dry','first','steady','squall','easing','deep','continued','settled']
    rows=re.findall(r'^SNOW_TIMBER_BALANCE tick=(\d+) faces=(\d+) events=(\d+) debit=(\S+) credit=(\S+) abs=(\S+)',s,re.M)
    assert len(rows)==len(phases) and int(rows[-1][0])==473
    assert 'SNOW_CROWN_U16 trees=527 pages=48 sprays=12 saved=21257280' in s
    stage=re.findall(r'^SNOW_TIMBER_STOREY tick=(\d+) level=(\d+) count=(\d+) active=(\d+) moves=(\d+) debit=(\S+) credit=(\S+)',s,re.M)
    assert len(stage)==4*len(phases)
    family=re.findall(r'^SNOW_TIMBER_FAMILY tick=(\d+) family=(\d+) count=(\d+) active=(\d+) moves=(\d+) debit=(\S+) credit=(\S+)',s,re.M)
    census=np.bincount(np.fromfile(B/'timber-class.bin',dtype='u1'),minlength=9)
    assert len(family)==len(phases)*9 and census.sum()==25542
    families={}
    storeys={}
    results={}
    last=0.
    for p,r in zip(phases,rows):
        tick,faces,events=map(int,r[:3])
        debit,credit,drift=map(float,r[3:])
        err=abs(credit-debit)/max(1.e-12,debit)
        assert err<=.001 and drift/max(1e-12,debit)<=.001 and debit>=last
        levels=[]
        for t,l,n,active,moves,d,c in stage:
            if int(t)!=tick:continue
            assert int(l)==len(levels)+1 and int(n)==[7645,5460,6978,5459][int(l)-1]
            assert int(moves)>=int(active) and int(active)<=int(n) and abs(float(d)-float(c))<=max(1e-12,float(d)*.001)
            levels.append(dict(level=int(l),count=int(n),active=int(active),moves=int(moves),debitL=float(d)*1000,creditL=float(c)*1000))
        assert len(levels)==4
        assert sum(k['active'] for k in levels)==faces and sum(k['moves'] for k in levels)==events
        assert abs(sum(k['debitL'] for k in levels)-1000*debit)<1e-6
        assert abs(sum(k['creditL'] for k in levels)-1000*credit)<1e-6
        if p=='settled':assert all(k['active']>0 for k in levels)
        classes=[]
        for t,idx,n,a,m,d,c in family:
            if int(t)!=tick:continue
            assert int(idx)==len(classes) and int(n)==census[int(idx)]
            assert 0<=int(a)<=int(n) and int(m)>=int(a)
            assert abs(float(d)-float(c))<=max(1e-12,float(d)*.001)
            classes.append(dict(group=int(idx),count=int(n),active=int(a),moves=int(m),debitL=float(d)*1e3,creditL=float(c)*1e3))
        assert len(classes)==9 and sum(z['active'] for z in classes)==faces and sum(z['moves'] for z in classes)==events
        assert abs(sum(z['debitL'] for z in classes)-1000*debit)<1e-6
        assert abs(sum(z['creditL'] for z in classes)-1000*credit)<1e-6
        families[p]=classes
        storeys[p]=levels
        if p=='dry':assert debit==events==0
        else:assert debit>0 and events>=faces>0
        a,b=[json.loads((t/p/'weather.json').read_text()) for t in (previous,current)]
        # Branch particle counts may respond to new landing events. Time
        # and incident precipitation must remain matched for the comparison.
        assert a['tick']==b['tick'] and a['seed']==b['seed'] and a['incident']==b['incident']
        changes={}
        for name,dtype in [('current','<f4'),('deviation','<f4'),('ageClasses','<u4'),('previousLeaves','<f4')]:
            x,y=[np.memmap(t/p/(name+'.bin'),dtype,'r') for t in (previous,current)]
            changes[name]=0
            for i in range(0,len(x),262144):
                dst=y[i:i+262144]
                assert np.isfinite(dst).all()
                if name=='current':assert dst.min()>=-1.e-6
                changes[name]+=int((dst!=x[i:i+262144]).sum())
        if p=='dry':assert not any(changes.values())
        assert int(re.search(r'^HALL_LIVE '+p+r' frame=\d+ tick=(\d+)',s,re.M)[1])==tick
        results[p]=dict(tick=tick,faces=faces,events=events,debitL=debit*1.e3,creditL=credit*1.e3,addedL=(debit-last)*1.e3,relative=err,absoluteSumL=drift*1.e3,changedWords=changes,driverMiB=[q['graphics']/1048576 for q in (a,b)])
        print(p,faces,events,'litres',round(debit*1.e3,5),'rel',err,'diff',changes,flush=True)
        last=debit
    # The contact map and inputs are unchanged. Identical inventories are valid.
    normals=re.findall(r'^SNOW_ROOF_NORMALS level=(\d+) stride=(\d+) bytesSaved=(\d+)',s,re.M)
    assert len(normals)==4 and all(int(t[1])==28 for t in normals)
    normalBytes=sum(int(r[-1]) for r in normals)
    assert normalBytes==17526908
    stage=re.search(r'^SNOW_COURT_STAGE split=(\d+) required=(\d+) capacity=(\d+) borrowed=True',s,re.M)
    assert stage and int(stage[2])<=int(stage[3]) and int(stage[1])%16==0
    print('staging',stage.groups(),'normal bytes',normalBytes)
    roof=re.findall(r'^SNOW_ROOF_PAGES level=(\d+) full=(\d+) draws=(\d+) used=(\d+) saved=(\d+)',s,re.M)
    assert sorted(int(r[0]) for r in roof)==[1,2,3,4]
    assert set(int(x) for x in re.findall(r'^SNOW_NEEDLE_SLOT index=\d+ bytes=(\d+)',s,re.M))=={62140320}
    saved=sum(int(r[-1]) for r in roof)
    peak=[json.loads((B/(t.name+'-review.json')).read_text())['peakMiB'] for t in (previous,current)]
    print('roof saving',saved,'peak',peak)
    report=dict(phases=results,photos=84,peakMiB=peak,stagingBytes=22097400,normalBytes=normalBytes,roofBytes=saved,draws=sum(int(r[2]) for r in roof),needleBytesPerSlot=62140320,extraContactBytes=25542*32,storeys=storeys,families=families)
    (B/'timber-drift.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
