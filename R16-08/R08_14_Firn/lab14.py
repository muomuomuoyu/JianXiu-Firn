"""Fast local verification runner for the isolated gallery project. Run through XPM."""
import json,re,time,argparse,subprocess,sys
from pathlib import Path
D=Path(__file__).resolve().parent
LABS=['edge','steps','post','tree','optics','wind']
STAGES=['dry','first','steady','squall','easing','deep']
MODES=['profile','none','bare','snowOnly','solid','clay','unlitSky','depth','geometry','normal','occlusion','grain','castOff','noLayerShadow','legacy','legacyFront','legacyBack','nearest','nearestBack','nearestFront','opaque2','opaque4','opaque6','opaque8','verticalOnly','path14','span14','hemi14','both14','soft14','rough14','oldGraph']
CASES=[('new-a-edge','edge','first'),('new-b-steps','steps','deep'),('new-c-post','post','steady'),('new-d-optics','optics','deep'),('new-e-wind','wind','squall'),('new-f-tree','tree','deep')]
def submit(tag,lab,phase,mode='none',hide=0,light=0,angle=0,gain=1.):
    if not (0.<=gain<=5.):raise ValueError('load sweep')
    if not re.fullmatch('[a-zA-Z0-9_-]+',tag) or tag=='stop':raise ValueError(tag)
    if lab not in LABS+['eave'] or phase not in STAGES or mode not in MODES:raise ValueError([lab,phase,mode])
    if not 0<=hide<512 or abs(light)>360 or abs(angle)>30:raise ValueError('mask or pose')
    if lab=='eave' and (not (D.parent/'R08_14_SnowCore/bench/eave.solid').exists() or mode=='oldGraph'):
        raise ValueError('The upper probe requires extract14.py --upper and the unified graph')
    q=D/'jobs';q.mkdir(exist_ok=True)
    job=q/(tag+'.job')
    if job.exists():raise RuntimeError('Pending request '+tag)
    dst=D/'quick'/(tag+'.json')
    stamp=dst.stat().st_mtime_ns if dst.exists() else 0
    payload=dict(id=tag,lab=lab,phase=phase,mode=mode,hide=hide,light=light,azimuth=angle,gain=gain,frames=9)
    temp=job.with_suffix('.tmp')
    temp.write_text(json.dumps(payload),encoding='utf8')
    temp.replace(job)
    end=time.monotonic()+80
    while time.monotonic()<end:
        if dst.exists() and dst.stat().st_mtime_ns!=stamp:
            try:row=json.loads(dst.read_text('utf8'))
            except (ValueError,OSError):time.sleep(.03);continue
            if row['id']!=tag or not row['visible']:raise ValueError('Blank or invalid capture '+tag)
            print(tag,round(row['total'],1),'ms',flush=True)
            return row
        time.sleep(.04)
    raise TimeoutError('No valid replay. Check core.log and the Unity process.')
def start():
    unity=Path('E:/Unity/Editors/6000.3.24f1/Editor/Unity.exe')
    if not (D.parent/'R08_14_SnowCore/bench/edge.solid').exists() or not (D.parent/'R08_14_SnowCore/climate/deep/current.bin').exists():raise RuntimeError('Missing replay data')
    args=[str(unity),'-batchmode','-disableManagedDebugger','-force-d3d11','-job-worker-count','2','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(D/'core.log'),'-executeMethod','CoreServer14.Start','-force-gfx-mt']
    from full14 import free_mb
    limit=time.monotonic()+300
    while free_mb()<8750:
        if time.monotonic()>limit: raise TimeoutError('No memory headroom for local lab')
        time.sleep(2)
    subprocess.run(args,cwd=D,check=True)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('action',choices=['start','close','shot','six','matrix','check','series'])
    p.add_argument('--lab',choices=LABS+['eave'],default='edge')
    p.add_argument('--phase',choices=STAGES,default='first')
    p.add_argument('--mode',choices=MODES,default='none')
    p.add_argument('--hide',type=int,default=0)
    p.add_argument('--angle',type=float,default=0)
    p.add_argument('--light',type=float,default=0)
    p.add_argument('--tag',default='user')
    a=p.parse_args()
    if a.action=='start':start()
    elif a.action=='close':(D/'jobs/stop.job').write_text('{}')
    elif a.action=='shot':submit(a.tag,a.lab,a.phase,a.mode,a.hide,a.light,a.angle)
    elif a.action=='matrix':
        for mode in ('none','legacyBack','clay','unlitSky','depth','geometry','normal','grain','occlusion','solid','bare','snowOnly'):
            submit('map-'+mode,a.lab,a.phase,mode)
        for mask in [1,2,4,8,16,32,64,128]:submit('map-hide'+str(mask),a.lab,a.phase,'none',mask)
    elif a.action=='series':
        for lab in LABS:
            for stage in STAGES:submit('series-'+lab+'-'+stage,lab,stage)
    elif a.action=='six':
        startTime=time.perf_counter()
        rows=[submit(*c) for c in CASES]
        elapsed=time.perf_counter()-startTime
        report=dict(seconds=elapsed,six=rows)
        (D/'bench/six.json').write_text(json.dumps(report,indent=2))
        print('end-to-end',round(elapsed,3))
    else:
        for task in [['publish14'],['transport14'],['contact_field14'],['trace14'],['audit14','full','six'],['rollup14'],['review14']]:
            subprocess.run([sys.executable,str(D/(task[0]+'.py')),*task[1:]],cwd=D,check=True)