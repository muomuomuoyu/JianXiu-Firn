"""Audit parent balance and the complete 473-step capture independently of GPU allocations."""
import re,json,hashlib
import numpy as np
from pathlib import Path
from PIL import Image
D=Path(__file__).resolve().parent
B=D/'bench'
previous=D/'firCandidate'
current=D/'firCoupled'
def main():
    s=(D/'firCoupled.log').read_text('utf8',errors='replace')
    assert 'JX_LIVE_ACCEPTED' in s and 'SNOW_ROUTE_DONE' in s
    assert 'SNOW_TIMBER_FACES pairs=1472 groups=2' in s
    assert not re.search(r'IndexOutOfRangeException|ArgumentOutOfRangeException|not set at kernel|[Ss]hader error|OutOfMemoryException|InvalidOperationException|ArgumentException:|ComputeBuffer.SetData.*failed',s)
    phases=[p['phase'] for p in json.loads((B/'firCoupled.json').read_text())['phases']]
    assert phases==['dry','first','steady','squall','easing','deep','continued','settled']
    rows=re.findall(r'^SNOW_TIMBER_BALANCE tick=(\d+) faces=(\d+) events=(\d+) debit=(\S+) credit=(\S+) abs=(\S+)',s,re.M)
    assert len(rows)==len(phases) and int(rows[-1][0])==473
    results={}
    last=0.
    for p,r in zip(phases,rows):
        tick,faces,events=map(int,r[:3])
        debit,credit,drift=map(float,r[3:])
        err=abs(credit-debit)/max(1.e-12,debit)
        assert err<=.001 and drift/max(1e-12,debit)<=.001 and debit>=last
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
    assert any(q['changedWords']['deviation'] for q in results.values())
    roof=re.findall(r'^SNOW_ROOF_PAGES level=(\d+) full=(\d+) draws=(\d+) used=(\d+) saved=(\d+)',s,re.M)
    assert sorted(int(r[0]) for r in roof)==[1,2,3,4]
    assert set(int(x) for x in re.findall(r'^SNOW_NEEDLE_SLOT index=\d+ bytes=(\d+)',s,re.M))=={62140320}
    saved=sum(int(r[-1]) for r in roof)
    peak=[json.loads((B/(t.name+'-review.json')).read_text())['peakMiB'] for t in (previous,current)]
    print('roof saving',saved,'peak',peak)
    report=dict(phases=results,photos=84,peakMiB=peak,roofBytes=saved,draws=sum(int(r[2]) for r in roof),needleBytesPerSlot=8712000,extraContactBytes=1472*32)
    (B/'timber-live.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
