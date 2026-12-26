"""Re-use native weather matrix including its editor reserve checks."""
from full14 import D,free_mb,unity
import time,subprocess,csv,sys
def retire_batch_lock(start):
    import ctypes as ct
    # Retire only a zero-byte lock created during this batch run.
    # An active editor's exclusive handle prevents reopening it.
    import ctypes.wintypes as wt,stat
    lock=D/'Lab/Temp/UnityLockfile'
    if lock.is_file() and lock.resolve()==lock:
        t=lock.stat()
        if t.st_size==0 and t.st_mtime_ns>start and not t.st_file_attributes&stat.FILE_ATTRIBUTE_REPARSE_POINT:
            win=ct.WinDLL('kernel32',use_last_error=True)
            create=win.CreateFileW
            create.restype=wt.HANDLE
            create.argtypes=(wt.LPCWSTR,wt.DWORD,wt.DWORD,wt.LPVOID,wt.DWORD,wt.DWORD,wt.HANDLE)
            # DELETE_ON_CLOSE is applied atomically to the handle.
            h=create(str(lock),0x10000,0,None,3,0x04000000,None)
            if h not in (0,None,ct.c_void_p(-1).value):
                win.CloseHandle(wt.HANDLE(h))

def main():
    import os
    # Keep the last complete short run visible if the system guard
    # aborts during a new pass. Publish only validated products.
    if not __debug__:raise RuntimeError('Assertions required')
    priorRoot=D.parent/'R08_14_Joint'
    second='--repeat-relay' in sys.argv
    meter='--meter-export' in sys.argv
    splice='--drift' in sys.argv
    if splice:
        if meter or '--verify-next' in sys.argv:raise ValueError('Choose a single recording slot')
        import hashlib
        for file,digest in ((D/'Lab/Assets/StreamingAssets/TimberFlux14.bytes','2976e52aee539ee1c954bf6e308c8a71db6ef7898fe69ee2eb9b7170353b7eea'),
                            (D/'bench/timber-map.bin','89de54dda2a81671860de27fe548a5f400549c8f96d996a39aae440a6828df0e'),
                            (D/'bench/timber-class.bin','6b203a5e318f9e86f83cb89c79725f268de7b04745e82dcaac4fdfb3953fa9de')):
            assert hashlib.sha256(file.read_bytes()).hexdigest()==digest,file
    candidate='--verify-next' in sys.argv or meter or splice
    if meter and '--verify-next' in sys.argv:raise ValueError('Choose a single recording slot')
    if candidate and second:raise ValueError('Choose a single recording slot')
    if set(sys.argv[1:])-{'--stream','--measured','--short-wait','--timber','--isolated','--rime-repeat','--fir','--repeat-relay','--verify-next','--meter-export','--drift'}:raise ValueError('Unknown weather flag')
    if '--fir' not in sys.argv:raise ValueError('Use the isolated Contour recording profile')
    if '--measured' in sys.argv and '--stream' not in sys.argv:raise ValueError('Only streamed surveys were measured')
    timber='--timber' in sys.argv
    if timber and '--measured' not in sys.argv:raise ValueError('Timber sharing requires paired measurements')
    tag='jxLiveCheck' if (D/'jxLive'/'settled-drip.png').is_file() else 'jxLive'
    isolated='--isolated' in sys.argv
    fir='--fir' in sys.argv
    repeat='--rime-repeat' in sys.argv or fir
    if fir and '--rime-repeat' in sys.argv:raise ValueError('Choose a single recording slot')
    if repeat and not (isolated and timber):raise ValueError('Repeat requires --isolated --measured --stream --timber')
    trace_path=D/('bench/fir-commit.csv' if fir else 'bench/rime-check-commit.csv' if repeat else 'bench/glint-commit.csv' if isolated else 'bench/jx-commit.csv')
    if isolated:
        tag='firDrift' if splice else 'firMeter' if meter else 'firCoupled' if candidate else 'replayB' if second else 'firLive'
        trace_path=D/'bench'/(tag+'-commit.csv')
        import stat,shutil
        p=D/tag
        if p.resolve()!=D.resolve()/tag or not p.is_dir():raise ValueError('Unsafe capture target')
        if not (p.stat().st_file_attributes & stat.FILE_ATTRIBUTE_COMPRESSED):raise ValueError('Compress the capture directory before recording')
        if candidate and any(p.iterdir()):
            raise RuntimeError('Test slot already occupied')
        if shutil.disk_usage(p).free < (1024<<20):raise OSError('Insufficient capture space')
    target=D/tag
    log=D/(tag+'.log')
    if log.exists() and 'JX_LIVE_ACCEPTED' in log.read_text('utf8',errors='replace'):
        raise RuntimeError('Completed slot protected. Use the other slot or explicitly retire an obsolete trial first.')
    if second and (not (D/'firLive.log').exists() or 'JX_LIVE_ACCEPTED' not in (D/'firLive.log').read_text('utf8',errors='replace')):
        raise RuntimeError('Primary run not yet validated')
    until=time.monotonic()+(24 if '--short-wait' in sys.argv else 175)
    # For the streamed matrix the last measured draw cost ~10.7 GiB of
    # commit, including the editor. The shared survey removes 118 MiB.
    # Require six consecutive samples and retain all in-engine reserves.
    need=12700 if '--stream' in sys.argv else 13700
    if '--measured' in sys.argv:
        # Prediction only. The editor independently requires 9472 MiB
        # on entry and guards every large stage and the active session.
        # Use the measured peak, its concurrent external allocations and
        # at least 128 MiB of margin above the 2048 MiB runtime reserve.
        with (D.parent/'R08_14_Flow/bench/jx-short/jx-commit.csv').open() as source:
            rows=list(csv.DictReader(source))
        peak=max(int(r['unityPrivateMiB']) for r in rows)
        load=max(int(r['outsideDeltaMiB']) for r in rows if int(r['unityPrivateMiB'])==peak)
        need=max(12544,peak+max(0,load)+2048+128)
        if timber:
            # Three identical native deep-snow views on the same machine.
            # Limit the reduction to 3/4 of the measured private difference.
            # This still retains the complete live runtime reserve.
            import re
            def measured(mode):
                result=(priorRoot/('relief-hall-'+mode+'.log')).read_text('utf8')
                log=(priorRoot/('bench/relief-hall-'+mode+'.log')).read_text('utf8',errors='replace')
                assert 'HALL14 FULL 11680 11501563' in log and 'CORE14 DONE' in log and log.count('CORE14 FRAME ')==3
                if mode=='shared':assert 'SNOW_TIMBER_SHARE templates=246 copies=3008 vertexBytes=477089856 indexBytes=19878744' in log
                return int(re.search(r'peak private MiB (\d+)',result)[1])
            credit=min(896,max(0,(measured('original')-measured('shared'))*3//4))
            need-=credit
            print('Measured shared timber allowance MiB',credit,flush=True)
            # When available, use the actual prior synchronous high-water mark
            # (including other processes at that instant) instead of extrapolating
            # from an older non-shared run. Keep an additional court/needle and
            # sampling allowance, with all editor and live reserves unchanged.
            prior=priorRoot/'bench/relief-before'
            if (prior/'jx-commit.csv').is_file() and (priorRoot/'bench/relief-hall-stream.log').is_file():
                proof=(prior/'jxLive.log').read_text('utf8',errors='replace')
                assert 'JX_LIVE_ACCEPTED' in proof and 'SNOW_ROUTE_DONE' in proof and 'HALL_LIVE settled ' in proof
                with (prior/'jx-commit.csv').open() as source:
                    baseline=list(csv.DictReader(source))
                assert float(baseline[-1]['seconds'])>100
                used=max(int(r['unityPrivateMiB'])+max(0,int(r['outsideDeltaMiB'])) for r in baseline)
                saving=min(72,max(0,measured('shared')-measured('stream'))*3//4)
                # Additional static memory is 89.7 MB of indexed courtyard
                # geometry, 15.6 MB for three trees' folded faces and
                # 2.1 MB for the reciprocal wet contacts at full occupancy.
                need=max(need-saving,used+2048+128+106-saving)
                print('Synchronous high water, streaming credit MiB',used,saving,flush=True)
        print('Measured preflight',peak,load,'need',need,flush=True)
    if fir:
        # Budget from both complete 473-step traces. Never count memory
        # released by other applications as capacity for this capture.
        # Keep the live 3584 MiB watchdog and require six stable samples.
        high=0
        for name in ('glint-commit','rime-check-commit'):
            with (priorRoot/'bench'/(name+'.csv')).open() as source:
                trace=list(csv.DictReader(source))
            assert float(trace[-1]['seconds'])>100
            high=max(high,max(int(q['unityPrivateMiB'])+max(0,int(q['outsideDeltaMiB'])) for q in trace))
        need=max(need,high+3584+256)
        print('Whole-run measured high water / reserve / launch minimum MiB',high,3584,need,flush=True)
    elif repeat:
        need=max(need,15400)
        print('Second launch including external burst allowance MiB',need,flush=True)
    ready=0
    last_free=None
    while ready<6:
        if time.monotonic()>until:raise TimeoutError('No free commit for this run')
        size=free_mb()
        # A renderer starting up elsewhere can consume several GiB in
        # the last preflight interval. Re-arm on steep drops even while
        # still above the absolute threshold. Engine reserves stay on.
        if fir and shutil.disk_usage(os.environ['SystemDrive']+os.sep).free<(512<<20):
            raise OSError('Insufficient system disk space for the editor')
        falling=last_free is not None and last_free-size>1024
        last_free=size
        ready=ready+1 if size>=need and not falling and not (D/'Lab/Temp/UnityLockfile').exists() else 0
        print('free',size,flush=True)
        if ready<6:time.sleep(3)
    flags='-weatherMatrix -budget14 -full104 -filmSweep14 -burial14'.split()
    flags+=['-syncHall14','-bridgeViews14']
    if timber:flags+=['-sharedTimber14']
    if splice:flags+=['-timberAudit14']
    if size<14200 or '--stream' in sys.argv:flags+=['-mpmStream14']
    args=[str(unity),'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','3','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(log),'-executeMethod','SnowRoute.Synchronous','-force-gfx-direct','-caseId',tag,*flags]
    # The canopy reporter appends its samples. Start each matrix clean.
    for name in ('canopy.csv','canopy.fall.csv'):
        p=target/name
        if p.exists():p.unlink()
    start=time.time_ns()
    shared=None
    if second:
        from rime_closed import VerifiedPages
        shared=VerifiedPages(target,start)
    def fresh(path):
        return shared.fresh(path) if shared else path.stat().st_mtime_ns>start
    print('starting',tag,flush=True)
    minimum=free_mb()
    import ctypes as ct
    # Trace the Unity process alone separately from host-wide commit.
    class Usage(ct.Structure):
        _fields_=[('size',ct.c_uint32),('faults',ct.c_uint32),('memory',ct.c_size_t*9)]
    report=Usage()
    report.size=ct.sizeof(Usage)
    from joint_memory import configure
    # The editor's own check may not run during a synchronous GPU
    # readback. Watch only the batch child that this invocation starts.
    import threading
    interrupted=[]
    def guard(proc):
        while proc.poll() is None:
            available=free_mb()
            disk=shutil.disk_usage(target).free>>20
            if available<3584 or disk<240:
                print('Interrupted this capture for host reserve',available,disk,flush=True)
                if proc.poll() is None:
                    interrupted.append((available,disk))
                    proc.terminate()
                return
            time.sleep(.15)
    with subprocess.Popen(configure(args),cwd=D) as proc, trace_path.open('w',newline='') as mem:
        if isolated:threading.Thread(target=guard,args=(proc,),daemon=True).start()
        writer=csv.writer(mem)
        writer.writerow(['seconds','freeMiB','unityPrivateMiB','outsideDeltaMiB'])
        while proc.poll() is None:
            now=free_mb()
            minimum=min(minimum,now)
            if ct.windll.psapi.GetProcessMemoryInfo(ct.c_void_p(int(proc._handle)),ct.byref(report),report.size):
                owned=int(report.memory[8]>>20)
                writer.writerow([round((time.time_ns()-start)/1e9,1),now,owned,size-now-owned])
                mem.flush()
            if shared:
                try:shared.tick()
                except (OSError,ValueError,KeyError,csv.Error) as err:print('Page sharing deferred',err,flush=True)
            time.sleep(.5)
    print('min commit',minimum,flush=True)
    if interrupted:
        retire_batch_lock(start)
        raise RuntimeError(f'Guard stopped only this batch capture, reserve MiB {interrupted[0]}')
    s=log.read_text('utf8',errors='replace')
    if fir:
        assert 'database or disk is full' not in s.lower() and 'SNOW_TEST_INCOMPLETE' not in s
    assert proc.returncode==0 and 'SNOW_ROUTE_DONE' in s and 'Shader error' not in s and 'error CS' not in s
    def rows(name):
        with (target/name).open(encoding='utf-8-sig') as source:
            return list(csv.DictReader(source))
    states=rows('camera.csv')
    assert len(states)==8 and all(t['pre']==t['post'] for t in states)
    assert 'SNOW_CLIMATE_PHASE' in s and not any(x in s for x in ('not set at kernel','out of bounds','InvalidOperationException:','NullReferenceException:'))
    import re
    # Load NumPy only after Unity has released the graphics device.
    from jx_flight import capacity
    from PIL import Image
    captures=rows('weather.csv')
    assert len(captures)==10*len(states)
    if timber:assert 'SNOW_TIMBER_SHARE templates=246 copies=3008' in s and 'ABB104 loaded 11680 objects' in s
    assert 'SNOW_SYNC_READY nodes=7746300 snow=11501563' in s
    # The packed bed and the thin, shared wall split have their own
    # dispatches. A legacy full replay cannot validate this run.
    assert 'SNOW_BED14 count=7746300 stride=16 avoided=189975152 axisWords=4096 distinct=1516 rankWords=726216' in s
    assert 'SNOW_BED_TABLE words=5839636 capacity=6000000' in s
    assert 'SNOW_TIMBER_FACES pairs=25542 groups=1' in s
    assert 'SNOW_AGE_POOL sliced in next avoided=30985200' in s
    assert 'SNOW_WELD widths=' in s
    assert 'SNOW_WALL_SURVEY planes=16 owners=272 triangles=540' in s
    assert 'SNOW_JOINT_PACK pairs=3695482 bytes=29563856 avoided=14781928' in s
    for marker in ('SNOW_SKY_LANE','SNOW_CONE_PACK'):
        row=re.search(r'^'+marker+r' sites=7746300 bytes=(\d+) avoided=(\d+)',s,re.M)
        assert row and 0<int(row[1])<30985200
        assert int(row[1])+int(row[2])==(61970400 if marker=='SNOW_SKY_LANE' else 38731500)
    storm=re.search(r'^SNOW_SKY_PAGES storm=(\d+) sites=7746300',s,re.M)
    assert storm and 0<int(storm[1])<30985200
    assert 'SNOW_WET_FACES pairs=260386 groups=5 bytes=2083096' in s
    assert all(f'SNOW_SEAMS {level} {count}' in s for level,count in
               [(2,8495),(1,11915),(3,7450),(4,4005)])
    assert 'SNOW_COURT_SURVEY ground=1256456 raised=4808' in s
    court=re.search(r'^SNOW_COURT sites=1261264 faces=(\d+) strips=(\d+) bytes=(\d+) quarters=18000',s,re.M)
    assert court and tuple(map(int,court.groups()))==(2543766,37,86822692)
    assert 'SNOW_COURT sites=10780 faces=48188 strips=4 bytes=2883576 quarters=8344 returns=1176' in s
    assert 'SNOW_COURT_TOTAL faces=2591954' in s and 'snow=11501563 court=2591954 driver=' in s
    if '-mpmStream14' in flags:
        survey=re.search(r'^SNOW_SHARED_SURVEY slots=(\d+) bytes=(\d+) avoided=(\d+)',s,re.M)
        assert survey and int(survey[1])>=7746300 and int(survey[2])==int(survey[1])*16 and int(survey[3])>0
    assert 'SNOW_ROUTE High Fidelity' in s and s.count('valley=True')==len(states)
    assert not re.search(r'(?:overflow|invalid)=[1-9]',s)
    live=re.findall(r'^HALL_LIVE (\w+) frame=(\d+) tick=(\d+) builds=(\d+) draws=(\d+) parts=11680 air=(\d+) snow=(\d+)',s,re.M)
    assert len(live)==len(states)
    for i,(p,frame,tick,builds,draws,air,snow) in enumerate(live):
        assert p==states[i]['weather'] and int(snow)>=11501563+2591954
        assert int(draws)>0 and int(builds)>=int(tick)
        if i:assert int(tick)>int(live[i-1][2]) and int(draws)>int(live[i-1][4])
        if p in ('first','steady','squall','continued'):assert int(air)>0
    assert int(live[-1][2])==473
    for shot in captures:
        file=target/(shot['phase']+'-'+shot['view']+'.png')
        assert file.stat().st_mtime_ns>start
        with Image.open(file) as im:
            assert im.size==(2560,1105)
            assert max(b-a for a,b in im.getextrema()[:3])>40
    for t in states:
        p=target/t['weather']/'current.bin'
        assert p.stat().st_size==7746300*8 and fresh(p)
        # Independently recompute from disk, including the final partial pages.
        import hashlib
        check=hashlib.sha256()
        for field in ('current','ageClasses','deviation','previousLeaves'):
            fn=p.with_name(field+'.bin')
            assert fresh(fn)
            with fn.open('rb') as binary:
                while data:=binary.read(1<<20):check.update(data)
        assert check.hexdigest().upper()==t['pre']
        for name,size in [('fragments.bin',48),('fragments.bin.apic',80)]:
            f=p.with_name(name)
            assert f.stat().st_mtime_ns>start and f.stat().st_size==capacity(s)*size
        airborne=p.with_name('air.bin').stat().st_size
        assert airborne%36==0 and (airborne>0)==(t['weather'] not in ['dry','deep','settled'])
    # Never publish a partial bridge capture or old balance alongside new images.
    from jx_audit import verify
    from jx_flux import audit
    record=verify(target)
    coupled=audit(target,record,start)
    from jx_exchange import audit as exchange
    transfers=exchange(target,True)
    if isolated:
        import json
        with trace_path.open() as source:
            trace=list(csv.DictReader(source))
        assert not any(e in s for e in ('Failed to create','OutOfMemoryException','Device lost','D3D11: failed'))
        assert minimum>=2048
        report=dict(record,coupled=coupled,exchange=transfers,
            peakPrivateMiB=max(int(row['unityPrivateMiB']) for row in trace),
            minCommitMiB=minimum,elapsedS=float(trace[-1]['seconds']))
        (D/'bench'/(tag+'.json')).write_text(json.dumps(report,indent=2),'utf8')
    # Keep launch and reserve measurements with the accepted run, not
    # only in the working console which may later contain a failed attempt.
    with log.open('a',encoding='utf8') as output:
        print(f'\nJX_LIVE_ACCEPTED minCommitMiB={minimum} elapsedS={(time.time_ns()-start)/1e9:.2f}',file=output)
    if tag=='jxLiveCheck':
        # The case is a fixed child of this test workspace. Never publish
        # stale files left behind by a previously aborted weather matrix.
        published=D/'jxLive'
        for file in sorted(target.rglob('*')):
            if not file.is_file() or file.stat().st_mtime_ns<start:continue
            if file.is_symlink() or not file.resolve().is_relative_to(target.resolve()):raise RuntimeError('Unexpected case path')
            out=published/file.relative_to(target)
            if not out.resolve().is_relative_to(published.resolve()):raise RuntimeError('Unexpected target path')
            out.parent.mkdir(parents=True,exist_ok=True)
            os.replace(file,out)
        os.replace(log,D/'jxLive.log')
    print('OK',tag,len(states))
if __name__=='__main__':main()