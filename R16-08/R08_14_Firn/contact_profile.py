from contact_trace import *
a=np.fromfile(D/'bench/rime-edge.raw','<f4').reshape(-1,13)
x,y,z=a[:,2:5].T
ids,n=a[:,:2].view('<i4').T
w=(z<2.8)&(a[:,12]>.0001)
with Image.open(D/'quick/jx-rime-edge-deep-inspect0.png') as f: im=np.asarray(f)[:,:,1]
for k in range(642,775,6):
    v=np.argmax(im[320:436,k]>128)+320
    i=np.argmin(np.where(w,(x-k)**2+(y-v)**2,1e9))
    print('%d y=%d id=%d P'%(k,v,ids[i]),*np.round(a[i,5:8],4),'n',*np.round(a[i,8:11],2),'h',round(float(a[i,-1])*1e3,1))
for phase in ('deep','settled'):
    a=np.fromfile(D/('bench/apron-'+phase+'.bin.profile'),'<f4').reshape(-1,8)
    s=a[(abs(a[:,0]-4.75)<.003)&(a[:,2]<-8.51)]
    print(phase,'height mm,grade,thickness')
    print(np.round(np.array([s[:,1]*1e3,-s[:,5]/s[:,4]*100,s[:,7]*1e3]),1))