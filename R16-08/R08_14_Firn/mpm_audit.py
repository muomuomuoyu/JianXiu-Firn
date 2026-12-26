"""Independent weather regression: compare published stocks, not the renderer."""
from pathlib import Path
import numpy as np,re,csv,json
D=Path(__file__).resolve().parent
def rows(p):
    with p.open(encoding='utf-8-sig') as file:return list(csv.DictReader(file))
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def audit():
    out={}
    for variant in ['mpmControl','mpmClimate']:
        folder=D/variant
        s=(D/(variant+'.log')).read_text(encoding='utf-8',errors='replace')
        assert 'SNOW_ROUTE_DONE' in s and 'SNOW_TEST_INCOMPLETE' not in s and 'Shader error' not in s
        assert 'InvalidOperationException:' not in s and 'NullReferenceException:' not in s and 'not set at kernel' not in s
        stages=rows(folder/'camera.csv')
        assert [x['weather'] for x in stages]==['dry','first','steady','squall','easing','deep','continued','settled']
        assert all(x['pre']==x['post'] for x in stages)
        assert s.count('valley=True')==8
        rec=dict(ticks=int(re.search(r'^SNOW_CONTACT_TICKS (\d+)',s,re.M)[1]))
        ledger={k:float(v) for k,v in rows(folder/'catchment14.budget.csv')[-1].items()}
        residual=ledger['incident_m3']-ledger['exported_m3']-ledger['stock_change_m3']
        assert abs(residual)/ledger['incident_m3']<.001
        assert abs(ledger['net_internal_exchange_m3'])<1e-4
        ledger['recalculated_m3']=residual;rec['budget']=ledger
        fall=rows(folder/'canopy.fall.csv')
        assert len(fall)==8
        for line in fall[1:]:
            a,b,c,d=map(float,(line[k] for k in ('released_m3','flying_m3','ground_m3','export_m3')))
            assert abs(a-b-c-d)<=.001*a+1e-6
        rec['canopy']=fall[-1]
        rec['frames']={}
        for item in stages:
            key=item['weather']
            src=folder/key
            w=read(src/'weather.json')
            n=(src/'air.bin').stat().st_size//36
            assert (n==0)==(key in ('dry','deep','settled'))
            before=read(D/'mpmControl'/key/'weather.json')
            assert all(w[k]==before[k] for k in ('incident','drift','rate','speed','seed'))
            vals=dict(inputMM=w['incident']*1000,air=n,memory=w['memory'],driver=w['graphics'])
            mass=0.;diff=0.;changed=0
            load=lambda p:np.memmap(p,dtype='<f4',mode='r').reshape(7746300,2)[:,0]
            m=load(src/'current.bin')
            ref=load(D/'mpmControl'/key/'current.bin')
            for i in range(0,len(m),262144):
                x=m[i:i+262144];delta=np.abs(x-ref[i:i+262144])
                assert np.isfinite(x).all() and np.min(x)>=-1.e-7
                mass+=x.sum(dtype=np.float64);diff+=delta.sum(dtype=np.float64)
                changed+=int(np.sum(delta>1e-5))
            vals.update(volumeM3=mass*.0004,absoluteDeltaM3=diff*.0004,changedAbove10um=changed)
            rec['frames'][key]=vals
        assert abs(rec['frames']['settled']['volumeM3']-ledger['stock_change_m3'])<.001*ledger['stock_change_m3']
        if variant=='mpmClimate':
            log=np.array(re.findall(r'MPM_STEP (\d+) active=(\d+) columns=(\d+) overflow=(\d+) invalid=(\d+) moved=(\d+) plastic=(\d+)',s),dtype='i8')
            assert len(log)>12 and log[:,3:5].max()==0 and np.max(log[:,1]-log[:,2])>5000
            assert np.max(log[:,5])>0 and np.max(log[:,6])>0
            rec['maxSample']=log.max(axis=0).tolist()
            assert rec['ticks']==out['mpmControl']['ticks'] and rec['frames']['settled']['changedAbove10um']>0
        out[variant]=rec
        print(variant,rec['ticks'],ledger,rec.get('maxSample',''))
        print(rec['frames']['settled'])
    (D/'bench/mpm-audit.json').write_text(json.dumps(out,indent=2),'utf8')
if __name__=='__main__':audit()