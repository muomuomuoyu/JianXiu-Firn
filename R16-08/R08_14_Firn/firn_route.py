"""Isolate the second-hop flux in SlumpAB on reciprocal, wet, 7.5 mm chains."""
from firn_replay import *
def experiment():
    if free_mb()<1650:raise RuntimeError('Insufficient commit for the probe')
    # 5x3 cells per patch. Both channels include opposing chains. Elevated
    # neighbours form a lower pocket in the second half of the cases.
    cases=[(p,rev,z) for p in (False,True) for rev in (False,True) for z in (4.,20.,10.,0.)]
    n=len(cases)*15
    nodes=np.zeros((n,13),'<u4')
    nodes[:,3]=(75<<24)|1
    seed=np.zeros(n,'f4')
    for i,(pocket,rev,mid) in enumerate(cases):
        j=15*i
        row=np.arange(j,j+15).reshape(3,5)
        if rev:row=row[:,::-1]
        y=nodes[:,1].view('f4')
        y[row]=-.028
        y[row[1,1:4]]=[.012,.006,0]
        if pocket:y[row[0,3]]=y[row[1,4]]=.024
        seed[row[1,1:4]]=np.array([4.,mid,3.])*1e-3
        for k in range(j,j+15):
            u,v=divmod(k-j,5)
            nodes[k,8:12]=[k-(v>0),k+(v<4),k-5*(u>0),k+5*(u<2)]
    g=Hardware()
    try:
        g.input(nodes,0)
        a=g.buf(seed.nbytes,128,seed)
        desc=(U*5)(39,1,0,n,1)
        v=g.create(8,(P,a),(P,desc))
        call(g.c,68,None,(U,0),(U,1),(P,C.byref(v)),(P,None))
        b=allocate(g,n*4,1)
        stage=g.buf(n*4,0)
        def run(mode):
            def variant(s):
                if mode=='old':
                    start=s.index('            // A monotonic bed alone')
                    end=s.index('            // Powder feeding',start)
                    s=s[:start]+'            float channel=1.;\n            if(r>0 && (sill>max(bh,bed)+.003||sill<min(bh,bed)-.003))continue;\n'+s[end:]
                if mode=='local':
                    pos=s.index('float slumpTile14(')
                    s=s[:pos]+s[pos:].replace('r=0;r<2;r++','r=0;r<1;r++',1)
                return s
            execute,_=compile_chain(g,n,1,1,(0.,0.,0.),1,variant)
            execute(['SlumpAB'])
            return download(g,b,stage,n*4).reshape(-1,15)
        local,old,current=map(run,('local','old','active'))
        assert abs(current.sum(1)-seed.reshape(-1,15).sum(1)).max()<1.e-8
        report=[]
        for i,(pit,rev,h) in enumerate(cases):
            j=6 if rev else 8
            x,y=[float((a[i,j]-local[i,j])*1000.) for a in (old,current)]
            if h==4:assert abs(x-y)<1.e-5 and y>.001
            if h>=10:assert x>.001 and abs(y)<1.e-6
            if not h:assert abs(x)+abs(y)<1.e-6
            report.append(dict(pocket=pit,reverse=rev,midMm=h,oldMm=x,activeMm=y))
            print(pit,rev,h,x,y,flush=True)
        (B/'two-cell.json').write_text(json.dumps(report,indent=2))
    finally:g.close()
if __name__=='__main__':experiment()
