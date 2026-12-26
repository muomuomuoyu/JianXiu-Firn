"""Compare the two accepted runs before retaining a single set of immutable state pages."""
from relay_check import *
def verify():
    old,new=D/'replayB',D/'firCandidate'
    assert old.resolve()==old and new.resolve()==new
    reports=[json.loads((B/(p.name+'-review.json')).read_text()) for p in (old,new)]
    logs=[(D/(p.name+'.log')).read_text('utf8',errors='replace') for p in (old,new)]
    assert all('JX_LIVE_ACCEPTED' in s for s in logs)
    for marker in ('SNOW_COPING_END copies=2 moved=216 stepMm=0.7','SNOW_OWNER_PAGE paired=True rows=1741661 bytes=3510540 saved=3456104',
                   'SNOW_FACADE_REUSE nodes=278493 saved=5569860'):
        assert marker in logs[1],marker
    def names(p):
        return {f.relative_to(p).as_posix() for f in p.rglob('*') if f.is_file()}
    files=names(new)
    assert files==names(old) and len(files)==161
    records={}
    for name in sorted(files):
        if name.endswith('.png'):continue
        matched=digest(old/name)==digest(new/name)
        records[name]=matched
        if not matched:print('delta',name,flush=True)
    state=[k for k in records if k.endswith(('.apic','.bin'))]
    rows=len(state)
    assert rows==56 and all(records[k] for k in state)
    allocations={}
    for phase in PHASES:
        left,right=[json.loads((p/phase/'weather.json').read_text('utf8')) for p in (old,new)]
        saved={key:left.pop(key)-right.pop(key) for key in ('graphics','memory')}
        assert left==right
        allocations[phase]=saved
    changes={}
    for key in sorted(reports[0]['files']):
        assert all(digest(p/key)==r['files'][key] for p,r in zip((old,new),reports))
        pair=[]
        for p in (old,new):
            with Image.open(p/key) as frame:
                assert frame.size==(2560,1105)
                pair.append(np.asarray(frame.convert('RGB'),dtype='i2'))
        diff=abs(pair[1]-pair[0])
        changes[key]=[round(float(diff.mean()),5),int((diff.max(2)>18).sum())]
    assert len(changes)==84
    rr=dict(allocationsSavedBytes=allocations,states=rows,matched=sum(records.values()),total=len(records),equal=records,
            captures=changes,peaks=[r['peakMiB'] for r in reports],elapsed=[r['seconds'] for r in reports])
    (B/'seat-relay.json').write_text(json.dumps(rr,indent=2))
    print('Accepted snapshots',rows,'matching files',rr['matched'],'/',rr['total'],rr['peaks'],flush=True)
if __name__=='__main__':verify()
