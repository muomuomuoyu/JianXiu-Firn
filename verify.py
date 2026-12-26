"""Reproduce native-image measurements with standard Python 3.9+ only.
This script reads measured samples. Running it never renders a changed shader."""
from pathlib import Path
from bisect import bisect_right
from math import hypot,atan2,exp,cos,sin,tan,pi,ceil,floor,isclose
import hashlib,json,sys
D=Path(__file__).resolve().parent
F=D/'R16-08/R08_14_Firn'
def read(p):return json.loads(Path(p).read_text('utf-8'))
def require(condition,msg):
    if not condition:raise ValueError(msg)
def check():
    index=read(D/'FILES.json')
    names=set()
    for name,(expected,size) in index.items():
        p=D/name
        require(not p.is_symlink() and p.resolve().is_relative_to(D) and p.is_file(),'missing or linked '+name)
        require(name.casefold() not in names and p.stat().st_size==size,'duplicate or size change '+name)
        names.add(name.casefold())
        h=hashlib.sha256()
        with p.open('rb') as src:
            while block:=src.read(1048576):h.update(block)
        require(h.hexdigest()==expected,'changed '+name)
    print('SHA256 OK',len(names),'files',sum(row[1] for row in index.values()),'bytes')
def samples(name):
    meta=info['items'][name]
    data=(D/'observations'/(name+'.u8')).read_bytes()
    x0,y0,w,h=meta['rect']
    require(len(data)==w*h and hashlib.sha256(data).hexdigest()==meta['sha256'],name)
    def get(x,y):
        if not (x0<=x<x0+w and y0<=y<y0+h):raise IndexError((x,y))
        return data[(y-y0)*w+x-x0]
    return get
def peak(label,level=128,sigma=1.):
    # Same iso-intensity interpolation, equal arc spacing and reflected
    # Gaussian as the native image audits. No screenshot processing required.
    g=samples(label)
    x0,y0,w,h=info['items'][label]['rect']
    ys=[]
    for x in range(x0,x0+w):
        y=next(y for y in range(y0,y0+h) if g(x,y)>level)
        below=g(x,y-1)
        ys.append(y-1-y0+(level-below)/(g(x,y)-below))
    lengths=[0.]
    for p,q in zip(ys,ys[1:]):lengths.append(lengths[-1]+hypot(p-q,1))
    xx=[];yy=[]
    for r in range(ceil(lengths[-1])):
        k=bisect_right(lengths,r)-1
        mix=(r-lengths[k])/(lengths[k+1]-lengths[k])
        xx.append(k+mix);yy.append((1-mix)*ys[k]+mix*ys[k+1])
    radius=int(4*sigma+.5)
    kernel=[(k,exp(-.5*(k/sigma)**2)) for k in range(-radius,radius+1)]
    norm=sum(a for _,a in kernel)
    def smooth(v):
        n=len(v)
        def mirror(i):
            j=i%(2*n)
            return j if j<n else 2*n-1-j
        return [sum(a*v[mirror(i+k)] for k,a in kernel)/norm for i in range(n)]
    x,y=map(smooth,(xx,yy))
    angles=[atan2(y[i+1]-y[i],x[i+1]-x[i]) for i in range(len(x)-1)][2:-2]
    return round(max(abs(a-b)*180/pi for a,b in zip(angles,angles[1:])),3)
def rail(key):
    g=samples(key)
    return sum(g(round(.882*y+1897)+dx,y)<150 for y in range(254,548) for dx in range(-16,17))
def tip_motion():
    angle=info['yawStepDeg']*pi/180
    focal=.71/tan(angle)
    coordinates=[(x,y) for y in range(742,896) for x in range(1712,1977)]
    def warped(a):
        rows=[]
        for x,y in coordinates:
            u=(x+.5-1280)/focal;v=(y+.5-552.5)/focal
            depth=cos(a)+u*sin(a)
            px=1279.5+focal*(u*cos(a)-sin(a))/depth
            py=552.+focal*v/depth
            i,j=floor(px),floor(py)
            rows.append((x,y,i,j,px-i,py-j))
        return rows
    lens=[warped(2*angle),warped(-2*angle)]
    imgs={i:[samples('tips-%s-%d'%(s,i)) for s in ('before','current')] for i in info['frames']}
    def err(i,j,mode):
        a,b=imgs[i];c,d=imgs[j]
        ea=eb=n=0
        if mode<0:
            it=((a(x,y),b(x,y),c(x,y),d(x,y)) for x,y in coordinates)
        else:
            def at(g,x,y,w,h):
                return (1-h)*((1-w)*g(x,y)+w*g(x+1,y))+h*((1-w)*g(x,y+1)+w*g(x+1,y+1))
            it=((at(a,x0,y0,w,h),at(b,x0,y0,w,h),c(x,y),d(x,y)) for x,y,x0,y0,w,h in lens[mode])
        for p,q,r,s in it:
            if min(p,q,r,s)<140:
                ea+=abs(p-r);eb+=abs(q-s);n+=1
        return ea/n,eb/n
    def mean(rows):return [sum(a)/len(a) for a in zip(*rows)]
    return {'return':mean([err(i,24-i,-1) for i in info['frames'] if i<12]),
            'motion':mean([err(i,i-2,int(i>12)) for i in info['frames'] if i not in (0,14)])}
def main():
    if '--all' in sys.argv:check()
    print('Replaying recorded measurements only. Before -> current')
    hall=read(F/'bench/drift-hall.json')
    local=read(F/'bench/drift-local-image.json')
    for view in ('edge','drip','local'):
        values=[peak(view+'-'+s) for s in ('before','current')]
        row=local['first-edge'] if view=='local' else hall['jx-hall-edge-first-'+view+'.png']['turn']
        expect=[m['maximum'] for m in row]
        print(view,values, 'degrees')
        require(values==expect,(view,values,expect))
    counts=[rail('rail-'+s) for s in ('before','current')]
    print('steady rail',counts,'pixels')
    require(counts==[q[1] for q in hall['jx-hall-steps-steady-steps.png']['rail']],'rail')
    truth=read(F/'bench/drift-tip.json')['tips']
    for k,pair in tip_motion().items():
        print('tips '+k,[round(q,6) for q in pair])
        require(all(isclose(actual,target,abs_tol=1.e-6) for actual,target in zip(pair,truth[k])),(pair,truth[k]))
    print('OBSERVATIONS OK. No Unity, physics or modified code has been executed.')
if __name__=='__main__':
    info=read(D/'observations/index.json')
    main()
