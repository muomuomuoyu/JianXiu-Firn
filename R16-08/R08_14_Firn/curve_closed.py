"""Whole contact graph in Unity, with deposited and airborne mass independently read back."""
from full14 import D,free_mb,unity
from joint_memory import configure
import json,re,subprocess,time,sys,ctypes as ct
dense='--dense' in sys.argv
name='curve-closed-'+('dense' if dense else 'sparse')
log=D/'bench'/(name+'.log')
args=[str(unity),'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','1','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(log),'-executeMethod','JianXiu.Snow.ContactTrial14.Pack','-force-gfx-direct','-quit','-mpmStream14','-mpmClosed','-firCrest14']
if dense:args.append('-jxDenseMPM14')
compare='--compare' in sys.argv
if compare:
    args.append('-compareLayers14')
    if not dense:
        reference=json.loads((D/'bench/curve-closed-dense.json').read_text())
        assert reference.get('compared') and all((D/'bench/temp'/('curve-compare-'+s+'.f32')).stat().st_size==4*7746300 for s in ('first','deep','settled'))
if (D/'Lab/Temp/UnityLockfile').exists() or free_mb()<7200:raise RuntimeError('No room for an isolated solver')
start=time.time_ns()
stats=(ct.c_size_t*11)()
stats[0]=ct.sizeof(stats)
peak=0
low=free_mb()
with subprocess.Popen(configure(args),cwd=D) as proc:
    while proc.poll() is None:
        if ct.windll.psapi.GetProcessMemoryInfo(ct.c_void_p(int(proc._handle)),ct.byref(stats),ct.sizeof(stats)):
            peak=max(peak,int(stats[9]>>20))
        low=min(low,free_mb())
        if low<2850 and proc.poll() is None:
            proc.terminate();proc.wait(timeout=20)
            from jx_live import retire_batch_lock
            retire_batch_lock(start)
            raise RuntimeError('Insufficient memory')
        time.sleep(.25)
    print('peak',peak,'free',low)
    if proc.returncode:raise subprocess.CalledProcessError(proc.returncode,args)
text=log.read_text('utf8',errors='replace')
assert log.stat().st_mtime_ns>start and 'MPM_CLOSED_OK' in text and not any(e in text for e in ('not set at kernel','out of bounds','InvalidOperationException:','Shader error','error CS','Invalid ComputeBuffer','is not set'))
lines=[s for s in text.splitlines() if s.startswith('MPM_CLOSED ')]
assert len(lines)==3 and text.count('SNOW_MPM sites=570533 ')==3
pages=[s for s in text.splitlines() if s.startswith('SNOW_MPM_PAGES ')]
assert bool(pages)!=dense
spatial=[s for s in text.splitlines() if s.startswith('SNOW_LAYOUT_DIFF ')]
if compare and not dense:assert len(spatial)==3
print(*lines,*spatial,sep='\n')
(D/'bench'/(name+'.json')).write_text(json.dumps(dict(compared=compare,spatial=spatial,peakPrivateMiB=peak,freeMiB=low,stages=lines,pages=pages),indent=2))
