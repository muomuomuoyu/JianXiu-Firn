"""Lossless NTFS sharing of closed pages while a second matrix is captured."""
from rime_inventory import D,size
import csv,hashlib,json,os,stat
from pathlib import Path
class VerifiedPages:
    def __init__(self,target,start):
        self.target=target
        assert D==Path(r'E:\剑修\暴雪\R16-08\R08_14_Firn')
        assert target.resolve()==target and target==D/'replayB'
        self.reference=D/'firLive'
        self.manifest=D/'bench/replayB-pages.json'
        self.start=start
        with (self.reference/'camera.csv').open(encoding='utf-8-sig') as f:
            self.expected={x['weather']:x['pre'] for x in csv.DictReader(f) if x['pre']==x['post']}
        self.checked=set()
        self.pages={}
    def fresh(self,path):
        if path not in self.pages:return path.stat().st_mtime_ns>self.start
        item=self.pages[path]
        return item['written']>self.start and path.samefile(D/item['source'])
    def tick(self):
        # The editor appends a row only after both snapshots and every
        # camera have finished. Never read an open state from the next row.
        camera=self.target/'camera.csv'
        if not camera.exists() or camera.stat().st_mtime_ns<=self.start:return
        with camera.open(encoding='utf-8-sig') as f:
            rows=list(csv.DictReader(f))
        for row in rows:
            phase=row['weather']
            if phase in self.checked or phase not in self.expected:continue
            if phase not in 'dry first steady squall easing deep continued settled'.split():continue
            if not row['pre']==row['post']==self.expected[phase]:continue
            self.checked.add(phase)
            batch=[]
            for field in ('current','deviation','ageClasses','previousLeaves'):
                p=self.target/phase/(field+'.bin')
                q=self.reference/phase/p.name
                if any(u.resolve()!=u or u.lstat().st_file_attributes&stat.FILE_ATTRIBUTE_REPARSE_POINT
                       for f in (p,q) for u in (f,f.parent,f.parent.parent)):return
                t=p.stat()
                if t.st_nlink!=1 or t.st_mtime_ns<=self.start or q.stat().st_size!=t.st_size:return
                if not stat.S_ISREG(t.st_mode) or not q.is_file():return
                digest=hashlib.sha256()
                with p.open('rb') as a,q.open('rb') as b:
                    while chunk:=a.read(1048576):
                        if chunk!=b.read(len(chunk)):return
                        digest.update(chunk)
                    if b.read(1):return
                batch.append((p,q,t,digest.hexdigest()))
            for p,q,t,h in batch:
                # Reading on a volume with NTFS access times enabled
                # changes atime. Check identity and content metadata only.
                u=p.stat()
                if (u.st_dev,u.st_ino,u.st_size,u.st_mtime_ns)!=(t.st_dev,t.st_ino,t.st_size,t.st_mtime_ns):return
                if u.st_nlink!=1 or p.resolve()!=p:return
                tmp=p.with_suffix('.rime-link')
                os.link(q,tmp)
                try:
                    n=size(p,t)
                    os.replace(tmp,p)
                finally:
                    if tmp.exists() and tmp.samefile(q):tmp.unlink()
                self.pages[p]=dict(path=p.relative_to(D).as_posix(),source=q.relative_to(D).as_posix(),sha256=h,written=t.st_mtime_ns,bytes=n)
            self.manifest.write_text(json.dumps(list(self.pages.values()),indent=2))