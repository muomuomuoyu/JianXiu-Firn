"""Frozen-tree replay uses its own original anchors, never the active hall."""
from lab14 import D,json,time,start
from PIL import Image
def temporal(mode):
    # history, sharpen, anti-flicker, velocity rejection, jitter,
    # post-sharpen ringing clamp, separate post-sharpen mode
    base=[.84,.34,.60,.55,1.,0.,0.]
    import sys
    if mode.startswith('arc4') and '--continuous' in sys.argv:
        h,anti,motion,sharp,jitter={'arc4Short':(.866,.10,.08,.443,1.),'arc4Base':(.89,.16,.12,.48,1.),
            'arc4Long':(.915,.22,.15,.57,1.),'arc4Strong':(.895,.1,.38,.49,.92),
            'arc4Ring':(.885,.12,.47,.49,.86)}[mode]
        return [h,sharp,anti,motion,jitter,.85,1.]
    if mode.startswith('arc4') and '--response' in sys.argv:
        history,clamp,sh={'arc4Short':(.866,.10,.443),'arc4Base':(.85,.10,.443),
            'arc4Long':(.84,.055,.443),'arc4Strong':(.85,.25,.39),'arc4Ring':(.866,.10,.39)}[mode]
        return [history,sh,clamp,.55,1.,.85,1.]
    if mode.startswith('arc4') and '--crest' in sys.argv:
        # Keep high TAA, post sharpen and the native sampling pattern.
        history,clamp,speed={'arc4Short':(.866,.10,.55),'arc4Base':(.90,.10,.55),
            'arc4Long':(.925,.10,.55),'arc4Strong':(.925,.50,.55),'arc4Ring':(.925,.50,.18)}[mode]
        return [history,.443,clamp,speed,1.,.85,1.]
    if mode.startswith('arc4') and '--tip-tests' in sys.argv:
        # Keep high TAA, post sharpen and motion rejection fixed. Bound
        # the sampling excursion across a subpixel terminal blade.
        j={'arc4Short':.68,'arc4Base':1.,'arc4Long':.94,'arc4Strong':.84,'arc4Ring':.77}[mode]
        return [.866,.443,.10,.55,j,.85,1.]
    if mode.startswith('arc4') and '--fir-edges' in sys.argv:
        # Keep the projection, native sample count and velocity rejection fixed.
        h,s={'arc4Short':(.866,.439),'arc4Base':(.866,.443),'arc4Long':(.868,.445),
             'arc4Strong':(.870,.450),'arc4Ring':(.872,.454)}[mode]
        return [h,s,.1,.55,1.,.85,1.]
    if mode.startswith('arc4') and '--variance' in sys.argv:
        h,s,a,r={'arc4Short':(.865,.449,.075,.85),'arc4Base':(.869,.452,.04,.85),
                 'arc4Long':(.872,.46,.015,.85),'arc4Strong':(.865,.466,.18,.85),
                 'arc4Ring':(.872,.45,.1,.76)}[mode]
        return [h,s,a,.55,1.,r,1.]
    if mode.startswith('arc4') and '--rime' in sys.argv:
        h,s,r,j={'arc4Short':(.867,.435,.85,.82),'arc4Base':(.86,.43,.85,.72),
                 'arc4Long':(.875,.445,.85,.85),'arc4Strong':(.865,.46,.85,.9),
                 'arc4Ring':(.873,.47,.90,.70)}[mode]
        return [h,s,.1,.55,j,r,1.]
    if mode.startswith('arc4') and '--frost' in sys.argv:
        h,s,r={'arc4Short':(.865,.435,.85),'arc4Base':(.867,.447,.83),
               'arc4Long':(.874,.43,.815),'arc4Strong':(.875,.445,.85),
               'arc4Ring':(.871,.413,.80)}[mode]
        return [h,s,.1,.55,1.,r,1.]
    if mode.startswith('arc4') and '--quill' in sys.argv:
        h,s,a,r,j={'arc4Short':(.865,.36,.1,.91,1.),'arc4Base':(.87,.36,.1,.90,1.),
                   'arc4Long':(.88,.37,.10,.95,1.),'arc4Strong':(.87,.37,.18,.97,1.),
                   'arc4Ring':(.872,.35,.10,.95,1.)}[mode]
        return [h,s,a,.55,j,r,1.]
    if mode.startswith('arc4') and '--glint' in sys.argv:
        h,s,a,r,j={'arc4Short':(.84,.34,.10,.80,1.),'arc4Base':(.85,.33,.10,.75,1.),
                   'arc4Long':(.86,.34,.10,.82,1.),'arc4Strong':(.85,.34,.18,.78,1.),
                   'arc4Ring':(.86,.32,.10,.77,.94)}[mode]
        return [h,s,a,.55,j,r,1.]
    if mode.startswith('arc4'):
        return [.86 if mode=='arc4Short' else .88 if mode=='arc4Long' else .87,
            .52 if mode=='arc4Strong' else .33,.10,.55,1.,.65 if mode=='arc4Ring' else 1.,1.]
    if mode.startswith('arc3'):
        if mode in ('arc3Post','arc3Fine'):return [.89,.22 if mode=='arc3Post' else .25,.1,.55,1.,1.,1.]
        return [.86 if mode=='arc3Light' else .87,.31 if mode=='arc3Lean' else .34,.10,*base[3:]]
    if mode.startswith('arc2'):
        if mode in ('arc2Soft','arc2Grain'):return [.91,.05 if mode=='arc2Soft' else .16,.21,.55,1.,1.,1.]
        if mode=='arc2Turn':return [.88,.38,0.,.18,*base[4:]]
        return [.92 if mode=='arc2Hold' else .89,.46 if mode in ('arc2Hold','arc2Crisp') else .34,
                .21,0. if mode=='arc2Reject' else .55,*base[4:]]
    if mode=='arcWeak':return [.86,.34,0.,*base[3:]]
    if mode in ('arcClamp','arcStable'):base[2]=.18
    if mode in ('arcJitter','arcStable'):base[4]=.76
    if mode in ('arcPost','arcStable'):base[6]=1.
    return base
def main():
    q=D/'jobs'
    if list(q.glob('*.job')) or (D/'Lab/Temp/UnityLockfile').exists():
        raise RuntimeError('Another lab session is active')
    todo=[dict(id='jx-twig-'+p,lab='tree',phase=p,mode='none',gain=1.,frames=20)
        for p in ('dry','first','deep')]
    todo.append(dict(id='jx-twig-whorl',lab='tree',view='whorl',phase='deep',mode='none',gain=1.,frames=20))
    import sys
    moving='--motion' in sys.argv
    variants=(['current'] if '--current-only' in sys.argv else ['smaa','previous','current']) if moving else []
    if '--arc' in sys.argv:
        variants=['arcBase','arcClamp','arcPost','arcJitter','arcWeak','arcStable']
    if '--arc2' in sys.argv:
        variants=['arc2Mix','arc2Reject','arc2Hold','arc2Crisp','arc2Soft','arc2Grain','arc2Turn']
    if '--arc3' in sys.argv:
        variants=['arc3Base','arc3Light','arc3Lean','arc3Post','arc3Fine']
    if '--arc4' in sys.argv:
        variants=['arc4Short','arc4Base','arc4Long','arc4Strong','arc4Ring']
    if '--variants' in sys.argv:variants+=['history','reject','variance','filter']
    if '--weights' in sys.argv:variants+=['light','medium','short','neutral']
    if moving:todo.extend(dict(todo[-1],id='jx-track-'+mode,motion=mode,
                       temporal=temporal(mode) if mode.startswith('arc') else None) for mode in variants)
    files=[]
    try:
        for j in todo+[{'id':'stop'}]:
            p=q/(j['id']+'.job')
            with p.open('x') as out:json.dump(j,out)
            files.append(p)
        now=time.time_ns()
        import os,sys
        isolated='--tree-only' in sys.argv
        stage=D/'bench/focus-stage' if isolated else D/'quick'
        motion=stage/'motion' if isolated else D/'bench/motion'
        publish=[]
        if isolated:
            assert stage.resolve()==stage and motion.resolve()==motion
        if '--trace' in sys.argv:os.environ['JX_TRACE_SPRIG']='1'
        if '--retire' in sys.argv:
            assert '--tree-only' in sys.argv
            os.environ['JX_RETIRE14']='1'
        if '--tree-only' in sys.argv:
            # One immutable tree. No weather matrix, hall, survey or deck.
            # Use a direct graphics queue with a single editor worker.
            from full14 import free_mb,unity
            import subprocess
            since=time.monotonic();ready=0
            while ready<3:
                size=free_mb()
                ready=ready+1 if size>=8300 else 0
                print('available commit MiB',size,flush=True)
                if time.monotonic()-since>(24 if '--bounded' in sys.argv else 110):raise TimeoutError('No single tree headroom')
                if ready<3:time.sleep(2)
            args=[str(unity),'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','1','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(D/'core.log'),'-executeMethod','CoreServer14.Start','-force-gfx-direct','-jxGuard14','-jxStage14']
            print('single tree initial MiB',size,flush=True)
            from joint_memory import configure
            with subprocess.Popen(configure(args),cwd=D) as process:
                low=size
                while process.poll() is None:
                    low=min(low,free_mb())
                    if low<2560 and process.poll() is None:
                        process.terminate()
                        process.wait(timeout=20)
                        from jx_live import retire_batch_lock
                        retire_batch_lock(now)
                        raise RuntimeError(f'Tree capture aborted at {low} MiB commit headroom')
                    time.sleep(.25)
                print('minimum free MiB',low,flush=True)
                if process.returncode:raise subprocess.CalledProcessError(process.returncode,args)
        else:start()
        if '--trace' in sys.argv:
            file=stage/'jx-twig-whorl.bin'
            for ext,expected in [('',1320*264*12),('.joints',1320*66*12)]:
                source=stage/(file.name+ext)
                assert source.stat().st_mtime_ns>now and source.stat().st_size==expected
                publish.append((source,D/'quick'/source.name))
            assert file.stat().st_mtime_ns>now and file.stat().st_size==1320*4*66*12
        log=(D/'core.log').read_text('utf8',errors='replace')
        assert 'CORE14 DONE' in log and not any(e in log for e in ('not set at kernel','InvalidOperationException:','Shader error','error CS','out of bounds'))
        if '--retire' in sys.argv:
            assert 'SNOW_NEEDLE_RETIRE reused=1 released=1 restored=1 idleFrames=240' in log
            assert log.count('SNOW_NEEDLE_SLOT index=0 ')==2
            for ext in ('','.joints'):
                a,b=(D/'bench'/('bond-retire.'+side+ext) for side in ('before','after'))
                assert min(a.stat().st_mtime_ns,b.stat().st_mtime_ns)>now
                assert a.read_bytes()==b.read_bytes() and a.stat().st_size>0
                print('recreated identical geometry',ext or 'shell',a.stat().st_size)
        for job in todo:
            if 'motion' in job:
                assert 'JOINT_MOTION '+job['motion'] in log
                for n in range(0,25,2):
                    if n==12:continue
                    frame=motion/(job['motion']+'-'+str(n)+'.png')
                    publish.append((frame,D/'bench/motion'/frame.name))
                    assert frame.stat().st_mtime_ns>now
                    with Image.open(frame) as im:assert im.size==(2560,1105)
                continue
            name=job['id']
            fi=stage/(name+'.png')
            for path in (fi,fi.with_suffix('.json')):
                assert path.stat().st_mtime_ns>now
                publish.append((path,D/'quick'/path.name))
            assert fi.stat().st_mtime_ns>now
            with Image.open(fi) as im:assert im.size==(2560,1105) and max(b-a for a,b in im.getextrema()[:3])>60
            row=json.loads(fi.with_suffix('.json').read_text('utf8'))
            assert row['visible']
            print(name,row['total'])
        if isolated:
            for src,dst in publish:
                if dst.resolve()!=dst or src.resolve()!=src:raise ValueError('Unsafe tree path')
            for src,dst in publish:os.replace(src,dst)
    finally:
        for p in files:
            if p.exists():p.unlink()
if __name__=='__main__':main()