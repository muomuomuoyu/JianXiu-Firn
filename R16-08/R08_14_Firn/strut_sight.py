"""Audit incident rays for the actual sheltered timber endpoints in Gallery.bin.
Run in Firn or in a sibling study. Uses firn_facets for the archive reader only.
"""
from pathlib import Path
import numpy as np,sys,json,struct
from collections import Counter
D=Path(__file__).resolve().parent
F=D if (D/'Lab').exists() else next(p/'R08_14_Firn' for p in D.parents if (p/'R08_14_Firn/Lab').is_dir())
sys.path.insert(0,str(F))
from firn_facets import ASSETS,bed,asset,meshes,source,digest
B=F/'bench'
OUT=B if D==F else D
def read(name,off,shape):
 return np.memmap(str(asset)+name,'<u4','r',offset=off,shape=shape)
def sky(ix,p):
 out={}
 n=len(b)
 for name,words in [('vertical',p[:,5].view('u4')&1),('legacy',p[:,4].view('u4')),('cone',read('.cone',72,(n,))[ix]),('breeze',read('.breeze',48,(n,))[ix])]:
  out[name]=int(np.count_nonzero(words))
 entries=read('.aperture',0,(4,))[3]
 table=read('.aperture',56,(int(entries),4))
 out['apertureEntries']=int(np.isin(ix,table[:,0]&0xfffffff).sum())
 size=Path(str(asset)+'.storm').stat().st_size
 coarse=read('.storm',size-4*n,(n,))[ix]
 out['coarseCovered']=int(((coarse>>31)>0).sum())
 out['coarseOpen']=int(np.count_nonzero(coarse&0x7fffffff))
 _,_,count,extra,base,nd,nr=read('.storm.fine',0,(7,)).astype(int)
 assert count==n
 pattern=read('.storm.fine',92,(nd,3))
 start,num,tag=read('.storm.fine',92+12*nd,(nr,3)).T
 rid=np.searchsorted(start,ix,side='right')-1
 valid=(rid>=0)&(ix<start[rid]+num[rid])
 out['fineRecords']=int(valid.sum())
 out['fineOpen']=int(np.any(pattern[tag[rid[valid]]]!=0,axis=1).sum())
 out['fineDefaultOpen']=int(np.count_nonzero(coarse[~valid]&(1<<base)))
 return out
def beam(pts,drift):
 return pts[...,[0,2]]+pts[...,1,None]*drift
def trace(tri,t,probes,drifts,projected,closest,block):
 # Intersect against both sides of actual triangles; exclude the source
 # component and sub-millimetre intercepts. Store closest vertical rise.
 for d,(wind,uv) in enumerate(zip(drifts,projected)):
  uvtri=beam(tri,wind)
  lo=uvtri.min(1);hi=uvtri.max(1)
  mask=(t!=own)&(probes[:,1]<tri[:,:,1].max()-.00025)&np.all((uv>=lo.min(0)-1.e-7)&(uv<=hi.max(0)+1.e-7),axis=1)
  for row in np.flatnonzero(mask):
   p=uv[row]
   inBox=np.flatnonzero((lo[:,0]<=p[0]+1e-7)&(lo[:,1]<=p[1]+1e-7)&(hi[:,0]>=p[0]-1e-7)&(hi[:,1]>=p[1]-1e-7))
   if not len(inBox):continue
   a=uvtri[inBox,0];v=uvtri[inBox,1]-a;w=uvtri[inBox,2]-a;u=p-a
   det=v[:,0]*w[:,1]-v[:,1]*w[:,0]
   nz=abs(det)>1.e-12
   det[~nz]=1.
   r=(u[:,0]*w[:,1]-u[:,1]*w[:,0])/det
   s=(v[:,0]*u[:,1]-v[:,1]*u[:,0])/det
   hit=nz&(r>=-1.e-7)&(s>=-1.e-7)&(r+s<=1.0000001)
   level=tri[inBox,:,1]
   dy=level[:,0]*(1-r-s)+level[:,1]*r+level[:,2]*s-probes[row,1]
   active=hit&(dy>.00025)&(dy<closest[d,row])
   if active.any():
    closest[d,row]=dy[active].min()
    block[d,row]=t
def phase(k):
 return json.loads((F/slot/k/'weather.json').read_text('utf8'))
if __name__=='__main__':
 slot=sys.argv[1] if len(sys.argv)>1 else 'firCrest'
 assert slot.isidentifier() and (F/slot).is_dir()
 ix=np.flatnonzero(np.fromfile(B/'timber-class.bin','u1')==2)
 pairs=np.fromfile(ASSETS/'TimberFlux14.bytes','<u4',offset=56).reshape(-1,4)[ix,:2]
 lv,tpl,copy,kind=np.fromfile(B/'timber-map.bin','<u2').reshape(-1,4)[ix].T
 pr=np.fromfile(B/'timber-proof.bin',dtype=[('donor','<i4'),('other','<i4'),('width','u1')])[ix-5988]
 assert (pr['other']>=0).all() and (copy==0).all() and (kind==2).all()
 own=np.tile(tpl,2)
 match=np.r_[pr['donor'],pr['other']]
 index=pairs.T.flatten()
 assert len(np.unique(index))==len(index)
 b=bed();points=b[index];probes=points[:,:3].astype('d')
 normals=np.zeros_like(probes)
 report={'slot':slot,'samples':len(index),'pairsByLevel':dict(Counter(map(int,lv))),'visibility':sky(index,points),'stock':{},'blocked':{}}
 winds={'vertical':[0.,0.]}
 for k in 'dry first steady squall easing deep continued settled'.split():
  state=phase(k)
  if state['rate']>0:winds[str(round(state['speed']*np.hypot(*state['drift'].values())))+'mps']=list(state['drift'].values())
  z=np.memmap(F/slot/k/'current.bin','<f4','r').reshape(-1,2)[index,0]
  report['stock'][k]=dict(wet=int(np.count_nonzero(z)),maxDepthMm=float(z.max()*1000))
 print(report,winds,flush=True)
 drifts=np.array(list(winds.values()),dtype='d')
 projected=[beam(probes,a) for a in drifts]
 limits=[(a.min(0),a.max(0)) for a in projected]
 closest=np.full((len(drifts),len(probes)),np.inf)
 block=np.full(closest.shape,-1,dtype='i4')
 labels={};tol=0.
 minY=probes[:,1].min()
 for t,label,p,groups,matrices in meshes():
  labels[t]=label
  # The source archive stores instanced affine transforms, applied as
  # float32 by the reference baker, followed by float64 intersection.
  low=p.min(0);high=p.max(0)
  corners=np.array([[a,y,c] for a in (low[0],high[0]) for y in (low[1],high[1]) for c in (low[2],high[2])])
  for c,matrix in enumerate(matrices):
   bb=(corners@matrix[:,:3].T)+matrix[:,3]
   if bb[:,1].max()<minY-.0001:continue
   if t not in tpl and not any(np.all(q.max(0)>=lim[0]) and np.all(q.min(0)<=lim[1]) for q,lim in zip((beam(bb,h) for h in drifts),limits)):continue
   v=(p@matrix[:,:3].T)+matrix[:,3]
   if t in tpl:
    a=np.concatenate([f for k,m,f in groups if '栗壳木' in m or '退朱顺纹' in m])
    owners=np.flatnonzero(own==t)
    faces=v[a[match[owners]]].astype('d')
    n=np.cross(faces[:,1]-faces[:,0],faces[:,2]-faces[:,0]);n/=np.linalg.norm(n,axis=1)[:,None]
    normals[owners]=n
    diff=np.einsum('ij,ij->i',n,probes[owners]-faces[:,0])/n[:,1]
    tol=max(tol,float(abs(diff).max()))
   for kind,mat,f in groups:
    for at in range(0,len(f),65536):
     tri=v[f[at:at+65536]].astype('d')
     tri=tri[tri[:,:,1].max(1)>minY]
     if len(tri):trace(tri,t,probes,drifts,projected,closest,block)
 assert tol<.000151 and (normals[:,1]>.15).all()
 report['normalYRange']=[float(normals[:,1].min()),float(normals[:,1].max())]
 report['maxPlaneErrorMm']=tol*1000
 for d,(name,wind) in enumerate(winds.items()):
  valid=block[d]>=0
  dist=closest[d,valid]
  row=dict(drift=wind,blocked=int(valid.sum()),blockedDonors=int(valid[:len(ix)].sum()),riseMm=np.round(np.percentile(dist,[0,50,100])*1000,3).tolist(),blockerTypes=Counter(labels[t].split('.')[0] for t in block[d,valid]))
  report['blocked'][name]=row
  print(name,str(row)[:380],flush=True)
 report['openRows']=[dict(index=int(index[k]),template=int(own[k]),world=probes[k].tolist(),open=[n for u,n in enumerate(winds) if block[u,k]<0]) for k in np.flatnonzero((block<0).any(0))]
 (OUT/('strut-sight-'+slot+'.json')).write_text(json.dumps(report,indent=2,ensure_ascii=False),'utf8')
 print(report['normalYRange'],tol,'done',flush=True)
