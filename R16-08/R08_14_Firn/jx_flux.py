"""Check both open-system balances, then cancel all internal transfers.
Flux terms come from the GPU counters. Inventory comes from the live
building buffer, canopy readback and independent forest ledgers.
"""
from pathlib import Path
import csv,json,re
from PIL import Image
D=Path(__file__).parent
def read(name):return json.loads((D/'bench'/name).read_text('utf-8-sig'))
def audit(dest=None,samples=None,start_ns=0,*,compute_only=False):
    if dest is None:
        dest=D/'jxLive'
        samples=read('jx-audit.json')
    elif samples is None:
        raise ValueError('Staged runs require their own receiver audit')
    def rows(name):
        with (dest/name).open(encoding='utf-8-sig') as f:return list(csv.DictReader(f))
    log=dest.with_suffix('.log').read_text('utf8',errors='replace')
    assert all(v not in log for v in ('YAML Parsing error','could not be parsed','Shader error','not set at kernel','InvalidOperationException:'))
    crown=rows('canopy.csv');floor=rows('canopy.fall.csv')
    report=[]
    for phase,b,c in zip(samples['phases'],crown,floor,strict=True):
        assert phase['phase']==b['stage']==c['stage']
        mass=phase['cascade']['tree'];link=phase['cascade']['bridge']
        received=link['toTree']
        delivered=link['toHall']
        assert link['elevated']<=link['upper']<=delivered
        pending=mass['pending']
        # The canopy capture register includes impacts that have already
        # been consumed, but not impacts pending for the next physical tick.
        intercepted=float(b['capture_m3'])-(float(c['recaptured_m3'])+received-pending)
        left=float(b['retained_m3'])+pending+sum(float(c[k+'_m3']) for k in ('ground','flying','export','queued'))
        forest=intercepted+received-delivered-left
        assert abs(forest)<.00015+.00001*intercepted,(b['stage'],forest)
        assert abs(float(c['toHall_m3'])-delivered)<2e-9
        report.append(dict(phase=b['stage'],directTree=intercepted,treeStockAndExits=left,
            residual=forest,queued=float(c['queued_m3']),pending=pending,**link))
    ledger=samples['ledger']
    incoming=ledger['incident_m3']+intercepted
    final=phase['volume']+phase['detached']['held']+ledger['exported_m3']+left
    error=abs(incoming-final)/incoming
    assert error<.001 and samples['independentRelative']<.001
    assert min(link[k] for k in ('toTree','elevated','split','hallSeats','boughSeats'))>0.
    assert max(r['queued'] for r in report)<.00001
    if compute_only:assert 'SNOW_CLIMATE_ONLY 7746300' in log and 'SNOW_ROUTE_DONE' in log
    for stage in (() if compute_only else ('squall','settled')):
        for angle in ('side','whorl'):
            photo=dest/'bridge'/(stage+'-'+angle+'.png')
            assert photo.stat().st_mtime_ns>start_ns,photo
            with Image.open(photo) as im:
                assert im.size==(2560,1105) and max(b-a for a,b in im.getextrema()[:3])>60
    result=dict(series=report,totalInput=incoming,finalStockAndExits=final,combinedRelativeError=error)
    print(report[-1]);print('coupled residual',incoming-final,'relative',error)
    return result
if __name__=='__main__':
    (D/'bench'/'jx-flux.json').write_text(json.dumps(audit(),indent=2),encoding='utf8')
