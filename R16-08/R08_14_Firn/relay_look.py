"""Actual DX11 closeups at fixed view and fixed stock. Keep tests independent of the live sequence."""
from pathlib import Path
from rime_metrics import ridge,sight
from jx_pixels import D,np,read,json
import struct
from scipy.ndimage import map_coordinates
from fir_common import compare
OLD='../R08_14_Contour'
def flight():
    small=D/'bench/riser-projection.npy'
    if not (D/'bench/apron-deep.bin.profile').exists() and small.is_file():
        return np.load(small,allow_pickle=False)
    f=D/'Lab/Assets/StreamingAssets/Flight14.bytes'
    with f.open('rb') as h:
        assert h.read(8)==b'JXFLGT02'
        h.seek(40)
        level,n,m,k,*tail=struct.unpack('<4I6fI',h.read(44))
        off=h.tell()+28*tail[-1]
    v=np.memmap(f,'<u4','r',offset=off,shape=(n,13))
    g=np.fromfile(D/'bench/apron-deep.bin.profile','<f4').reshape(n,8)
    pos=v[:,:3].view('f4')
    pairs=[]
    for f in np.flatnonzero(v[:,10]==np.arange(n)):
        if not 2.0<pos[f,0]<5.9:continue
        node=f
        for j in range(219):
            nxt=v[node,11]
            if nxt==node:break
            if j>47 and pos[nxt,1]-pos[node,1]>.075:pairs.append((node,nxt))
            node=nxt
    left,right=np.asarray(pairs).T
    assert len(left)>1500
    t,z=np.deg2rad([25.,32.])
    f=np.array([np.sin(t)*np.cos(z),-np.sin(z),np.cos(t)*np.cos(z)])
    r=np.array([np.cos(t),0.,-np.sin(t)])
    q=(g[left,:3]+g[right,:3])*.5-[3.65,.68,-7.18]+5.25*f
    p=q@np.array([r,-np.cross(f,r)]).T/(q@f)[:,None]*(552.5/np.tan(np.deg2rad(17)))+[1280,552.5]
    p=p[(p[:,1]>115)&(p[:,1]<878)&(p[:,0]>673)&(p[:,0]<2006)]
    assert len(p)>1500
    np.save(small,p)
    return p
def bands(root,p):
    im=read(root)
    t=np.arange(-32,33)
    lines=map_coordinates(im,[p[:,1,None]-.5+t,p[:,0,None]-.5+t*0],order=1,mode='nearest')
    y=(lines-lines.mean(1)[:,None]).mean(0)
    y-=np.polyval(np.polyfit(t,y,1),t)
    return dict(n=len(p),rms=float(np.mean(y*y)**.5),range=float(np.ptp(y)))
def detail(folder):
    seq=[read(f'{folder}/bench/motion/current-{i}')[440:726,1286:1764] for i in range(0,12,2)]
    return float(np.mean([np.mean(np.abs(np.diff(a,axis=1))) for a in seq]))
def main():
    report={}
    if (D/'bench/apron-deep.bin.profile').exists() or (D/'bench/riser-projection.npy').exists():
        p=flight()
        report['steps']={k:[bands(root+'/'+k,p) for root in (OLD,'.')] for k in ['quick/jx-apron-steps-deep-steps','firLive/deep-steps','firLive/settled-steps'] if (D/(k+'.png')).exists() and (D/OLD/(k+'.png')).exists()}
        report['toe']=[sight(root+'/quick','deep') for root in (OLD,'.')]
    if (D/'quick/jx-zlook-edge-deep-outside.png').exists():
        report['edge']=[ridge(root+'/quick') for root in (OLD,'.')]
    if (D/'bench/motion/current-24.png').exists():
        stats=compare()
        report['motion']=stats
        report['mean']={k:np.mean([s[k] for s in stats.values()],axis=0).tolist() for k in ('motion','return')}
        report['mean']['detail']=[detail(root) for root in (OLD,'.')]
        for root in (OLD,'.'):
            path=D/root/'quick/jx-twig-whorl.bin'
            if path.exists():assert path.read_bytes()==(D/'quick/jx-twig-whorl.bin').read_bytes()
    (D/'bench/closeup.json').write_text(json.dumps(report,indent=2))
    print(report.get('steps'),report.get('edge'),report.get('mean'))
if __name__=='__main__':main()
