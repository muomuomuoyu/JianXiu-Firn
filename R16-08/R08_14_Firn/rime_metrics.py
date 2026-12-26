"""Fixed native rays. No exposure or crop adjustments between versions."""
from joint_pixels import read,np,D,json
from pathlib import Path
import csv
def sight(root,kind,case='apron'):
    # The slit lies between the wall and the light return. Sample a narrow
    # band spanning it so moving the black line a pixel cannot hide a failure.
    g=read(root+'/jx-'+case+'-steps-'+kind+'-toe')
    y=np.arange(513,558)
    x=np.rint(1771.-.286*(y-510.)).astype(int)
    a=g[y[:,None],x[:,None]+np.arange(-4,5)]
    # Allow either flank to remain in shadow. Identify a darker local trough.
    v=np.maximum(0,np.minimum(a[:,0],a[:,-1])-a.min(1))
    return dict(meanTrough=float(v.mean()),rowsOver12=int((v>12).sum()),maximum=float(v.max()))
def ridge(root,name='jx-zlook-edge-deep-outside'):
    g=read(root+'/'+name)
    # Subpixel crossing halfway between sky and the front of the lip.
    b=g[277:308,452:465]
    mask=b>131
    j=mask.argmax(axis=0)
    assert np.all(j>0)
    x=np.arange(len(j))
    p=j+276.+(131.-b[j-1,x])/(b[j,x]-b[j-1,x])
    return dict(y=p.tolist(),tip=float(p.min()),prominence=float(.5*(p[2]+p[-3])-min(p[2:-2])),
                bend=float(abs(np.diff(p[2:-2],2)).max()))
def main():
    report={}
    for k in ['bench/rime-before','quick']:
        report[k]={'ridge':ridge(k),'settled':sight(k,'settled'),'deep':sight(k,'deep'),
                   'hallSettled':sight(k,'settled','glintcourt'),'hallDeep':sight(k,'deep','glintcourt')}
    items=[json.loads(p.read_text('utf8')) for p in (D/'bench').glob('rime-clean-*.json')]
    assert len(items)==4
    report['cleanup']={k:sum(r[k] for d in items for r in d['entries']) for k in ['count','uniqueBytes']}
    print(json.dumps(report,indent=1))
    (D/'bench/rime-pixels.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()