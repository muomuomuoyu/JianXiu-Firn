"""Independent, streaming checks of committed weather snapshots and two launches."""
import json,re,csv,hashlib,sys
from pathlib import Path
from PIL import Image
import numpy as np
from fir_delta import D,OLD,PHASES,FIELDS,snapshot
B=D/'bench'
if not __debug__:raise SystemExit('Run with checks enabled')
def rows(p):
    with p.open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
def digest(path,h=None):
    h=h if h is not None else hashlib.sha256()
    with path.open('rb') as f:
        while piece:=f.read(1048576):h.update(piece)
    return h.hexdigest()
def result(name):
    folder=D/name
    log=(D/(name+'.log')).read_text('utf8',errors='replace')
    rep=json.loads((B/(name+'.json')).read_text())
    assert 'JX_LIVE_ACCEPTED' in log and 'SNOW_ROUTE_DONE' in log
    assert 'SNOW_ROUTE High Fidelity NVIDIA GeForce RTX 4060 Laptop GPU 2560x1105' in log
    assert not re.search('Shader error|SNOW_TEST_INCOMPLETE|not set at kernel|error CS|NullReferenceException|OutOfMemoryException|out of bounds',log,re.I)
    phase=rep['phases']
    assert [z['phase'] for z in phase]==list(PHASES) and phase[-1]['tick']==473
    assert len(re.findall(r'^HALL_LIVE .* parts=11680 .* snow=18514637',log,re.M))==8
    cols=np.array(re.findall(r'^RELAY_INDEX16 nx=(\d+) nz=(\d+) tiles=(\d+) tris=(\d+) bytesSaved=(\d+)',log,re.M),dtype='i8')
    assert cols.shape==(28,5)
    assert np.all(cols[:,3]==(cols[:,0]-1)*(cols[:,1]-1)*2) and cols[:,3].sum()==4421120
    assert cols[:,2].sum()==1560 and cols[:,4].sum()==26526720
    # Compare every rendered tile with the former global index grid.
    for nx,nz,count,tri,_ in np.unique(cols,axis=0):
        total=faces=0
        for z in range(0,nz-1,40):
            for x in range(0,nx-1,40):
                zz,xx=np.mgrid[z:min(z+40,nz-1),x:min(x+40,nx-1)]
                original=(xx+zz*nx).ravel()[:,None]+[0,nx,1,1,nx,nx+1]
                offset=x+z*nx
                relative=(xx-x+(zz-z)*nx).ravel()[:,None]+[0,nx,1,1,nx,nx+1]
                assert relative.max()<65535 and relative.min()>=0
                assert np.array_equal(relative.astype('u2').astype('i8')+offset,original)
                total+=1;faces+=2*xx.size
        assert total==count and faces==tri
    assert 'RELAY_UNUSED_ROOF bytesSaved=35200000' in log
    assets=int(re.search(r'RELAY_INPUTS finishedBytes=(\d+)',log)[1])
    trace=rows(B/(name+'-commit.csv'))
    samples=[int(q['unityPrivateMiB']) for q in trace]
    assert max(samples)==rep['peakPrivateMiB']
    assert rep['minCommitMiB']>=3584
    assert max(rep['independentRelative'],rep['coupled']['combinedRelativeError'])<=.001
    state=rows(folder/'camera.csv')
    assert [q['weather'] for q in state]==list(PHASES)
    for t in state:
        h=hashlib.sha256()
        for f in ('current.bin','ageClasses.bin','deviation.bin','previousLeaves.bin'):
            digest(folder/t['weather']/f,h)
        assert t['pre']==t['post']==h.hexdigest().upper()
    shots=rows(folder/'weather.csv')
    assert len(shots)==len(set((r['phase'],r['view']) for r in shots))==80
    images={}
    for r in shots:
        p=folder/(r['phase']+'-'+r['view']+'.png')
        with Image.open(p) as frame:
            assert frame.size==(2560,1105)
            frame.verify()
        images[p.name]=digest(p)
    for p in (folder/'bridge').glob('*.png'):
        with Image.open(p) as frame:assert frame.size==(2560,1105)
        images['bridge/'+p.name]=digest(p)
    assert len(images)==84
    rr=dict(peakMiB=max(samples),minCommitMiB=rep['minCommitMiB'],seconds=rep['elapsedS'],
        peakAt=trace[samples.index(max(samples))]['seconds'],maxInterval=round(max(np.diff([float(q['seconds']) for q in trace])),2),
        releasedInputs=assets,omittedAtlas=35200000,omittedIndices=int(cols[:,4].sum()),
        ledger=rep['independentRelative'],coupled=rep['coupled']['combinedRelativeError'],
        cameraMatches=8,searchException='SearchDatabase+<EnumerateAll>' in log,
        phases=[dict(weather=i['phase'],mm=i['mm'],tick=i['tick'],particles=i['particles'],stored_m3=i['volume']) for i in phase],
        files=images)
    print(name,{k:v for k,v in rr.items() if k not in ('files','phases')},flush=True)
    (B/(name+'-review.json')).write_text(json.dumps(rr,indent=2))
    return rr
def repeat():
    a,b=D/'firLive',D/'replayB'
    output={}
    for file in ('camera.csv','weather.csv','canopy.csv','canopy.fall.csv','catchment14.budget.csv'):
        output[file]=rows(a/file)==rows(b/file)
    diff=snapshot(a,b)
    (B/'delta-repeat.json').write_text(json.dumps(diff,indent=2))
    for file in FIELDS:
        output[file]=sum(file not in diff.get(name,{}) for name in PHASES)
    output['identicalFiles']=sum(output[k] for k in FIELDS)
    def steps(folder):
        log=folder.with_suffix('.log').read_text('utf8',errors='replace')
        return dict((int(row.split()[1]),row) for row in re.findall('^MPM_STEP .*',log,re.M))
    x,y=steps(a),steps(b)
    assert x and x.keys()==y.keys()
    output['changedStepSamples']=[i for i in x if x[i]!=y[i]]
    output['identicalPhysics']=not diff and output['camera.csv'] and output['weather.csv']
    print(json.dumps(output),flush=True)
    (B/'repeat.json').write_text(json.dumps(output,indent=2))
if __name__=='__main__':
    result(sys.argv[1])
    if sys.argv[1]=='replayB':repeat()
