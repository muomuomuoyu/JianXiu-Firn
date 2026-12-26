"""Build the disjoint timber contact graph from the measured 20 mm grid and
the real, transformed Abb104 draw triangles. Every added transfer has a
same-height support witness, two inverse parent links and a clear aperture.
Run in the Firn directory or in a sibling study. Published inputs are never
overwritten by the baker: output in Firn goes to bench/temp.
"""
from pathlib import Path
import numpy as np, struct,sys,json,gzip,hashlib
D=Path(__file__).resolve().parent
F=D if (D/'Lab').is_dir() else next(p/'R08_14_Firn' for p in D.parents if (p/'R08_14_Firn/Lab').is_dir())
sys.path.insert(0,str(F))
from firn_timber_bake import asset,roof,bed
from collections import Counter,defaultdict
source=F/'Lab/Assets/Snow104V4/Abb104.bytes'
def meshes():
    with gzip.open(source,'rb') as f:
        def word():return int.from_bytes(f.read(4),'little')
        def text():return f.read(word()).decode('utf8')
        def floats(n,w):return np.frombuffer(f.read(n*w*4),'<f4').reshape(n,w)
        assert text()=='JX104ABB/1'
        signature=text()
        for t in range(word()):
            label=text();n=word();parts=word();copies=word()
            p=floats(n,3)
            f.read(20*n)
            groups=[]
            for j in range(parts):
                key=word();kind=word();material=text();f.read(12)
                idx=np.frombuffer(f.read(4*word()),'i4').reshape(-1,3)
                groups.append((kind,material,idx))
            mats=floats(copies,16)[:,:12].reshape(-1,3,4)
            yield t,label,p,groups,mats
        assert not f.read(1)
from scipy.spatial import cKDTree
OUT=D if D!=F else F/'bench/temp'
ASSETS=F/'Lab/Assets/StreamingAssets'
FAMILY=['base','hip','strut','rafter','flying','eave','deck','carved','cloud']
BASE_COUNT=5988
BASE_GRAPH='9c4b35c889ec9a81fef4b1a159f7a25fa31f590a5fe60b2f1fa0126516c04695'
BASE_MAP='ca452dee3ba48f394f09bd34021f15fd2501dea24eea45c027065236a12c696d'
def digest(blob):return hashlib.sha256(blob).hexdigest()

def base():
    # Keep the certified graph and original lane order bit-for-bit.
    # This also permits a rebuild after the graph has been installed.
    graph=(ASSETS/'TimberFlux14.bytes').read_bytes()
    with asset.with_suffix('.bin.cells').open('rb') as f:assert graph[:40]==b'JXWOOD01'+f.read(48)[16:]
    total,lane,num=struct.unpack_from('<3I',graph,40)
    assert total==7746300 and lane==1 and num>=BASE_COUNT
    graph=graph[:48]+struct.pack('<2I',BASE_COUNT,BASE_COUNT)+graph[56:56+BASE_COUNT*16]
    m=(F/'bench/timber-map.bin').read_bytes()[:8*BASE_COUNT]
    assert digest(graph)==BASE_GRAPH and digest(m)==BASE_MAP
    faces=(ASSETS/'WetFaces14.bytes').read_bytes()
    assert faces[:40]==b'JXWELD01'+graph[8:40]
    n,groups,size=struct.unpack_from('<3I',faces,40)
    assert n==total
    wet=np.frombuffer(faces,'<u4',offset=52+4*groups).reshape(size,2)
    return graph,m,np.sort(keys(*wet.T))
def keys(i,j):
    return np.minimum(i,j).astype('i8')*7746300+np.maximum(i,j)
def type_of(label,material):
    if '朱髹雕木' in material:return 'carved'
    if '深栗木地' in material and any(w in label for w in ('如意回卷','起地回纹','斜口锦边')):return 'carved'
    if '退朱顺纹' in material and '枋下云头' in label:return 'cloud'
    if not any(w in material for w in ('栗壳木','退朱顺纹')):return
    for word,kind in [('斜承梁','strut'),('角梁','hip'),('飞椽','flying'),('· 椽','rafter'),('连檐','eave'),('望板','deck')]:
        if word in label:return kind

def model():
    for t,label,p,groups,matrices in meshes():
        # A carved plaque can contain wood, gilding and metal in
        # different groups. Combine only the selected timber triangles
        # and retain a reproducible partition for material attribution.
        wood=defaultdict(list)
        for k,m,tri in groups:
            typ=type_of(label,m)
            if typ is not None:wood[typ].append((m,tri))
        for typ,pieces in wood.items():
            tri=np.concatenate([f for m,f in pieces])
            part=[dict(material=m,triangles=len(f)) for m,f in pieces]
            for c,q in enumerate(matrices):
                v=(p@q[:,:3].T)+q[:,3]
                yield t,c,label,part,typ,v[tri].astype('d')
def index(b):
    cols=np.flatnonzero(np.r_[True,(b[1:,0]!=b[:-1,0])|(b[1:,2]!=b[:-1,2]),True]).astype('i4')
    assert cols[0]==0 and cols[-1]==len(b) and len(cols)==1516*1366+1
    return cols
def raster(tri):
    # Rasterize projected triangles at the actual 20 mm parent centres.
    # Ascending parent rows/columns, top-down layers. Never choose by AABB.
    xz=tri[:,:,[0,2]]
    d=np.array([15.15,13.65])
    low=np.maximum(0,np.ceil((xz.min(1)+d)*50-1.e-4).astype('i4'))
    high=np.minimum([1515,1365],np.floor((xz.max(1)+d)*50+1.e-4).astype('i4'))
    span=(high-low+1).clip(0)
    counts=span[:,0]*span[:,1]
    normal=np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0])
    counts[np.abs(normal[:,1])<1.e-10]=0
    idx=np.flatnonzero(counts)
    if not len(idx):return
    boundaries=np.cumsum(counts[idx])
    start=0
    while start<len(idx):
        stop=max(start+1,np.searchsorted(boundaries,(boundaries[start-1] if start else 0)+120000,'right'))
        ids=idx[start:stop]
        n=counts[ids]
        rid=np.repeat(ids,n)
        part=np.arange(len(rid))-np.repeat(n.cumsum()-n,n)
        ix=low[rid,0]+part%span[rid,0]
        iz=low[rid,1]+part//span[rid,0]
        u=ix*.02-15.15-tri[rid,0,0]
        v=iz*.02-13.65-tri[rid,0,2]
        dx=xz[:,1]-xz[:,0];ex=xz[:,2]-xz[:,0]
        a=(v*ex[rid,0]-u*ex[rid,1])/normal[rid,1]
        q=(u*dx[rid,1]-v*dx[rid,0])/normal[rid,1]
        ok=(a>=-1.e-6)&(q>=-1.e-6)&(a+q<=1.000001)
        r=rid[ok]
        if len(r):
            y=(1.-a[ok]-q[ok])*tri[r,0,1]+a[ok]*tri[r,1,1]+q[ok]*tri[r,2,1]
            yield (iz[ok]*1516+ix[ok]),y,r
        start=stop

def level_for(name,kind,y):
    if kind=='carved':
        return int(name.split('F')[0].split()[-1])
    if '第四檐' in name:return 4
    if '第' in name:return int(name.split('第')[-1][0])
    # Interrupted collar and strut names have no storey suffix. Assign
    # to the matching roof course by their actual assembly elevation.
    return int(1+np.searchsorted([7.22,9.94,13.69],y))
def candidates(b,cols,basegraph,wet):
    banned=np.zeros(len(b),bool)
    banned[np.frombuffer(basegraph,'<u4',offset=56).reshape(-1,4)[:,:2]]=True
    records=[]
    catalogue={}
    counts=Counter()
    for t,c,name,m,kind,tri in model():
        fam=FAMILY.index(kind)
        lv=level_for(name,kind,float(tri[:,:,1].mean()))
        catalogue[t,c]=dict(template=t,instance=c,name=name,submeshes=m,family=kind,level=lv,supports=0)
        counts[kind]+=1
        normal=np.cross(tri[:,1]-tri[:,0],tri[:,2]-tri[:,0])
        normal/=np.maximum(np.linalg.norm(normal,axis=1),1.e-12)[:,None]
        # Match only upward triangles at a stock centre. The receiving
        # site must also have an open bed; a second geometry test follows.
        parts=[]
        for grid,y,r in raster(tri):
            count=cols[grid+1]-cols[grid]
            row=np.repeat(np.arange(len(grid)),count)
            ids=cols[grid][row]+np.arange(len(row))-(np.cumsum(count)-count)[row]
            top=(np.abs(y[row]-b[ids,1])<.00015)&(normal[r[row],1]>.15)
            if np.any(top):parts.append(np.stack((ids[top],r[row[top]]),axis=1))
        if not parts:continue
        parent,face=np.concatenate(parts).T
        parent,sel=np.unique(parent,return_index=True)
        face=face[sel]
        catalogue[t,c]['supports']=len(parent)
        neigh=b[parent,7:].copy().view('i4')
        row,d=np.nonzero(neigh>=0)
        i=parent[row];j=neigh[row,d]
        mask=~banned[i]&~banned[j]
        mask&=(b[i,1]>b[j,1]+.0001)&(b[i,1]<b[j,1]+.034)
        mask&=(b[i,3]>.0012)&(b[j,1]+b[j,3]>b[i,1]+.0012)
        mask&=(b[j,7+(d^1)].view('i4')==i)
        row,d,i,j=[a[mask] for a in (row,d,i,j)]
        if not len(i):continue
        loc=np.minimum(np.searchsorted(parent,j),len(parent)-1)
        same=parent[loc]==j
        ni=normal[face[row]];nj=normal[face[loc]]
        # Matching, coplanar triangles are already integrated by the
        # ordinary slope kernel. Admit distinct pieces or actual folds,
        # never a purely tessellation-induced internal edge.
        diff=np.clip((ni*nj).sum(1),-1.,1.)
        select=(~same)|(diff<.99)
        select&=(np.linalg.norm(b[i,:3][:,[0,2]]-b[j,:3][:,[0,2]],axis=1)>.01999)
        select&=~np.isin(keys(i,j),wet)
        for k in np.flatnonzero(select):
            bend=np.sqrt(max(0.,1.-diff[k]**2)) if same[k] else 1.
            records.append((int(i[k]),int(j[k]),t,c,lv,fam,int(face[row[k]]),int(face[loc[k]]) if same[k] else -1,float(bend)))
    print('components',counts,'candidate links',len(records),flush=True)
    return records,catalogue

def intersections(mid,aabb,tree,tri,lo,hi):
    # Broad phase only. Prove contact by slicing the triangle below.
    scale=np.array([1.,.04,1.])
    lower=tri.min(1);upper=tri.max(1)
    view=(upper>=lo).all(1)&(lower<=hi).all(1)
    indices=np.flatnonzero(view)
    if not len(indices):return
    start=0
    while start<len(indices):
        stop=min(start+2048,len(indices))
        while True:
            part=indices[start:stop]
            centre=(lower[part]+upper[part])*.5*scale
            radius=np.linalg.norm((upper[part]-lower[part])*.5*scale,axis=1)+aabb
            sizes=tree.query_ball_point(centre,radius,return_length=True)
            if sizes.sum()<=170000 or stop-start<=1:break
            stop=start+max(1,(stop-start)//3)
        start=stop
        use=np.flatnonzero(sizes)
        if not len(use):continue
        groups=tree.query_ball_point(centre[use],radius[use],return_sorted=False)
        row=np.repeat(part[use],sizes[use])
        ids=np.concatenate(groups).astype('i4')
        mask=((lower[row]<=mid[ids,1])&(upper[row]>=mid[ids,0])).all(1)
        if mask.any():yield row[mask],ids[mask]

def clip(b,rec):
    # Five parallel probes spanning each 20 mm face. The centre path must
    # pass. Both ends require real top surfaces and the channel above the
    # retained 1.2 mm bed must be clear of *every* material, not just wood.
    i,j,template,instance=np.asarray([r[:4] for r in rec],dtype='i4').T
    p=b[i,:4].astype('d');q=b[j,:4].astype('d')
    cell=np.arange(len(p))
    axis=np.where(np.abs(p[:,0]-q[:,0])>.01,0,2)
    span=2-axis
    sign=np.sign(q[cell,axis]-p[cell,axis])
    assert np.all(np.abs(np.abs(p[cell,axis]-q[cell,axis])-.02)<.00001)
    assert np.all(np.abs(p[cell,span]-q[cell,span])<.00001)
    floor=p[:,1]+.0012
    top=np.minimum(p[:,1]+p[:,3],q[:,1]+q[:,3])
    lo=np.minimum(p[:,:3],q[:,:3]);hi=np.maximum(p[:,:3],q[:,:3])
    lo[cell,span]-=.00801;hi[cell,span]+=.00801
    lo[:,1]-=.0122;hi[:,1]=top+.00001
    lo-=.00001;hi+=.00001
    mid=np.stack((lo,hi),axis=1)
    scale=np.array([1.,.04,1.])
    centre=(lo+hi)*.5*scale
    bound=np.linalg.norm((hi-lo)*.5*scale,axis=1)
    broad=cKDTree(centre)
    boundMax=bound.max()+.00001
    aperture=np.repeat(top[:,None],5,axis=1)
    left=np.zeros_like(aperture,bool);right=np.zeros_like(aperture,bool)
    ts=0
    for t,name,pts,groups,matrices in meshes():
        if t%350==0:print('triangle sweep',t,ts,flush=True)
        for c,mat in enumerate(matrices):
            v=pts@mat[:,:3].T+mat[:,3]
            low,high=v.min(0).astype('d'),v.max(0).astype('d')
            ids=np.array(broad.query_ball_point((low+high)*.5*scale,np.linalg.norm((high-low)*.5*scale)+boundMax),'i4')
            if not len(ids):continue
            ids=ids[((lo[ids]<=high)&(hi[ids]>=low)).all(1)]
            if not len(ids):continue
            tree=cKDTree(centre[ids])
            lim=bound[ids].max()+.00001
            mn=lo[ids].min(0);mx=hi[ids].max(0)
            for _,_,faces in groups:
                tri=v[faces]
                for row,index in intersections(mid[ids],lim,tree,tri,mn,mx):
                    k=ids[index]
                    ts+=len(k)
                    for start in range(0,len(row),10000):
                        ix=slice(start,start+10000)
                        a=k[ix]
                        corners=tri[row[ix]].astype('d')
                        h=span[a];u=axis[a]
                        slot=np.arange(len(a))
                        hz=corners[slot,:,h]-p[a,h,None]
                        ux=(corners[slot,:,u]-p[a,u,None])*sign[a,None]
                        yy=corners[:,:,1]
                        normal=np.cross(corners[:,1]-corners[:,0],corners[:,2]-corners[:,0])
                        upward=normal[:,1]>0.
                        owned=(template[a]==t)&(instance[a]==c)
                        z0=hz.min(1);z1=hz.max(1)
                        # Intersect the actual facet with each vertical
                        # plane, then clip to the segment between cells.
                        for lane,offset in enumerate([-.008,-.004,0,.004,.008]):
                            ok=(z0<=offset+1.e-7)&(z1>=offset-1.e-7)
                            if not ok.any():continue
                            ss=np.flatnonzero(ok)
                            ind=a[ss]
                            z=hz[ss]-offset
                            x=ux[ss];y=yy[ss]
                            cop=np.abs(z).max(1)<1.e-7
                            if cop.any():
                                stop=cop&(y.max(1)>floor[ind])&(y.min(1)<top[ind])
                                np.minimum.at(aperture[:,lane],ind[stop],y.min(1)[stop]-.00015)
                            # Nonhorizontal triangle cut: one vertex lies
                            # on the opposite side from the other two.
                            side=z>=0.
                            ns=side.sum(1)
                            valid=(ns==1)|(ns==2)
                            if not valid.any():continue
                            a0=np.argmax(side==(ns==1)[:,None],axis=1)
                            a1=(a0+1)%3;a2=(a0+2)%3
                            ix0=np.arange(len(ss))
                            def cut(k):
                                den=z[ix0,a0]-z[ix0,k]
                                f=np.divide(z[ix0,a0],den,out=np.zeros_like(den),where=valid)
                                return ((1.-f)*x[ix0,a0]+f*x[ix0,k],(1.-f)*y[ix0,a0]+f*y[ix0,k])
                            x1,y1=cut(a1);x2,y2=cut(a2)
                            dx=x2-x1
                            xlo=np.minimum(x1,x2);xhi=np.maximum(x1,x2)
                            valid&=(xhi>=-1.e-6)&(xlo<=.020001)
                            if not valid.any():continue
                            slope=np.divide(y2-y1,dx,out=np.zeros_like(dx),where=np.abs(dx)>1.e-10)
                            lx=np.clip(x1,0.,.02);rx=np.clip(x2,0.,.02)
                            l=y1+(lx-x1)*slope;r=y2+(rx-x2)*slope
                            # Bound the vertical opening by the first
                            # solid hit. No face can ever raise headroom.
                            stop=valid&(np.maximum(l,r)>floor[ind])
                            np.minimum.at(aperture[:,lane],ind[stop],np.minimum(l,r)[stop]-.00015)
                            valid&=upward[ss]
                            first=valid&owned[ss]&(xlo<=.000001)&(np.abs(y1-slope*x1-p[ind,1])<.0122)
                            last=valid&(xhi>=.019999)&(np.abs(y1+slope*(.02-x1)-q[ind,1])<.0122)
                            left[ind[first],lane]=True
                            right[ind[last],lane]=True
    clear=(aperture>floor[:,None]+.00001)&left&right
    # Count the connected aperture enclosing the centre only.
    clear[:,0]&=clear[:,1];clear[:,4]&=clear[:,3]
    clear&=clear[:,2,None]
    head=np.where(clear,aperture,1.e5).min(1)
    print('tested',ts,'supported',int(left[:,2].sum()),int(right[:,2].sum()),'clear',int(clear[:,2].sum()),flush=True)
    return head,clear

def publish(b,g0,m0,rows,meta,head,clear):
    # A geometric lip has a finite opening and a bend strength.
    # Reserve one donor/recipient per matching, including legacy contacts.
    occupied=set(np.frombuffer(g0,'<u4',offset=56).reshape(-1,4)[:,:2].ravel().tolist())
    original=len(occupied);assert original==2*BASE_COUNT
    rank=[]
    for n,r in enumerate(rows):
        if not clear[n,2]:continue
        i,j,t,c,lv,fam,donor,other,bend=r
        area=clear[n].sum()/5.
        weight=float(area*bend)
        # Prefer actual cross-piece outlets over folds on the same piece.
        # Ties use available width and gravitational drop, never weather.
        priority=(int(other>=0),-weight,-float(b[i,1]-b[j,1]),i,j,t,c,n)
        rank.append((priority,n,weight))
    selected=[]
    for _,n,w in sorted(rank):
        i,j,t,c,lv,fam,donor,other,_=rows[n]
        if i in occupied or j in occupied:continue
        h=min(float(head[n]),float(b[i,1]+b[i,3]),float(b[j,1]+b[j,3]))
        if h<=b[i,1]+.0012:continue
        occupied.update((i,j))
        mask=int(sum(1<<d for d in np.flatnonzero(clear[n])))
        selected.append((lv,fam,t,c,i,j,h,w,donor,other,mask))
    selected.sort()
    size=BASE_COUNT+len(selected)
    assert len(occupied)==2*size
    graph=bytearray(g0[:48]+struct.pack('<2I',size,size)+g0[56:])
    tags=bytearray(m0)
    family=bytearray(BASE_COUNT)
    witness=bytearray()
    for lv,fam,t,c,i,j,h,w,donor,other,mask in selected:
        graph.extend(struct.pack('<2I2f',i,j,h,w))
        tags.extend(struct.pack('<4H',lv,t,c,2))
        family.append(fam)
        witness.extend(struct.pack('<iiB',donor,other,mask))
    evidence=dict(base=BASE_COUNT,edges=size,endpointCount=len(occupied),stepM=.02,lanes=1,
                  family=FAMILY,candidates=len(rows),apertures=int(clear[:,2].sum()),
                  byStorey={},survey=[],sha256={})
    table=np.frombuffer(tags,'<u2').reshape(-1,4)
    code=np.frombuffer(family,'u1')
    key=Counter((r[2],r[3]) for r in selected)
    for k,item in sorted(meta.items()):
        evidence['survey'].append(dict(**item,edges=key[k]))
    for lv in range(1,5):
        d={}
        for f,name in enumerate(FAMILY):
            keep=(code==f)&(table[:,0]==lv)
            n=int(keep.sum())
            d[name]=dict(edges=n,instances=len(np.unique(table[keep,1:3],axis=0)))
        evidence['byStorey'][lv]=d
        print('level',lv,int((table[:,0]==lv).sum()),{name:k['edges'] for name,k in d.items()},flush=True)
    evidence['addedInstances']=len(key)
    evidence['externalEdges']=sum(r[9]<0 for r in selected)
    evidence['foldEdges']=len(selected)-evidence['externalEdges']
    for name,value in [('TimberFlux14.bytes',graph),('timber-map.bin',tags),('timber-class.bin',family),('timber-proof.bin',witness)]:
        evidence['sha256'][name]=digest(value)
        (OUT/name).write_bytes(value)
    with source.open('rb') as f:
        evidence['abb104Sha256']=hashlib.file_digest(f,'sha256').hexdigest() if hasattr(hashlib,'file_digest') else digest(f.read())
    (OUT/'timber-facets.json').write_text(json.dumps(evidence,indent=2,ensure_ascii=False),'utf8')
    print(size,'edges',len(key),'new instances','external',evidence['externalEdges'],'folds',evidence['foldEdges'],flush=True)
    print(evidence['sha256'])
def main():
    if not __debug__:raise RuntimeError('Assertions required')
    b=bed();g0,m0,wet=base()
    rows,meta=candidates(b,index(b),g0,wet)
    head,clear=clip(b,rows)
    publish(b,g0,m0,rows,meta,head,clear)
if __name__=='__main__':main()
