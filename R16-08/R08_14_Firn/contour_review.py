"""Acceptance checks on untouched HDRP frames, independently of job scheduling order."""
from pathlib import Path
from PIL import Image
import hashlib, re, json, shutil
from fir_delta import PHASES,D
if not __debug__:raise SystemExit('Checks required')
def digest(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
B=D/'bench'
def run():
    keep=B/'relief-court.log'
    src=keep if keep.is_file() else D/'jxFocus.log'
    log=src.read_text('utf8',errors='replace')
    checks=['HALL14 FULL 11680 11501563','CORE14 DONE','SNOW_COURT_SURVEY ground=1256456 raised=','SNOW_COURT sites=','SNOW_SURVEY_PROBE slots=','SNOW_TIMBER_SHARE templates=']
    for key in checks:assert key in log,key
    specs=[('edge','edge drip'),('steps','wide steps toe oblique eave'),('post','corner post')]
    req={('jx-hall-'+region+'-'+phase+'-'+camera) for region,views in specs for phase in PHASES for camera in views.split()}
    actual=re.findall(r'^CORE14 FRAME (\S+) ',log,re.M)
    assert sorted(req)==sorted(actual) and len(req)==72
    order=[]
    for tag in actual:
        phase=tag.split('-')[3]
        if not order or order[-1]!=phase:order.append(phase)
    loaded=re.findall(r'^MPM14 REPLAY (.+) \d+',log,re.M)
    assert [Path(p).name for p in loaded]==order
    assert len(loaded)==log.count('JOINT_FIXED ') and set(order)==set(PHASES)
    assert all(Path(p).resolve().parent==(D.parent/'R08_14_Flow/jxLive').resolve() for p in loaded)
    shots={}
    for tag in sorted(req):
        p=D/'quick'/(tag+'.png')
        j=json.loads(p.with_suffix('.json').read_text('utf8'))
        assert j['lab']=='hall' and j['visible'] and j['mode']=='mpmLive14' and j['triangles']>10000 and j['phase']==tag.split('-')[3]
        with Image.open(p) as frame:
            assert frame.size==(2560,1105)
            frame.verify()
        shots[tag]=digest(p)
    logs=[src,B/'bond-apron.log',B/'bond-eave.log',B/'rime-probe-edge.log',D/'core.log']
    if (D/'firLive.log').is_file():logs.append(D/'firLive.log')
    for p in logs:
        content=p.read_text('utf-8',errors='replace')
        assert '[Indexing] Starting Initial Indexing for Assets' in content and 'CONTOUR_EDIT_READY index=True' in content,p
        assert not re.search('ArgumentOutOfRangeException|SNOW_TEST_INCOMPLETE|not set at kernel|Shader error|error CS|NullReferenceException|OutOfMemoryException|out of bounds',content,re.I),p
    index=digest(D/'Lab/UserSettings/Search.index')
    assert index=='88443ab2f8377dd2b8fd3068c9f631bbbf99efDde5c2f01bc19b96190f241b6d'.lower()
    if src!=keep:shutil.copyfile(src,keep)
    metrics=re.search('min free commit MiB (\\d+) peak private MiB (\\d+)',(D/'contour-hall.log').read_text('utf8',errors='replace'))
    assert metrics
    result=dict(replays=len(order),views=len(shots),minAvailableMiB=int(metrics[1]),peakPrivateMiB=int(metrics[2]),searchIndex=index,logs=[p.name for p in logs],captures=shots)
    print({k:v for k,v in result.items() if k!='captures'})
    (B/'hall-verified.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':run()