"""Measured DX11 output at the wood/roof contact. True primary vertex IDs distinguish output strips."""
from pathlib import Path
import numpy as np
from PIL import Image
D=Path(__file__).parent
def trace():
    a=np.fromfile(D/'bench/rime-edge.raw','<f4').reshape(-1,13)
    x,y,z=a[:,2:5].T
    ids,n=a[:,:2].view('<i4').T
    w=(x>642)&(x<795)&(y>303)&(y<421)
    print('raw',a.shape, w.sum())
    for i in np.unique(n[w]):
        j=w&(n==i)
        print('chart',i,j.sum(),(ids[j]<i).sum(),np.percentile(z[j],[0,30,70,100]).round(3))
    for k in [654,669,680,694,706,716,723,733,738,742,746,751,756,761,767,772,776,780]:
        g=w&(abs(x-k)<3)&(z<z[w].min()+.7)
        if not g.any():continue
        i=np.where(g)[0][np.argmin(y[g])]
        print(int(k),ids[i],n[i],np.round(a[i,2:],4))
if __name__=='__main__':trace()