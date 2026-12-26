"""Compare the audit sink against an independent complete capture, before retiring temporary pages."""
from relay_check import D,B,PHASES,FIELDS,rows,digest,re,json
def compare():
    slots=['firCoupled','firMeter']
    reports=[json.loads((B/(s+'-review.json')).read_text()) for s in slots]
    journals=[(D/(s+'.log')).read_text('utf8',errors='replace') for s in slots]
    for r,log in zip(reports,journals):
        assert r['cameraMatches']==8 and len(r['files'])==84
        assert 'SNOW_ROUTE_DONE' in log and 'JX_LIVE_ACCEPTED' in log
    traces=[rows(B/(s+'-commit.csv')) for s in slots]
    stats=[]
    for data,r in zip(traces,reports):
        end=float(data[-1]['seconds'])
        peak=max(int(t['unityPrivateMiB']) for t in data)
        assert peak==r['peakMiB']
        stats.append(dict(peak=peak,exitPeak=max(int(t['unityPrivateMiB']) for t in data if float(t['seconds'])>=end-4),
            beforeExit=max(int(t['unityPrivateMiB']) for t in data if float(t['seconds'])<end-4),
            seconds=end,reserve=r['minCommitMiB'],interval=r['maxInterval']))
    result=dict(slots=slots,stats=stats,sameFrames=sum(reports[1]['files'][k]==h for k,h in reports[0]['files'].items()))
    def lines(s):
        return [re.findall(r'^'+s+r'.*',j,re.M) for j in journals]
    for pattern in ('SNOW_TIMBER_BALANCE','MPM_STEP ','HALL_LIVE '):
        a,b=lines(pattern)
        assert a and a==b,pattern
    result.update(matchedLedger=True,matchedMpm=True,matchedTicks=True)
    table={}
    for leaf in [phase+'/'+k for phase in PHASES for k in FIELDS]+['camera.csv','weather.csv','canopy.csv','canopy.fall.csv']:
        a,b=[digest(D/name/leaf) for name in slots]
        assert a==b,leaf
        table[leaf]=a
    result['stockFiles']=len(table)-4
    for p in sorted((D/slots[0]).glob('catchment14*')):
        q=D/slots[1]/p.name
        a,b=digest(p),digest(q)
        assert a==b,p.name
        table[p.name]=a
    result['auditFiles']=len(table)-60
    assert result['auditFiles']==9 and result['stockFiles']==56
    print(result,flush=True)
    result['identicalSHA256']=table
    (B/'meter-result.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':compare()