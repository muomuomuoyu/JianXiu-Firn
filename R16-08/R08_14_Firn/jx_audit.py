"""Check a single completed weather run against its saved receiver maps and change of view."""
from mpm_audit import rows,read,D,np,re,json
from PIL import Image
def verify(dest=None):
    """Passing a staging directory validates the run without replacing published data."""
    publish=dest is None
    if publish:dest=D/'jxLive'
    log=dest.with_suffix('.log').read_text('utf8',errors='replace')
    assert 'SNOW_ROUTE_DONE' in log and 'SNOW_TEST_INCOMPLETE' not in log
    faces=11501563 if 'SNOW_LEAF_PAGE ' in log else 11493751
    assert f'SNOW_SYNC_READY nodes=7746300 snow={faces} ' in log and 'SNOW_ROUTE High Fidelity' in log
    assert 'SNOW_SOLID 6 charts' in log and log.count('valley=True')==8
    for err in ['not set at kernel','InvalidOperationException:','NullReferenceException:','Shader error','error CS','out of bounds']:
        assert err not in log,err
    assert not re.search(r'(?:overflow|invalid)=[1-9]',log)
    data=rows(dest/'camera.csv')
    records=rows(dest/'weather.csv')
    assert len(records)==80
    assert [r['weather'] for r in data]=='dry first steady squall easing deep continued settled'.split()
    steps=re.findall(r'^HALL_LIVE (\w+) frame=(\d+) tick=(\d+) builds=(\d+) draws=(\d+) parts=11680 air=(\d+) snow=(\d+)',log,re.M)
    assert len(steps)==len(data)
    from jx_flight import check
    flight=check(dest,log)
    outcome=[]
    for row,(p,frame,tick,builds,draws,air,snow) in zip(data,steps):
        assert row['pre']==row['post'] and p==row['weather']
        assert int(builds)>=int(tick) and int(draws)>0 and int(snow)>=faces
        if outcome:assert int(tick)>outcome[-1]['tick'] and int(draws)>outcome[-1]['draws']
        sites=dest/p/'current.bin'
        assert sites.stat().st_size==7746300*8
        arr=np.memmap(sites,'<f4','r').reshape(-1,2)
        volume=0.
        for i in range(0,len(arr),131072):
            d=arr[i:i+131072,0]
            assert np.isfinite(d).all() and d.min()>=-1.e-7
            volume+=np.sum(d,dtype='d')*.0004
        stats=read(dest/p/'weather.json')
        assert (dest/p/'air.bin').stat().st_size==36*int(air)
        assert (int(air)==0)==(p in ('dry','deep','settled'))
        shots=[r for r in records if r['phase']==p]
        assert len({r['view'] for r in shots})==10
        for r in shots:
            with Image.open(dest/(p+'-'+r['view']+'.png')) as im:
                assert im.size==(2560,1105) and max(b-a for a,b in im.getextrema()[:3])>40
        outcome.append(dict(phase=p,mm=round(stats['incident']*1000,2),particles=int(air),wind=shots[0]['wind'],
             tick=int(tick),builds=int(builds),draws=int(draws),volume=float(volume),detached=flight[len(outcome)],graphics=stats['graphics']))
    ledger={k:float(v) for k,v in rows(dest/'catchment14.budget.csv')[-1].items()}
    discrepancy=ledger['incident_m3']-ledger['exported_m3']-outcome[-1]['volume']-flight[-1]['held']
    import re as rx
    flows=rx.findall(r'^SNOW_BRIDGE .*?toTree=([0-9.]+) toHall=([0-9.]+)',log,rx.M)
    if flows:
        assert len(flows)==8
        to_tree,to_hall=map(float,flows[-1])
        discrepancy+=to_hall-to_tree
        ledger.update(tree_import_m3=to_hall,tree_export_m3=to_tree)
    relative=abs(discrepancy)/ledger['incident_m3']
    assert relative<.001 and abs(ledger['net_internal_exchange_m3'])<1e-4
    active=[int(k) for k in re.findall(r'^MPM_STEP \d+ active=(\d+)',log,re.M)]
    assert max(active)>0
    from jx_cascade import read as cascading
    impact=cascading(dest,log)
    for row,part in zip(outcome,impact):
        assert part['phase']==row['phase']
        row['cascade']=part
    report=dict(phases=outcome,ledger=ledger,sampledPeakActive=max(active),independentRelative=relative)
    if not publish:return report
    (D/'bench/jx-flight.json').write_text(json.dumps(flight,indent=2),'utf8')
    (D/'bench/jx-audit.json').write_text(json.dumps(report,indent=2),'utf8')
    viewer=D/'藏经阁雪体验收.html'
    if viewer.exists():
        html=viewer.read_text(encoding='utf8')
        old='const data='
        pos=html.index(old)+len(old)
        end=html.index(';',pos)
        json.loads(html[pos:end])
        if 'JX_LIVE_ACCEPTED' in log:
            html=html.replace('本轮成功的同步实拍早于最后两项踏步与瓦口截面调整。最新几何见整楼回放。','实时推进，在各阶段冻结库存并切换机位取图。')
        viewer.write_text(html[:pos]+json.dumps(outcome,separators=(',',':'))+html[end:],encoding='utf8')
    print('independent relative',relative,'sampled peak',max(active))
    for k in outcome:print(k['phase'],k['tick'],k['builds'],k['draws'],k['particles'],k['volume'])
if __name__=='__main__':verify()