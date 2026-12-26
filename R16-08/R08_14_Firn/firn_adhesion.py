from firn_projection import *
import firn_projection as f
import contextlib,io
def modify(s):
    # Rebuild the single-neighbour control from the saved source fragment.
    if 'else delta+=edgeSlip;' in s:
        i=s.index('            // An unburied, inclined lip')
        s=s[:i]+(B/'adhesion-control.txt').read_text('utf8')+s[s.index('    return d+delta;',i):]
    first=s.index('            // An unburied, inclined lip')
    end=s.index('    return d+delta;',first)
    block=s[first:end].replace('float edgeSlip=0.;','float edgeSlip=0.,adhered=.00245;')
    block=block.replace('float head=bh-bed+z-d;', '''// On a steep unsupported lip the cohesive contact film
                // thins continuously. Both cells use the same donor limit.
                adhered=lerp(.00245,Trial.z,saturate(gate*Trial.w));
                float head=bh-bed+z-d;''')
    block=block.replace('.48*pitch','Trial.y*pitch').replace('.085*fall','Trial.x*fall').replace('high-.00245','high-adhered').replace('d-.00245','d-adhered').replace('z-.00245','z-adhered')
    return 'cbuffer TrialCost:register(b13){float4 Trial;}\n'+s[:first]+block+s[end:]
def scan(test=None):
    for _ in range(35):
        if free_mb()>2400:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for the DX11 roof')
    _,_,table,rows,domain=load()
    nodes,cuts,m,cc,faces=roof_nodes()
    n=len(nodes)
    g=Hardware()
    report={}
    views=test[0] if test else ('outside','drip','edge')
    solid={view:np.concatenate([project(v,t,view,False) for v,t in supports()]) for view in views}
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
        for config in test[1] if test else [(.085,.48,.00245,0.),(.085,.48,.0012,1.),(.085,.48,.0012,.6),(.07,.34,.0012,1.),(.12,.48,.0012,1.),(.10,.29,.00135,1.),(.10,.2,.0012,1.)]:
            if free_mb()<950:raise RuntimeError('External load increased')
            cb=g.buf(16,4,np.array(config,'f4'))
            call(g.c,71,None,(U,13),(U,1),(P,C.byref(cb)))
            run(chain)
            depths=download(g,a,stage,n*4)
            if not report:baseline=depths
            field=download(g,output,points,capacity).reshape(-1,8)
            with contextlib.redirect_stdout(io.StringIO()):
                row={view:(test[2] if test else envelope)(field,faces,view) for view in solid}
            err=abs(float(np.sum(depths.astype('f8')-baseline))/baseline.sum(dtype='f8'))
            diff=abs(depths-baseline)
            row['change']=dict(n=int(np.count_nonzero(diff)),err=err,maxMm=float(diff.max()*1000))
            print(config,[(round(row[j]['peak'],2),round(row[j]['rms'],2)) for j in solid],np.round(field[[201994,202187,202380],7]*1000,3),'n',row['change']['n'],'mass',err,flush=True)
            report[str(config)]=row
    finally:g.close()
    if test:return report
    (B/'adhesion.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':scan()