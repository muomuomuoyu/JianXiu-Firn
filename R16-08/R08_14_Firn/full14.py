"""Run a bounded whole-building capture from the private editor, never a long soak."""
from pathlib import Path
import ctypes, time, sys, subprocess
from lab14 import D
unity=Path('E:/Unity/Editors/6000.3.24f1/Editor/Unity.exe')
jobs={
 'stepStudy':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -stopDeep14'),
 'naturalDeep':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -stopDeep14'),
 'drift14':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -saveDeep14 -drumScan -layerSweep14 -jointSuite14'),
 'rollBase':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -columnProbe14 -drumScan'),
 'rollNow':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -jointProbe14'),
 'natural14':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14 -buildingOnly14 -full104 -drumScan -layerSweep14 -jointSuite14'),
 'valley14':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -filmSweep14'),
 'oldFoot':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -columnProbe14 -straightFall14'),
 'freshFoot':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -columnProbe14'),
 'contactB':('SnowRoute','-lite -weatherMatrix -budget14 -burial14 -layerSweep14'),
 'burial':('SnowRoute','-lite -weatherMatrix -budget14 -burial14'),
 'climate':('SnowRoute','-lite -weatherMatrix -budget14 -record14'),
 'serial':('SnowRoute','-lite -weatherMatrix -serial14'),
 'final':('StormFilm','-lite -reviewOnly'),
 'solidWeather':('SnowRoute','-lite -weatherMatrix -budget14'),
 'solidFilm':('StormFilm','-lite -reviewOnly'),
 'solidRoute':('SnowRoute',''),
 'route':('SnowRoute','')
}
def free_mb():
    """Available system commit in MiB, including the paging file."""
    state=(ctypes.c_ulonglong*8)()
    state[0]=ctypes.sizeof(state)
    if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(state)):
        raise OSError('GlobalMemoryStatusEx')
    return state[4]//1048576
_series={'natural14':('contactB',80,{'camera.csv','weather.csv','catchment14.budget.csv','catchment14.stock2','catchment14.children','catchment14.transfers','catchment14.foot'}),
         'valley14':(None,80,{'camera.csv','weather.csv','catchment14.budget.csv','catchment14.stock2','catchment14.children','catchment14.transfers'}),
         'contactB':(None,80,{'camera.csv','weather.csv','catchment14.budget.csv','catchment14.stock2','catchment14.children','catchment14.transfers'}),
         'solidWeather':('climate',48,{'camera.csv','weather.csv','catchment14.budget.csv'}),
         'solidFilm':('final',14,{'readback.csv'}),
         'solidRoute':(None,0,{'timing.csv'})}
_series['drift14']=('natural14',80,_series['natural14'][2])
def publish(root,key,started):
    """Publish only a complete editor pass, keeping previous frames on guard aborts."""
    root=root.resolve()
    reference,count,required=_series[key]
    pending=root/('pending-'+key)
    dest=root/key
    if pending.resolve()!=pending or dest.resolve()!=dest:
        raise RuntimeError('Capture directory may not redirect')
    files=[p for p in pending.iterdir() if p.is_file() and p.stat().st_mtime_ns>=started]
    names={p.name for p in files}
    photos={p.name for p in files if p.suffix=='.png'}
    if len(photos)!=count or not required.issubset(names) or any(p.is_symlink() or p.resolve().parent!=pending for p in files):
        raise RuntimeError('Incomplete outputs for '+key)
    if reference and photos!={p.name for p in (root/reference).glob('*.png')}:
        raise RuntimeError('Different camera set for '+key)
    dest.mkdir(exist_ok=True)
    if key=='contactB':
        sub=pending/'layers'
        if sub.resolve()!=sub:raise RuntimeError('Redirected layer directory')
        layers=[sub/(str(n)+'.png') for n in (7,1031,71 if '-buildingOnly14' in sys.argv else 2055,263,519,1793)]
        if any(p.resolve()!=p or p.stat().st_mtime_ns<started for p in layers):raise RuntimeError('Missing diagnostic')
        for p in layers:p.replace(root/'bench'/('drip-layer-'+p.name))
    if key in ('natural14','drift14'):
        captures=[]
        for sub in ['layers','drum','edge','post']+(['deep'] if key=='drift14' else []):
            a=pending/sub
            b=dest/sub
            if a.resolve()!=a or b.resolve()!=b:raise RuntimeError('Invalid diagnostic path')
            needed={str(i)+'.png' for i in ((7,1031,71,263,519,1793) if sub=='layers' else (7,1825,4103,71,39,8199,0))}
            if sub!='layers':needed.add('vp.txt')
            if sub=='post':needed.update(('catchment14.stock2','catchment14.children'))
            if sub=='deep':needed={'catchment14.stock2','catchment14.children','catchment14.transfers'}
            fresh=[p for p in a.iterdir() if p.resolve()==p and p.is_file() and p.stat().st_mtime_ns>=started]
            if not needed.issubset({p.name for p in fresh}):raise RuntimeError('Missing '+sub)
            b.mkdir(exist_ok=True)
            captures.extend((p,b/p.name) for p in fresh)
        for p,q in captures:p.replace(q)
    for p in files:p.replace(dest/p.name)

def run(key):
    method,args=jobs[key]
    if key=='contactB' and '-buildingOnly14' in sys.argv:args+=' -buildingOnly14 -full104 -filmSweep14'
    log=D/(key+'.attempt.log')
    until=time.monotonic()+(100 if key=='valley14' else 480)
    ready=0
    # Editor checks 11 GiB before entering play, then guards each major
    # allocation and polls during the capture. Always keep failed output
    # separate. The contact route also requires the exchange readback.
    samples=7 if key=='contactB' else 21 if key in _series else 8
    required=13568 if key=='contactB' else 17152 if key in _series else (16128 if key=='burial' or key.endswith('Foot') else 14100)
    if key in ('naturalDeep','stepStudy','drift14'):required,samples=16400,5
    if key=='natural14':required,samples=16400,17
    if key=='valley14':required,samples=16384,5
    while ready<samples:
        if time.monotonic()>=until:raise TimeoutError('No memory headroom or local Unity project already open')
        free=free_mb()
        if ready==0 or ready==samples-1:print('memory',free,'ready',ready,flush=True)
        ready=ready+1 if free>=required and not (D/'Lab/Temp/UnityLockfile').exists() else 0
        if ready<samples:time.sleep(3)
    print('start',key,free,flush=True)
    target='pending-'+key if key in _series else key
    if (D/target).resolve()!=D/target:raise RuntimeError('Capture directory may not redirect')
    command=[str(unity),'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','3','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(log),'-executeMethod',method+'.Start','-force-gfx-mt','-caseId',target,*args.split()]
    if '-buildingOnly14' in args or key=='valley14':
        command[command.index('-force-gfx-mt')]='-force-gfx-direct'
        if '-isolateDetails14' in sys.argv:command.append('-isolateDetails14')
    marker='SNOW_FILM_DONE' if method=='StormFilm' else 'SNOW_ROUTE_DONE'
    before=log.stat().st_mtime_ns if log.exists() else None
    started=time.time_ns()
    status=subprocess.run(command,cwd=D)
    text=log.read_text('utf8',errors='replace') if log.exists() else ''
    if status.returncode or marker not in text or log.stat().st_mtime_ns==before or 'Shader error' in text or 'error CS' in text:
        raise RuntimeError(f'{key} exited {status.returncode} - see {log}')
    if key in _series:publish(D,key,started)
    # Only rotate the successful log after validating completion.
    log.replace(D/(key+'.log'))
    print('finished',key,flush=True)
if __name__=='__main__':
    for job in (x for x in sys.argv[1:] if not x.startswith("-")):
        for attempt in range(3):
            try:
                run(job)
                break
            except RuntimeError as err:
                if job in ("contactB","valley14","rollBase","rollNow","natural14") or attempt==2 or 'exited 12 ' not in str(err):raise
                print('Low memory guard reached',job,'waiting before retry',flush=True)