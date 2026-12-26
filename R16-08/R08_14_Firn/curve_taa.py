from drift_tip import compare
for mode in ('arc4Short','arc4Base','arc4Long','arc4Strong','arc4Ring'):
    print(mode,flush=True)
    compare(mode)
    """Spatial detail checks in the four fixed branch windows, plus global light and snow controls."""
    from jx_pixels import D,np,json,read
    patches=dict(central=(1286,440,478,286),left=(502,240,599,380),upper=(1090,50,646,298),tips=(1712,742,265,154))
    data={k:[] for k in patches}
    for t in (*range(0,12,2),*range(14,26,2)):
        a,b=[read(f'bench/{side}/{x}-{t}') for side,x in [('driftBase','current'),('motion',mode)]]
        for name,(x,y,w,h) in patches.items():
            area=np.s_[y:y+h,x:x+w]
            values=[]
            for im in (a[area],b[area]):
                g=np.hypot(*np.gradient(im))
                values.append([float(im.mean()),float(im.std()),float((im<140).mean()),float(g.mean()),float(np.quantile(g,.95))])
            data[name].append(values)
    result={}
    for name,rows in data.items():
        first,second=np.mean(rows,axis=0)
        result[name]=dict(zip(('mean','std','under140','gradient','gradient95'),np.stack([first,second],axis=-1).tolist()))
        print(name, np.round(second/first,4))
    