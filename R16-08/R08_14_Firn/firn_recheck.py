"""Rerun the same native captures using the final sources, once memory permits.
Use as an XPM run inside R08_14_Firn. No background scheduling or OS tuning."""
import subprocess,sys,json,hashlib,time
from pathlib import Path
from full14 import D,free_mb
if not __debug__:raise SystemExit('Run with assertions enabled')
if D!=Path(r'E:\剑修\暴雪\R16-08\R08_14_Firn') or D.resolve()!=D:raise SystemExit('Wrong lab')
def launch(script,args,tag):
    log=D/(tag+'.log')
    print(tag,'start',free_mb(),flush=True)
    with log.open('w',encoding='utf-8') as out:
        subprocess.run([sys.executable,'-u',str(D/(script+'.py')),*args.split()],cwd=D,stdout=out,stderr=subprocess.STDOUT,check=True)
    print(tag,'complete',free_mb(),flush=True)
def main():
    if len(sys.argv)!=2 or sys.argv[1] not in ('local','hall','live'):raise SystemExit('Choose local, hall or live')
    mode=sys.argv[1]
    if (D/'Lab/Temp/UnityLockfile').exists() or any((D/'jobs').glob('*.job')):raise RuntimeError('Busy project')
    if mode=='local':
        launch('jx_focus','mpmLive14 first deep settled --fixed --apron --strip --shared --timber --bounded','apron-new')
        launch('jx_focus','mpmLive14 first deep --fixed --eave-only --shared --timber --oblique-check --bounded','roof-new')
        launch('contour_metrics','','final-metrics')
        launch('contour_edge','','wood-full')
        launch('firn_roof','','roof-holes')
    if mode=='hall':
        launch('jx_focus','mpmLive14 dry first steady squall easing deep continued settled --fixed --court --contour-hall --shared --timber --bounded','contour-hall')
        launch('contour_review','','hall-review')
    if mode=='live':
        launch('jx_live','--stream --measured --timber --isolated --fir --short-wait','live-final')
        launch('relay_check','firLive','live-review')
    (D/'bench'/('verified-'+mode+'.json')).write_text(json.dumps({'mode':mode,'finished':time.time()},indent=2))
if __name__=='__main__':main()