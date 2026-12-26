"""DX11 roof shoulder regression. Built-in four views and six further poses.
Both runs use identical weather snapshots. The mode gate changes only the
convex shoulder transfer along the two supported axes. No HDRP render.
Use 'views', 'stock', or no argument for both. Results go into bench/.
"""
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parent
F=ROOT if (ROOT/'Lab').exists() else ROOT.parent/'R08_14_Firn'
sys.path.insert(0,str(F))
from firn_splice_mesh import *
import firn_projection as f,contextlib,io
VIEWS=('edge','drip','outside','inside')
def score(fld,face,phase):
    with contextlib.redirect_stdout(io.StringIO()):
        return {v:envelope(fld,face,v,[0.]*(SAMPLES[v][1]-SAMPLES[v][0])) for v in VIEWS}
def formatResult(data):
    return ' '.join('%s=%.3f/%.3f@%d'%(v,q['peak'],q['rms'],q['ids'][q['xy'][0]-SAMPLES[v][0]]) for v,q in data.items())
def setup(g):
    memory(2700)
    _,_,table,rows,domain=load()
    nodes,cuts,m,cc,faces=roof_nodes(2)
    n=len(nodes)
    faces=patched(faces,n,m)
    g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
    capacity=(n+7*m)*32
    a=allocate(g,n*4,0);b=allocate(g,max(m,n,4*cc)*4,1);output=allocate(g,capacity,2)
    points=g.buf(capacity,0);stage=g.buf(n*4,0)
    return nodes,faces,rows,domain,n,m,cc,capacity,a,b,output,points,stage
def submit(g,rows,phase,stock):
    memory(2100)
    for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
        data=np.memmap(stock/phase/(name+'.bin'),'<u4','r')
        assert data.nbytes==stride*count
        g.input(data,slot,stride)
def clear(g,start):
    for slot in (2,4,5):call(g.c,67,None,(U,slot),(U,1),(P,(P*1)()))
    while len(g.refs)>start:dx.release(g.refs.pop())
def held():
    # Fixed independent orbit, same world position, 6 non-development views.
    solid={}
    f.supports=lambda:[(None,None)]
    path={}
    for i,(deg,tilt,dist) in enumerate([(-71,12,2.1),(-77,6,2.8),(-84,10,2.25),(-90,7,2.6),(-97,9,2.2),(-101,12,2.95)]):
        a,b=np.radians([deg,tilt])
        front=np.array([np.sin(a)*np.cos(b),-np.sin(b),np.cos(a)*np.cos(b)])
        right=np.array([np.cos(a),0,-np.sin(a)])
        center=np.array([7.538,8.62,-3.727])
        eye=center-front*dist
        basis=np.stack([right,np.cross(front,right),front])
        path['orbit'+str(i+1)]=(eye,basis)
    f.pose=lambda v:path[v] if v in path else pose(v)
    for v in VIEWS+tuple(path):
        if v in path:SAMPLES[v]=(1255,1294,523,588)
        solid[v]=np.concatenate([project(q,t,v,False) for q,t in supports()])
    f.project=lambda v,t,w,snow:project(v,t,w,snow) if snow else solid[w]
    return tuple(path)
def verify():
    more=held()
    g=Hardware()
    results={}
    try:
        nodes,faces,rows,domain,n,m,cc,capacity,a,b,output,points,stage=setup(g)
        run,chain=compile_chain(g,n,m,rows,domain,cc,lambda s:s)
        cb=[g.buf(16,4,np.array([i,0,0,0],'<u4')) for i in [0,1]]
        for phase in ('first','deep'):
          for stock in (D/'firCrest',flow):
            start=len(g.refs)
            submit(g,rows,phase,stock)
            tag=stock.name+'-'+phase
            results[tag]={}
            for mode in (0,):
                memory(1800)
                call(g.c,71,None,(U,13),(U,1),(P,C.byref(cb[mode])))
                run(chain)
                dep=download(g,a,stage,n*4)
                fld=download(g,output,points,capacity).reshape(-1,8)
                if mode==0:
                    baseline=dep
                    focus=(abs(fld[:,0]-7.5375)<.44)&(abs(fld[:,1]-8.6207)<.33)&(abs(fld[:,2]+3.72)<.5)
                    ids=np.flatnonzero(focus)
                    face=np.searchsorted(ids,faces[focus[faces].all(axis=1)])
                localIds=ids[ids<n]
                close=localIds[np.linalg.norm(fld[localIds,:3]-np.array([7.538,8.62,-3.727]),axis=1)<.029]
                st=np.zeros((len(ids),13),'<u4')
                st[:len(localIds)]=nodes[localIds]
                np.savez_compressed(B/('drift-'+tag+'.npz'),v=fld[ids],faces=face,ids=ids,nodes=st)
                if phase=='first' and stock!=flow:
                    for idx in close:
                        print(idx,(fld[idx,:3]*1e3).round(2), (nodes[idx,1:2].view('<f4')*1e3).round(2), (fld[idx,7]*1e3).round(3),nodes[idx,8:12])
                    for tr in ids[face[np.isin(ids[face], [201994,202187]).any(1)]]:print('tri',tr)
                fld=fld[ids]
                diff=dep.astype('f8')-baseline
                data=score(fld,face,phase)
                if stock!=flow:
                  with contextlib.redirect_stdout(io.StringIO()):
                    for v in more:
                        data[v]=envelope(fld,face,v,[0.]*(SAMPLES[v][1]-SAMPLES[v][0]))
                for v,q in data.items():
                    assert min(q['ids'])>=0,(v,q['ids'])
                    q['ids']=[int(ids[k]) for k in q['ids']]
                    q.pop('unityYAbsPx')
                    q.pop('ref')
                print(tag,mode,formatResult(data),'n',int(np.count_nonzero(diff)),'max',round(float(abs(diff).max()*1000),4),'bal',diff.sum(),flush=True)
                results[tag]['after' if mode else 'before']=data
            clear(g,start)
    finally:g.close()
    out=(ROOT if ROOT!=F else F/'bench')/'drift-ref.json'
    out.write_text(json.dumps(results,indent=2))

from firn_fold_verify import memory
if __name__=="__main__":verify()
