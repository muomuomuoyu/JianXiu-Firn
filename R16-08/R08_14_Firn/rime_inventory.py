from pathlib import Path
import os,collections,ctypes,stat
D=Path(__file__).resolve().parent
def walk(root):
    for p in root.iterdir():
        s=p.lstat()
        if s.st_file_attributes&stat.FILE_ATTRIBUTE_REPARSE_POINT:
            yield p,None
        elif stat.S_ISDIR(s.st_mode):yield from walk(p)
        else:yield p,s
def size(p,s):
    if s.st_nlink!=1:return 0
    if not s.st_file_attributes&stat.FILE_ATTRIBUTE_COMPRESSED:return s.st_size
    return ctypes.windll.kernel32.GetCompressedFileSizeW(str(p),None)&4294967295
if __name__=='__main__':
    for x in ('09','10','11','12'):
        root=D.parent/f'R08_{x}_Snow'
        for p in root.iterdir():
            if not p.is_dir():continue
            if p.name=='Lab':p=p/'Library'
            if not p.is_dir():continue
            stats=collections.Counter();links=0
            for file,s in walk(p):
                if s is None:links+=1;continue
                stats[file.suffix]+=size(file,s)
            print(x,p.name,round(sum(stats.values())/1048576,1),links,','.join(f'{k}={round(v/1048576)}' for k,v in stats.most_common(3)),flush=True)
