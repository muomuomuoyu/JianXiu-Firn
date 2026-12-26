from firn_projection import *
import firn_projection as f
import contextlib,io
def modify(s):
    first=s.index('            // An unburied, inclined lip')
    end=s.index('            if(abs(bh-bed)<.008){',first)
    block=s[first:end].replace('.48*pitch','Trial.y*pitch').replace('.085*fall','Trial.x*fall').replace('.00245','Trial.z').replace('2.1,4.,min','2.1,Trial.w,min')
    return 'cbuffer TrialCost:register(b13){float4 Trial;}\n'+s[:first]+block+s[end:]
def scan():
    for _ in range(35):
        if free_mb()>2400:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for the DX11 roof')
    _,_,table,rows,domain=load()
    nodes,cuts,m,cc,faces=roof_nodes()
    n=len(nodes)
    g=Hardware()
    report={}
    solid={view:np.concatenate([project(v,t,view,False) for v,t in supports()]) for view in ('outside','drip','edge')}
    f.supports=lambda:[(None,None)]
    f.project=lambda v,t,w,snow:project(v,t,w,snow) if snow else solid[w]
    try:
        g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
        capacity=(n+7*m)*32
        a=allocate(g,n*4,0);b=allocate(g,max(m,n,4*cc)*4,1);output=allocate(g,capacity,2)
        points=g.buf(capacity,0);stage=g.buf(n*4,0)
        run,chain=compile_chain(g,n,m,rows,domain,cc,modify)
        for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
            data=np.memmap(flow/'deep'/(name+'.bin'),'<u4','r')
            assert data.nbytes==stride*count
            g.input(data,slot,stride)
        for config in [(0,.48,.00245,4.),(.085,.48,.00245,4.),(.045,.5,.00245,4.),(.16,.42,.0018,4.),(.075,.32,.0018,5.),(.045,.36,.0021,6.),(.15,.55,.0021,6.)]:
            if free_mb()<950:raise RuntimeError('External load increased')
            cb=g.buf(16,4,np.array(config,'f4'))
            call(g.c,71,None,(U,13),(U,1),(P,C.byref(cb)))
            run(chain)
            depths=download(g,a,stage,n*4)
            if config[0]==0:baseline=depths
            field=download(g,output,points,capacity).reshape(-1,8)
            with contextlib.redirect_stdout(io.StringIO()):
                row={view:envelope(field,faces,view) for view in solid}
            err=abs(float(np.sum(depths.astype('f8')-baseline))/baseline.sum(dtype='f8'))
            diff=abs(depths-baseline)
            row['change']=dict(n=int(np.count_nonzero(diff)),err=err,maxMm=float(diff.max()*1000))
            print(config,[(round(row[j]['peak'],2),round(row[j]['rms'],2)) for j in solid],np.round(field[[201994,202187,202380],7]*1000,3),'n',row['change']['n'],'mass',err,flush=True)
            report[str(config)]=row
    finally:g.close()
    (B/'slope-test.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':scan()