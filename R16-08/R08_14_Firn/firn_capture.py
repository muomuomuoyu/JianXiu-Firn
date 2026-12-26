"""Run ready native HDRP probes in order of available commit. Each child also checks its own guard."""
import argparse,sys,time,subprocess
from pathlib import Path
from full14 import free_mb
D=Path(__file__).resolve().parent
JOBS={
 'roof':(6656,'jx_focus.py mpmLive14 first deep --fixed --eave-only --shared --timber --oblique-check --bounded'),
 'tree':(6656,'jx_twig.py --tree-only --motion --current-only --trace --bounded'),
 'apron':(7424,'jx_focus.py mpmLive14 first deep settled --fixed --apron --strip --shared --timber --bounded'),
 'hall':(9472,'jx_focus.py mpmLive14 dry first steady squall easing deep continued settled --fixed --court --contour-hall --shared --timber --bounded'),
 'live':(13458,'firn_recheck.py live')}
def main():
 p=argparse.ArgumentParser()
 p.add_argument('jobs',choices=JOBS,nargs='+')
 p.add_argument('--wait',type=int,default=135)
 a=p.parse_args()
 jobs=list(dict.fromkeys(a.jobs));left=a.wait;failed=[];passed=[]
 top=0;recent=[]
 while jobs:
  mem=free_mb();top=max(top,mem)
  recent=(recent+[mem])[-3:]
  job=next((x for x in jobs if len(recent)==3 and min(recent)>=JOBS[x][0]),None)
  if not job:
   if left<=0:break
   if left%15==0:print(time.strftime('%H:%M:%S'),'MiB',mem,'pending',jobs,flush=True)
   time.sleep(1);left-=1;continue
  jobs.remove(job);recent.clear()
  print(time.strftime('%H:%M:%S'),'start',job,mem,flush=True)
  file=D/('camera-'+job+'.log')
  with file.open('wb') as f:
   proc=subprocess.run([sys.executable,'-u',*JOBS[job][1].split()],stdout=f,stderr=subprocess.STDOUT,cwd=D)
  print('exit',proc.returncode,job,file.read_text('utf8',errors='replace')[-460:],flush=True)
  (failed if proc.returncode else passed).append(job)
 print('max available MiB',top,'completed',passed,'failed',failed,'blocked',jobs,flush=True)
 if failed or jobs:raise SystemExit(1)
if __name__=='__main__':main()
