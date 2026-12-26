from firn_projection import *
nodes,cuts,table,rows,domain=load()
n,m=len(nodes),len(cuts)
g=Hardware()
try:
    g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
    capacity=(n+7*m)*32
    a=allocate(g,n*4,0);b=allocate(g,max(m,n)*4,1);output=allocate(g,capacity,2)
    stage=g.buf(n*4,0)
    run,chain=compile_chain(g,n,m,rows,domain)
    for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
        data=np.memmap(D/'firCrest'/'steady'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    run(chain)
    run(['ResetBanks','Surface'])
    out=download(g,output,g.buf(capacity,0),capacity).reshape(-1,8)[:n].copy()
    # Swap the integration footprint alone. Use identical input fields.
    src=read('SnowSolid.compute')
    beforeShader=(B/'driftBase/SnowSolid.compute').read_text('utf8')
    begin='float wetShoulderPath14'
    end='void surfaceAt14'
    old=src[:src.index(begin)]+beforeShader[beforeShader.index(begin):beforeShader.index(end)]+src[src.index(end):]
    import firn_replay as replay
    real=replay.read
    replay.read=lambda key:old if key=='SnowSolid.compute' else real(key)
    run2,chain2=replay.compile_chain(g,n,m,rows,domain)
    assert chain==chain2
    run2(chain2)
    run2(['ResetBanks','Surface'])
    prev=download(g,output,g.buf(capacity,0),capacity).reshape(-1,8)[:n].copy()
    assert np.array_equal(prev[:,:6],out[:,:6]) and np.array_equal(prev[:,7],out[:,7])
    changes=out[:,6]!=prev[:,6]
    assert changes.any() and np.min(out[changes,7])>=.0012
    def path(t):
        tag=t[:,6]
        return np.where(tag>=4.,tag-4.,np.where(tag>=2.,tag-2.,t[:,7]))
    before,after=map(path,(prev,out))
    assert np.min(after[changes])>.0011
    x,y,z=out[:,:3].T
    h,t=np.deg2rad([25.,32.])
    front=np.array([np.sin(h)*np.cos(t),-np.sin(t),np.cos(h)*np.cos(t)])
    right=np.array([np.cos(h),0.,-np.sin(h)])
    up=np.cross(front,right)
    p=out[:,:3]-np.array([3.65,.68,-7.18])+5.25*front
    f=552.5/np.tan(np.deg2rad(34)*.5)
    px=1279.5+f*(p@right)/(p@front);py=552.-f*(p@up)/(p@front)
    band=(py>=423)&(py<=451)&(px>=2285)&(px<=2311)&(abs(px-.882*py-1897)<=16)
    nb=nodes[:,8:12];q=nb[:,1];pairs=band & (q!=np.arange(n)) & (out[:,7]>.0012)&(out[q,7]>.0012)
    result={'input':'firCrest/steady','nodes':n,'changedTags':int(changes.sum()),'geometryNormalDepthBitwiseEqual':True,'regionChanged':int((changes&band).sum()),'regionPairs':int(pairs.sum())}
    for key,v in [('before',before),('after',after)]:
        jump=abs(v[q[pairs]]-v[pairs])*1000
        result[key]=dict(medianMm=float(np.median(v[band]))*1e3,maximumGapMm=float(jump.max()),meanGapMm=float(jump.mean()),minMm=float(v[band].min())*1e3)
    print(result,flush=True)
    for i in np.flatnonzero(pairs)[np.argsort(-abs(after[q[pairs]]-after[pairs]))[:4]]:
        j=i
        for _ in range(3):j=nb[j,0]
        print('id/bed/depth/oldpath/newpath',i,flush=True)
        for _ in range(8):
            print(j,*(np.array([nodes[j,1].view('f4'),out[j,7],before[j],after[j]])*1000).round(2))
            j=nb[j,1]
    (B/'drift-diffusion.json').write_text(json.dumps(result,indent=2))
finally:g.close()