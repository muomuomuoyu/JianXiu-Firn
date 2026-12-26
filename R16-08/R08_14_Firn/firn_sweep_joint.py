"""Paired DX11 response of the measured diagonal support fan. Vary only the film-constrained outflow."""
from firn_weather_mesh import *
import firn_projection as pr
def variants(s):
    orig='return gate*min(.49*max(0.,d-.00125),max(0.,.40*(exit-entry)-.04*dx));'
    assert orig in s
    return 'cbuffer Sweep:register(b13){float rate,floor14,blend14,extra14;}\n'+s.replace(orig,'''float excess=max(0.,.40*(exit-entry)-.04*dx);
    float flow=gate*min(rate*max(0.,d-floor14),excess);
    return flow;''')
def actual(slot):
    return slot=='firCoupled'
def main():
    _,_,table,rows,domain=load()
    nodes,cuts,m,cc,faces=roof_nodes()
    n=len(nodes)
    faces=patched(faces,n,m)
    g=Hardware()
    results={}
    try:
        g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
        capacity=(n+7*m)*32
        a=allocate(g,n*4,0);b=allocate(g,max(m,n,4*cc)*4,1);output=allocate(g,capacity,2)
        points=g.buf(capacity,0)
        run,chain=compile_chain(g,n,m,rows,domain,cc,variants)
        cases=[(.49,.00125),(.78,.00125),(.98,.00125),(.28,.00125),(.0,.00125)]
        params=[g.buf(16,4,np.array([i,j,0,0],'<f4')) for i,j in cases]
        for phase in ('first','deep'):
            start=len(g.refs)
            for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
                data=np.memmap(D/'firCoupled'/phase/(name+'.bin'),'<u4','r')
                assert data.nbytes==stride*count
                g.input(data,slot,stride)
            for tag,cb in zip(cases,params):
                call(g.c,71,None,(U,13),(U,1),(P,C.byref(cb)))
                run(chain)
                field=download(g,output,points,capacity).reshape(-1,8)
                print(phase,tag,'height,depth',np.round(field[[201801,201802,201994,202187,202380],:][:,[1,7]].T*1000,3),flush=True)
                outputKey=phase+'-'+str(tag)
                results[outputKey]={}
                for v in ('edge','drip','outside','inside'):
                    x,X,y,Y=SAMPLES[v]
                    ref=trace(crop(D/'quick','jx-firCoupled-edge-'+phase+'-'+v)[y:Y,x:X],128,1)[0]+y
                    result=envelope(field,faces,v,ref.tolist())
                    results[outputKey][v]=result
            unbind=(P*1)()
            for slot in (2,4,5):call(g.c,67,None,(U,slot),(U,1),(P,unbind))
            while len(g.refs)>start:dx.release(g.refs.pop())
    finally:g.close()
    (B/'sweep-corner.json').write_text(json.dumps(results,indent=2))
if __name__=='__main__':main()