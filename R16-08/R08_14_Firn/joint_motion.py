"""A matched forward/reverse pan on actual unscaled captures."""
from jx_pixels import D,np,json,read
import hashlib
def tracking(mode):
    # Compare successive images at the same ray after a pure yaw.
    # A bilinear footprint is identical for all three variants.
    import re
    from scipy.ndimage import map_coordinates
    log=(D/'core.log').read_text('utf8',errors='replace')
    step=float(re.search('JOINT_MOTION '+mode+r' step=([\d.,]+)',log)[1].replace(',','.'))
    angle=np.deg2rad(step); focal=.71/np.tan(angle)
    y,x=np.mgrid[440:726,1286:1764]
    u=(x+.5-1280)/focal;v=(y+.5-552.5)/focal
    q=[]
    for direction in (1,-1):
        a=2*angle*direction
        depth=np.cos(a)+u*np.sin(a)
        px=1279.5+focal*(u*np.cos(a)-np.sin(a))/depth
        py=552.+focal*v/depth
        seq=range(0,12,2) if direction==1 else range(14,26,2)
        last=None
        for i in seq:
            im=read(f'bench/motion/{mode}-{i}')
            if last is not None:
                after=map_coordinates(im,[py,px],order=1)
                before=last[y,x]
                m=(after<140)|(before<140)
                q.append(float(np.abs(after-before)[m].mean()))
            last=im
    return float(np.mean(q))
def metric(mode):
    rows=[]
    for j in range(0,12,2):
        a,b=[read(f'bench/motion/{mode}-{i}')[440:726,1286:1764] for i in (j,24-j)]
        error=np.abs(a-b)
        mask=(a<140)|(b<140)
        assert np.isfinite(error).all() and mask.sum()>500
        rows.append([np.mean(error[mask]),np.percentile(error[mask],95),
          int(((a<95)!=(b<95)).sum()),np.mean((np.abs(np.diff(a,axis=1)))),
          int((a<95).sum()),float(a.std())])
    average=dict(zip(('returnMAE','returnP95','crossings','detail','dark','contrast'),np.mean(rows,0).tolist()))
    average["motionMAE"]=tracking(mode)
    return dict(mean=average,pairs=rows)
if __name__=='__main__':
    data={s:metric(s) for s in ('smaa','previous','current')}
    for s,record in data.items():print(s,record['mean'])
    a,b=[(D/path/'jx-twig-whorl.bin').read_bytes() for path in ('bench/joint-start','quick')]
    assert a==b and len(a)==5280*66*12
    data['verticesSHA256']=hashlib.sha256(a).hexdigest()
    (D/'bench/joint-motion.json').write_text(json.dumps(data,indent=2,default=float))