"""Replay the actual surveyed flight to the row where it joins the court.
No raster, no camera reprojection in the solver. Use the same D3D11 kernels
and field inputs as the Unity run, ending before AttachCourt14 & shading."""
from joint_hardware import Hardware,dx,call,I,U,P,C
from compile13 import compile_shader,read,D
from full14 import free_mb
import json,numpy as np,struct,re,sys,time,hashlib
B=D/'bench'
flight=D/'Lab/Assets/StreamingAssets/Flight14.bytes'
cells=D.parent/'R08_14_SnowCore/Lab/Assets/StreamingAssets/SnowLayers/Gallery.bin.cells'
flow=D.parent/'R08_14_Flow/jxLive'
def load():
    with flight.open('rb') as f:
        assert f.read(8)==b'JXFLGT02'
        digest=f.read(32)
        level,n,m,tri,x,y,z,X,Y,Z,batches=struct.unpack('<4I6fI',f.read(44))
        off=f.tell()+28*batches
        assert n==453866 and off+52*n+24*m+12*tri==flight.stat().st_size
    with cells.open('rb') as f:
        f.read(8)
        count,rows=struct.unpack('<II',f.read(8))
        assert f.read(32)==digest and count==7746300 and rows*16==27866576
        ids=np.fromfile(f,'<u4',rows)
        assert ids[-1]<count and np.all(ids[1:]>ids[:-1])
    table=np.zeros(((count+31)//32,2),'<u4')
    np.bitwise_or.at(table[:,1],ids>>5,1<<(ids&31))
    table[:,0]=np.searchsorted(ids,np.arange(0,count,32,dtype='u4'))
    nodes=np.memmap(flight,'<u4','r',offset=off,shape=(n,13))
    cuts=np.memmap(flight,'<u4','r',offset=off+52*n,shape=(m,6))
    assert nodes[:,8:12].max()<n
    print('survey',n,m,tri,count,rows,'bounds',x,z,X,Z,flush=True)
    return nodes,cuts,table,rows,(z,Z,max(abs(x),abs(X)))
def timber_seats(n,m):
    with (flight.parent/'TimberSeat14.bytes').open('rb') as f:
        assert f.read(8)==b'JXSEAT01'
        with flight.open('rb') as fl:assert f.read(32)==fl.read(40)[8:]
        for lv in range(1,5):
            level,num,k,size=struct.unpack('<4I',f.read(16))
            assert lv==level and 5*size<=num
            data=np.fromfile(f,'<u4',size*8).reshape(-1,8)
            if (n,m)==(num,k):
                assert np.unique(data[:,:5]).size==size*5 and (data[:,:5]<n).all()
                return data
        raise ValueError('Stale timber table')
def compile_chain(g,n,m,rows,domain,crest=None,modifier=None):
    s=re.sub(r'^#pragma kernel .*','',read('SnowSolid.compute'),flags=re.M)
    s=s.replace('uint N,Edges;',f'static const uint N={n}u,Edges={m}u;')
    s=s.replace('uint RefinedGroups;',f'static const uint RefinedGroups={rows}u;')
    s=s.replace('float ReceiverPitch;','static const float ReceiverPitch=.02;')
    s=s.replace('uint ArchiveSurface14,FlightColumn14;','static const uint ArchiveSurface14=0u,FlightColumn14=1u;')
    s=s.replace('float Blend;','static const float Blend=1.;')
    s=s.replace('int HasApron14;','static const int HasApron14=1;')
    s=s.replace('float FootZ,DeckZ,FlightSide14;', 'static const float FootZ=%.9f,DeckZ=%.9f,FlightSide14=%.9f;'%domain)
    s=s.replace('StructuredBuffer<float4> PreviousLeaves,CurrentLeaves;', 'StructuredBuffer<float4> PreviousLeaves;\nStructuredBuffer<float4> CurrentLeaves;')
    for name,slot in [('Nodes','t0'),('Cuts','t1'),('Stock','t2'),('ChildLookup','t3'),('PreviousLeaves','t4'),('CurrentLeaves','t5'),('A','u0'),('B','u1'),('Output','u2')]:
        s,num=re.subn(r'^((?:RW)?ByteAddressBuffer |StructuredBuffer<\w+> )'+name+r';',r'\1'+name+':register('+slot+');',s,flags=re.M)
        assert num==1,(name,num)
    # The leaf buffers are both bound even when Blend resolves to the current tick.
    chain=('SampleGraph WideAB WideBA RelaxAB RelaxBA RelaxAB RelaxBA RecordDrift PoolConnectedFlight '
           'BankFlight SettleFlight Landing '+'FairAB FairBA '*3+'CarryDrift Obstacle14 BridgeNose14 '+
           'YieldAB YieldBA '*9+'BendCharge BendSettle BendCharge BendSettle FuseAB FuseBA '
           'DriftShoulder14 BankSpread14 BankCommit14 BankSpread14 BankCommit14 SettleToe14 Obstacle14 BridgeNose14').split()
    if crest is not None:
        s=s.replace('FlightColumn14=1u','FlightColumn14=0u').replace('HasApron14=1','HasApron14=0')
        s=s.replace('uint CrestCount14;',f'static const uint CrestCount14={crest}u;')
        s=s.replace('float4 CrestResponse14;','static const float4 CrestResponse14=float4(0.,0.,0.,0.);')
        seats=timber_seats(n,m) if 'void TimberSeat14(' in s else []
        if len(seats):
            s=s.replace('uint SeatCount14;',f'static const uint SeatCount14={len(seats)}u;')
            s=s.replace('ByteAddressBuffer TimberSeats14;','ByteAddressBuffer TimberSeats14:register(t6);')
            g.input(seats,6)
        if modifier:s=modifier(s)
        chain=('SampleGraph WideAB WideBA RelaxAB RelaxBA RelaxAB RelaxBA RoofX RoofZ '+
               'FairAB FairBA '*4+'SlumpAB SlumpBA '*6+'FuseAB FuseBA ResetBanks Surface Contour '+
               'FitCrest14 ApplyCrest14 '*2+'CrestFrame14 CommitCrestFrame14 CloseRim').split()
        if len(seats):chain.insert(chain.index('FuseAB'),'TimberSeat14')
    shaders={}
    for name in dict.fromkeys(chain+([] if crest is not None else ['ContinueApron14','JoinApron14','ResetBanks','Surface'])):
        bytecode=compile_shader(s,name,'SnowSolid.compute')
        shaders[name]=g.create(18,(P,C.c_char_p(bytecode)),(C.c_size_t,len(bytecode)),(P,None))
    print('compiled',len(shaders),'passes',len(chain),flush=True)
    def run(names):
        for name in names:
            groups=len(seats) if name=='TimberSeat14' else m if name in ('DriftShoulder14','BankSpread14','BankCommit14','ResetBanks','Contour','CloseRim') else crest if 'Crest' in name else n
            call(g.c,69,None,(P,shaders[name]),(P,None),(U,0))
            call(g.c,41,None,(U,(groups+127)//128),(U,1),(U,1))
    return run,chain
def allocate(g,size,slot):
    buf=g.buf(size,128)
    desc=(U*5)(39,1,0,size//4,1)
    view=g.create(8,(P,buf),(P,desc))
    call(g.c,68,None,(U,slot),(U,1),(P,C.byref(view)),(P,None))
    return buf
def download(g,buf,stage,size):
    call(g.c,47,None,(P,stage),(P,buf))
    mapped=(P*2)()
    dx.check(call(g.c,14,I,(P,stage),(U,0),(U,1),(U,0),(P,mapped)))
    try:return np.ctypeslib.as_array((C.c_float*(size//4)).from_address(mapped[0])).copy()
    finally:call(g.c,15,None,(P,stage),(U,0))
def columns(nodes):
    starts=np.flatnonzero((nodes[:,10]==np.arange(len(nodes)))&((nodes[:,3]&3)==2))
    seq=[starts]
    for _ in range(42):seq.append(nodes[seq[-1],11])
    col=np.array(seq).T
    pos=nodes[:,:3].view('f4')
    rise=pos[col[:,17],1]-pos[col[:,16],1]
    core=col[(np.abs(pos[starts,0])<=6.)&(rise>.12)&(rise<.18)]
    assert len(core)>1000 and np.all(nodes[core[:,1:],10]==core[:,:-1])
    return col,core,pos
def main():
    if not __debug__:raise SystemExit('assertions required')
    for _ in range(24):
        if free_mb()>=2048:break
        time.sleep(1)
    if free_mb()<1650:raise RuntimeError('No space for the independent DX11 check')
    nodes,cuts,table,rows,domain=load()
    col,core,pos=columns(nodes)
    print('columns',len(col),len(core),'step',pos[core[0,17],1]-pos[core[0,16],1],flush=True)
    n,m=len(nodes),len(cuts)
    g=Hardware()
    report={}
    try:
        g.input(nodes,0);g.input(cuts,1);g.input(table,3,4)
        capacity=(n+7*m)*32
        a=allocate(g,n*4,0);b=allocate(g,max(m,n)*4,1);output=allocate(g,capacity,2)
        stage=g.buf(n*4,0);points=g.buf(capacity,0)
        run,chain=compile_chain(g,n,m,rows,domain)
        for phase in [p for p in sys.argv[1:] if p!="footpath"] or 'deep settled first steady squall easing continued dry'.split():
            if free_mb()<1200:raise RuntimeError('External load increased')
            start=len(g.refs)
            for name,slot,stride,count in [('current',2,8,7746300),('previousLeaves',4,16,rows),('deviation',5,16,rows)]:
                data=np.memmap(flow/phase/(name+'.bin'),'<u4','r')
                assert data.nbytes==stride*count
                g.input(data,slot,stride)
                del data
            run(chain)
            before=download(g,a,stage,n*4)
            # Surface writes to the auxiliary vertex stream. Restore its
            # scratch contents by rerunning the production chain first.
            small=B/('origin-'+phase+'.npy')
            result={}
            if small.is_file():
                run(['ResetBanks','Surface'])
                raw=download(g,output,points,capacity).reshape(-1,8)[:n]
                line=raw[(abs(raw[:,2]+8.66)<.004)&(raw[:,0]>=3.595)&(raw[:,0]<5.795)]
                ref=np.load(small,allow_pickle=False)
                assert ref.shape==line.shape
                result['unityReferenceMaxYmm']=float(1000*abs(ref[:,1]-line[:,1]).max())
                result['unityReferenceMaxNormal']=float(abs(ref[:,3:6]-line[:,3:6]).max())
                run(chain)
                repeat=download(g,a,stage,n*4)
                result['repeatMaxMm']=float(abs(repeat-before).max()*1000)
                before=repeat
            run(['ContinueApron14','JoinApron14'])
            after=download(g,a,stage,n*4)
            if 'footpath' in sys.argv:
                run(['ResetBanks','Surface'])
                raw=download(g,output,points,capacity).reshape(-1,8)[:n]
                lut=np.full((17,2200,4),-1.,'f4')
                zf=np.rint((pos[:,2]-domain[0])*100).astype(int)
                xf=np.rint((pos[:,0]+11.)*100).astype(int)
                sel=(zf>=0)&(zf<=16)&(xf>=0)&(xf<2200)
                lut[zf[sel],xf[sel]]=np.stack([raw[:,1],raw[:,3],raw[:,5],pos[:,1]],axis=-1)[sel]
                lut.tofile(B/'temp'/('footpath-'+phase+'.bin'))
            delta=after.astype('f8')-before
            assert np.isfinite(after).all() and (after>=0).all()
            assert np.all(after[before==0]==0)
            changed=np.any(delta[col]!=0,axis=1)
            err=np.sum(delta[col],axis=1)
            volume=np.sum(before[col],axis=1,dtype='f8')
            maxRel=float(np.max(abs(err)/np.maximum(.00001,volume)))
            assert maxRel<.001
            result.update(changedCols=int(changed.sum()),changedNodes=int(np.count_nonzero(delta)),changedCore=int(np.any(delta[core]!=0,axis=1).sum()),maxDeltaMm=float(abs(delta).max()*1000),maxColumnRelative=maxRel,deltaM3=float(delta.sum()*.0001))
            for key,d in [('old',before),('new',after)]:
                top=d[core].astype('f8')+pos[core,1]
                curve=np.diff(top[:,6:36],n=2,axis=1)
                result[key]=dict(curvatureRmsMm=float(np.sqrt((curve**2).mean())*1000),minTopMm=float(d[core[:,17]].min()*1000),
                    profileMm=(top.mean(axis=0)*1000).round(5).tolist())
            # Raw support and relative displacement across neighbouring lanes.
            # Exclude non-reciprocal edges and changes of support level.
            i,j=col[:-1,:33],col[1:,:33]
            valid=(nodes[i,9]==j)&(nodes[j,8]==i)&(abs(pos[i,1]-pos[j,1])<.001)
            for key,field in [('old',before),('new',after),('diff',delta)]:
                step=np.where(valid,abs(field[i]-field[j]),0.)
                ii,jj=np.unravel_index(step.argmax(),step.shape)
                result.setdefault(key,{}).update(peakCrossMm=round(1000*float(step.max()),5),
                    visibleCrossMm=round(1000*float(step[:,8:].max()),5),
                    xz=[round(float(t),3) for t in pos[i[ii,jj],[0,2]]],
                    lateralRmsMm=float(np.sqrt((step[valid]**2).mean())*1000))
            result['massBeforeM3']=float(before.sum(dtype='f8')*.0001)
            assert result['new']['peakCrossMm']<=result['old']['peakCrossMm']+.001
            assert result['new']['visibleCrossMm']<=result['old']['visibleCrossMm']+.001
            if phase in ('dry','first','steady'):assert result['changedNodes']==0
            if phase in ('deep','squall','easing'):
                assert result['changedCore']==len(core)
                assert result['new']['curvatureRmsMm']<=result['old']['curvatureRmsMm']*.6
            if small.is_file():assert result['unityReferenceMaxYmm']<.01 and result['repeatMaxMm']<.01
            report[phase]=result
            print(phase,'cross',*[round(result[key]['peakCrossMm'],3) for key in ('old','new','diff')],result['diff']['xz'],flush=True)
            print(phase,result['changedCols'],result['changedCore'],round(result['maxDeltaMm'],4),round(result['old']['curvatureRmsMm'],4),round(result['new']['curvatureRmsMm'],4),maxRel,'ref',result.get('unityReferenceMaxYmm'),flush=True)
            unbind=(P*1)()
            for slot in (2,4,5):call(g.c,67,None,(U,slot),(U,1),(P,unbind))
            while len(g.refs)>start:dx.release(g.refs.pop())
    finally:g.close()
    (B/'flight-replay.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
