"""One bounded high-fidelity Unity session, no change to the editor launch guard."""
from lab14 import D,json,time
from full14 import free_mb
from pathlib import Path
import sys,subprocess
slots={'--splice':'firSplice','--crest':'firCrest'}
if '--coupled' in sys.argv:raise ValueError('Retired stock. Use --splice or --crest.')
chosen=[v for arg,v in slots.items() if arg in sys.argv]
if len(chosen)>1:raise ValueError('Choose one stock')
stock_slot=next(iter(chosen),None)
def hall():
    exe='E:/Unity/Editors/6000.3.24f1/Editor/Unity.exe'
    args=[exe,'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','1','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(D/'jxFocus.log'),'-executeMethod','CoreServer14.Start','-force-gfx-direct','-full104','-mpmStream14','-jxFocus']
    if '--roof-control' in sys.argv:
        assert '--contour-hall' in sys.argv and '--fixed' in sys.argv
        args.append('-jxRoof32')
    if '--rime' in sys.argv:args.append('-rimeProbe14')
    if '--shared' in sys.argv:args.append('-jxSharedProbe')
    if '--timber' in sys.argv:args.append('-sharedTimber14')
    if '--court' in sys.argv or '--apron' in sys.argv:args.append('-jxCourt14')
    if '--wet-pair' in sys.argv:args.append('-jxWetPair14')
    if '--strip' in sys.argv and '--apron' in sys.argv:args.append('-jxStrip14')
    args+=['-jxGuard14','-jxStage14']
    if '--weather' in sys.argv:
        assert '--fixed' not in sys.argv
        args.append('-jointWeather14')
        if '--arc' in sys.argv:args.append('-arcWeather14')
        if '--glint' in sys.argv:args.append('-glintWeather14')
    if '--fixed' in sys.argv:args.append('-jointFixed14')
    if stock_slot:
        assert '--fixed' in sys.argv and 'JX_LIVE_ACCEPTED' in (D/(stock_slot+'.log')).read_text('utf8',errors='replace')
        args.append('-'+stock_slot+'14')
    if '--landing' in sys.argv:
        args.append('-relayLanding14')
        if '--prior-landing' in sys.argv:args.append('-priorLanding14')
    from joint_memory import configure
    start=time.time_ns()
    with subprocess.Popen(configure(args),cwd=D) as unity:
        import ctypes as ct
        stats=(ct.c_size_t*11)()
        stats[0]=ct.sizeof(stats)
        reserve=free_mb()
        peak=0
        while unity.poll() is None:
            if ct.windll.psapi.GetProcessMemoryInfo(ct.c_void_p(int(unity._handle)),ct.byref(stats),ct.sizeof(stats)):
                peak=max(peak,int(stats[9]>>20))
            now=free_mb()
            reserve=min(reserve,now)
            # Never keep an isolated capture running into paging exhaustion
            # when a separate project loads concurrently. Only our child.
            if now<2304 and unity.poll() is None:
                unity.terminate()
                unity.wait()
                from jx_live import retire_batch_lock
                retire_batch_lock(start)
                raise RuntimeError(f'Local capture stopped at {now} MiB free commit before publication')
            time.sleep(.2)
        print('min free commit MiB',reserve,'peak private MiB',peak,flush=True)
        if unity.returncode:raise subprocess.CalledProcessError(unity.returncode,args)
def verify():
    folder=D/'jobs';folder.mkdir(exist_ok=True)
    if list(folder.glob('*.job')) or (D/'Lab/Temp/UnityLockfile').exists():
        raise RuntimeError('Another lab session is active')
    arc='--arc' in sys.argv
    glint='--glint' in sys.argv
    if glint:assert arc
    if arc:assert '--weather' in sys.argv and '--court' in sys.argv
    mode=next((x for x in sys.argv if x in ('mpmHouse','mpmClimate','mpmControl','mpmLive14')),'mpmClimate')
    phases=[x for x in sys.argv if x in 'dry first steady squall easing deep continued settled'.split()] or ['first','deep','steady']
    cases=[(v,p,0) for v in ('edge','drip','steps','left','oblique','corner','post') for p in phases]
    apron='--apron' in sys.argv
    isolated='--flight-only' in sys.argv or apron
    eave='--eave-only' in sys.argv
    if eave:cases=[j for j in cases if j[0] in ('edge','drip')]
    court='--court' in sys.argv
    hallSteps='--hall-steps' in sys.argv or court
    if hallSteps and isolated:raise ValueError('Choose the hall or the standalone flight')
    if isolated or hallSteps:cases=[j for j in cases if j[0] in ('steps','left','oblique')]
    if court:
        assert not eave and not isolated and mode=='mpmLive14' and '--timber' in sys.argv and '--shared' in sys.argv
        cases=[(v,p,0) for p in phases for v in ('wide','toe','garden','steps')]
    whole='--contour-hall' in sys.argv
    if whole:
        assert court and '--fixed' in sys.argv and not (glint or arc or apron)
        cases=[(v,p,0) for p in phases for v in ('wide','steps','toe','oblique','post','corner','edge','drip','eave')]
    if apron:
        assert not eave and mode=='mpmLive14' and '--shared' in sys.argv
        cases=[(v,p,0) for p in phases for v in ('toe','garden','steps')]
    pair='--pair' in sys.argv
    if pair and (not isolated or mode!='mpmLive14'):raise ValueError('Pair only on isolated flight with the measured stock')
    jobs=[]
    for i,(view,phase,angle) in enumerate(cases):
        base=D.parent/'R08_14_Flow' if '--fixed' in sys.argv else D
        live=base/('glintWeather' if glint else 'arcWeather' if arc else 'jointWeather' if '--weather' in sys.argv else 'jxLive' if mode=='mpmLive14' else mode)/phase
        if stock_slot:live=D/stock_slot/phase
        assert (live/'current.bin').stat().st_size==7746300*8
        zone='edge' if view in ('edge','drip') else 'post' if view in ('post','corner') else 'steps'
        tag=('jx-liveprobe-' if mode=='mpmLive14' else 'jx-focus-')+f'{zone}-{phase}-{view}'
        if isolated:tag=tag.replace('jx-liveprobe-','jx-apron-' if apron else 'jx-flightonly-')
        jobs.append(dict(id=tag,lab='hall' if hallSteps else 'focus',view=view,phase=phase,mode=mode,hide=0,light=0,azimuth=angle,gain=1.,frames=12))
        if court:
            jobs[-1]['id']=tag.replace('jx-liveprobe-','jx-glintcourt-' if glint else 'jx-arccourt-' if arc else 'jx-court-')
            if whole:
                jobs[-1]['id']=tag.replace('jx-liveprobe-','jx-hall-')
                continue
            if arc:continue
            jobs.append(dict(jobs[-1],id=tag.replace('jx-liveprobe-','jx-courtoff-'),hide=1024))
        if pair:jobs.append(dict(jobs[-1],id=tag.replace('jx-flightonly-','jx-tangentoff-'),tangentControl=True))
    if '--landing' in sys.argv:
        assert apron and '--fixed' in sys.argv
        key='prior' if '--prior-landing' in sys.argv else 'actual'
        jobs=[dict(j,id='jx-'+key+'-steps-'+j['phase']+'-landing',view='landing') for j in jobs if j['view']=='toe']
    seat='--seat-light' in sys.argv
    frost='--frost-light' in sys.argv
    if frost:assert seat
    if seat:
        assert apron and '--wet-pair' not in sys.argv and '--strip' not in sys.argv
        jobs=[dict(j,id=f"jx-{'frost' if frost else 'seat'}-steps-{j['phase']}-light{light}",hide=light)
              for j in jobs if j['view']=='toe' for light in ((0,6,7) if frost else (0,6,7,1,1024))]
    trial='--crest-series' in sys.argv
    if trial:
        assert eave and phases==(['deep'] if '--yield' in sys.argv else ['first']) and '--fixed' in sys.argv
        curves=[(r,r,.40,.58) for r in (0.,.11,.18,.24,.29)]
        curves.extend([(.33,-.19,.40,.58),(.33,0.,.40,.58),(.33,-.30,.32,.44),
                       (.33,0.,.32,.44),(.24,-.19,.28,.50),(.15,0.,.34,.45)])
        prefix='arc'
        if '--fair' in sys.argv:
            prefix='fair'
            curves=[(.33,-.30,0.,-1.)]+[(.33,-.30,g,-r) for r in (.65,1.,1.25,1.55,2.) for g in (.50,1.)]
            curves.extend([(.34,-.21,.75,-1.15),(.39,-.27,.85,-1.40),(.29,-.25,1.,-.78)])
            if '--fair2' in sys.argv:
                curves=[(x,y,g,-r) for x,y,g,r in [
                    (.33,-.30,.18,.65),(.33,-.30,.3,.80),(.33,-.30,.4,.65),(.33,-.30,.48,.56),
                    (.36,-.28,.25,.65),(.36,-.32,.25,.65),(.36,-.32,.4,1.),(.36,-.32,.25,1.3),
                    (.33,-.33,.25,.65),(.35,-.34,.40,.65),(.36,-.33,.42,.55),(.39,-.35,.35,.65),
                    (.38,-.31,.5,.75),(.39,-.36,.40,1.35)]]
            if '--frames' in sys.argv:
                curves=[(r,k,r*z,-4.) for r,k,z in [
                    (0.,0.,0.),(.08,.2,.3),(.12,.2,.66),(.17,.3,.5),(.25,.1,.25),(.38,.1,.3),
                    (.14,.0,1.),(.22,0.,1.),(.31,.0,1.),(.12,.6,.2),(.07,1.,1.),
                    (.05,.2,2.),(.06,.0,3.),(.0,.0,0.)]]
                curves[-1]=(.0,.25,.16,-4.)
            if '--frames2' in sys.argv:
                curves=[(r,k,z,-4.) for r,k,z in [
                    (.055,1.,.008),(.065,1.,.012),(.076,1.,.018),(.09,1.,.024),
                    (.07,.9,0.),(.08,.85,.025),(.10,.84,.025),(.09,.95,.03),
                    (.04,.90,.04),(.055,.90,.05),(.067,.98,.054),(.086,.95,.052),
                    (.11,.92,.032),(.135,.96,.026)]]
        if '--planform' in sys.argv:
            prefix='plan'
            curves=[(x,y,z,-6.) for x,y,z in [(0,0,.1),(.1,.1,.1),(.28,.11,.14),(.32,.27,.15),(.6,.15,.18),(.66,.44,.20),(.85,.65,.23),(.22,.0,.08),(.44,.0,.11),(.16,.3,.11),(.0,.32,.13),(.05,.0,.06)]]
        if '--slope' in sys.argv:
            prefix='plan'
            curves=[(x,y,z,-6.) for x,y,z in [(.12,.04,.07),(.13,.04,.065),(.14,.04,.06),(.14,.03,.067),(.135,.04,.071),(.11,.04,.065),(.135,.05,.07),(.14,.035,.067),(.13,.05,.06),(.10,.04,.08),(.12,.04,.06),(.10,.027,.063)]]
        jobs=[dict(j,id=f'jx-{prefix}{i:02d}-edge-first-edge',crestResponse=dict(zip('xyzw',curve)))
              for i,curve in enumerate(curves) for j in jobs if j['view']=='edge']
        if '--yield' in sys.argv:
            prefix='yield'
            base=jobs[0]
            samples=[(.009,.10),(.012,.08),(.015,.05),(.018,.12),(.022,.15),(.025,.19),(.03,.24),(.033,.26),(.046,.31),(.055,.34)]
            samples=[(x,y,0) for x,y in samples]
            if '--shoulder' in sys.argv:
                samples=[(rate,.34,z) for z in (.20,.28) for rate in (.055,.0555,.056,.0565,.057)]
            radial='--radial' in sys.argv
            if radial:
                samples=[(t,.34,r) for t in (.062,.086,.102) for r in (.035,.05,.065,.078)]
            jobs=[dict(base,id=f'jx-yield{i:02d}-edge-deep-edge',azimuth=14,crestResponse=dict(x=x,y=y,z=z,w=-9. if radial else -8.))
                  for i,(x,y,z) in enumerate(samples)]
            if '--coverage' in sys.argv:
                # The physical ridge stays fixed for all exposures.
                profiles=[(.866,.435,.10,1.),(.9,.28,.7,1.),(.93,.22,.85,1.),(.9,.32,.5,.9),
                          (.9,.32,.5,.8),(.96,.25,.85,.85),(.91,.34,.65,.95),(.90,.28,.75,.75),
                          (.84,.24,.70,.90),(.94,.20,.95,.90)]
                jobs=[dict(base,id=f'jx-yield{i:02d}-edge-deep-edge',azimuth=14,crestResponse=dict(x=0,y=0,z=0,w=0),
                           temporal=[blend,sharp,flicker,.55,jitter,.85,1]) for i,(blend,sharp,flicker,jitter) in enumerate(profiles)]
    if '--chords' in sys.argv:
        assert trial and '--yield' in sys.argv
        data=[(x,h,3.) for h in (.00165,.0018,.00195) for x in (.12,.18,.24,.31)]
        jobs=[dict(base,id=f'jx-chord{i:02d}-edge-deep-{view}',view='edge' if view=='outside' else view,azimuth=14 if view=='outside' else 0,crestResponse=dict(x=x,y=y,z=z,w=-11.))
              for i,(x,y,z) in enumerate(data) for view in ('outside','drip','edge')]
    if '--oblique-check' in sys.argv:
        assert eave and not trial and '--fixed' in sys.argv
        jobs+=[dict(j,id=f"jx-zlook-edge-{j['phase']}-{key}",azimuth=angle)
              for j in jobs if j['view']=='edge' for key,angle in (('inside',-12.),('outside',14.))]
    if stock_slot and eave and not trial:
        assert '--edge-resolve' not in sys.argv
        jobs=[dict(j,id='jx-'+stock_slot+'-edge-'+j['phase']+'-'+j['id'].rsplit('-',1)[1]) for j in jobs]
    if '--edge-resolve' in sys.argv:
        # Only the existing single-camera temporal probe, at the shipping
        # needle resolve settings. Never publish over the regular views.
        assert '--oblique-check' in sys.argv and not trial and phases==['first','deep']
        jobs=[dict(j,id='jx-yieldCheck-edge-'+j['phase']+'-'+j['id'].rsplit('-',1)[1],
                   temporal=[.866,.443,.10,.55,1.,.85,1.])
              for j in jobs if j['view']=='edge']
    wet='--wet-pair' in sys.argv
    if wet:
        assert apron and not pair and '--weather' not in sys.argv and '--fixed' not in sys.argv
        jobs+=[dict(j,id=j['id'].replace('-apron-',f'-wet{s}-')) for j in jobs
               if j['phase'] in ('first','deep','settled') and j['view']=='toe' for s in ('on','off')]
    if '--rime' in sys.argv:
        assert (eave or apron) and len(phases)==1
        view='edge' if eave else 'toe'
        j=next(j for j in jobs if j['view']==view)
        inner='--rime-inside' in sys.argv
        assert not inner or eave
        tag='jx-soffit' if inner else 'jx-rime'
        jobs=[dict(j,id=f"{tag}-{j['id'].split('-')[2]}-{j['phase']}-inspect{h}",hide=h,azimuth=-12 if inner else 14 if eave else 0)
              for h in (0,1,2,6,7,256,1024)]
    deadline=time.monotonic()+(24 if '--bounded' in sys.argv else 110 if '--brief' in sys.argv else 270)
    # Load a single measured solid patch at a time, retaining the native render targets.
    ready=0
    while ready<3:
        # Only the 454k-node flight, no Abb104 instance, roof or deck.
        # Budget 3.5 GiB for the standalone patch, 1 GiB for helpers
        # and a further 2 GiB reserve. Whole-hall guard is independent.
        # The direct hall also allocates the full HDRP targets after
        # the first volume publication. Budget for that late peak.
        required=6656 if isolated or eave else 10500 if hallSteps else 10100
        if court:
            # Measured 5.7 GiB for these hall meshes. Include 0.5 GiB
            # extra for the replay survey, 1 GiB for helpers and 2 GiB reserve.
            required=9472
        if apron:required=7424
        if '--reserve' in sys.argv:required=max(required,15500)
        ready=ready+1 if free_mb()>=required else 0
        if (D/'Lab/Temp/UnityLockfile').exists():raise RuntimeError('Second editor')
        if ready==3:break
        print('available commit MiB',free_mb(),flush=True)
        if time.monotonic()>deadline:raise TimeoutError('No native capture headroom')
        time.sleep(3)
    print('Unity HDRP starts, free',free_mb(),flush=True)
    stage=D/'bench/focus-stage'
    if stage.is_symlink() or stage.resolve().parent!=(D/'bench').resolve():
        raise RuntimeError('Unexpected capture stage')
    files=[]
    try:
        for j in jobs+[{'id':'stop'}]:
            p=folder/(j['id']+'.job')
            with p.open('x') as out:json.dump(j,out)
            files.append(p)
        now=time.time_ns()
        hall()
        log=(D/'jxFocus.log').read_text('utf8',errors='replace')
        if hallSteps:assert 'HALL14 FULL 11680 11501563' in log
        else:assert 'JX_FOCUS' in log
        assert 'CORE14 DONE' in log and 'Shader error' not in log and 'error CS' not in log
        if '--shared' in sys.argv:
            assert log.count('SNOW_SURVEY_PROBE slots=')>=(1 if isolated or hallSteps or eave else 2)
            assert not any(e in log for e in ('not set at kernel','out of bounds','InvalidOperationException:'))
        # The post loads the surveyed hall, which remains mounted for
        # steps. A single phase therefore needs no extra replay for stairs.
        if isolated:assert 'JX_FOCUS steps ' in log and 'HALL14 FULL' not in log and 'snow=1245584' in log
        if apron:assert 'SNOW_COURT_TOTAL faces=' in log
        if court:assert 'SNOW_COURT_SURVEY ground=1256456 raised=' in log and 'SNOW_COURT sites=' in log
        frames=[x.split()[2] for x in log.splitlines() if x.startswith('CORE14 FRAME ')]
        assert sorted(frames)==sorted(j['id'] for j in jobs)
        if wet:assert log.count("JX_WET_PAIR ")==sum(j["id"].startswith("jx-wet") for j in jobs)
        if pair:assert 'JX_COPING_CONTROL True' in log
        loaded=None;requests=[]
        for tag in frames:
            _,variant,zone,phase,_=tag.split('-')
            which=(variant if (trial and '--coverage' not in sys.argv) or pair or wet else 'edge' if zone=='edge' and not whole else 'hall',phase)
            if which!=loaded:requests.append(which)
            loaded=which
        replays=[Path(x.rsplit(' ',1)[0]).name for x in log.splitlines() if x.startswith('MPM14 REPLAY ')]
        assert replays==[phase for _,phase in requests],(replays,requests)
        if stock_slot:assert log.count('MPM14 REPLAY '+str(D/stock_slot))==len(replays)
        for line in log.splitlines():
            if line.startswith('MPM14 REPLAY '):print(line)
        for j in jobs:
            tag=j['id']
            fi=stage/(tag+'.json')
            assert fi.stat().st_mtime_ns>now and (stage/(tag+'.png')).stat().st_mtime_ns>now
            with (stage/(tag+'.png')).open('rb') as image:
                image.seek(16)
                assert image.read(8)==bytes.fromhex('00000a0000000451')
            row=json.loads(fi.read_text('utf8'))
            assert row['visible'] and row['mode']==j['mode'] and row['triangles']>10000
            print(tag,row['triangles'],row['total'])
        if whole:
            assert log.count('JOINT_FIXED ')==len(requests) and set(replays)==set(phases)
            assert 'CONTOUR_EDIT_READY index=True' in log and 'ArgumentOutOfRangeException' not in log
        if '--roof-control' in sys.argv:
            from PIL import Image,ImageChops
            assert 'SNOW_ROOF_PAGES' not in log
            diffs=[]
            for job in jobs:
                name=job['id']+'.png'
                with Image.open(stage/name) as a, Image.open(D/'quick'/name) as b:
                    assert a.size==b.size==(2560,1105)
                    diff=ImageChops.difference(a.convert('RGB'),b.convert('RGB'))
                    diffs.append((name,diff.getbbox(),diff.getextrema()))
            (D/'bench/packed-pixel.json').write_text(json.dumps(diffs,indent=2))
            (D/'bench/hall-u32.log').write_text(log,'utf8')
            print('identical',sum(d[1] is None for d in diffs),len(diffs))
            return
        # A guard exit can occur after the first shot. Check every
        # requested image and its metadata before replacing any old pair.
        import os
        for job in jobs:
            for ext in ('.png','.json'):
                name=job['id']+ext
                os.replace(stage/name,D/'quick'/name)
        if '--rime' in sys.argv:
            (D/('bench/rime-probe-'+view+'.log')).write_text(log,'utf8')
            return
        if '--landing' in sys.argv:
            (D/('bench/'+key+'-landing.log')).write_text(log,'utf8')
            return
        if apron:(D/('bench/frost-light.log' if frost else 'bench/glint-light.log' if seat else 'bench/bond-apron.log')).write_text(log,'utf8')
        if eave:(D/(f'bench/{prefix}-series.log' if trial else f'bench/{stock_slot}-eave.log' if stock_slot else 'bench/bond-eave.log')).write_text(log,'utf8')
        if court:
            import shutil
            shutil.copyfile(D/'jxFocus.log',D/('bench/glint-court.log' if glint else 'bench/arc-court.log' if arc else 'bench/relief-court.log'))
    finally:
        for p in files:
            if p.exists():p.unlink()
if __name__=='__main__':verify()