from contour_metrics import *
for w in ('deep','settled'):
    g=np.fromfile(D/f'bench/apron-{w}.bin.profile','<f4').reshape(-1,8)
    for view in ('steps','toe'):
        h=read('quick/jx-apron-steps-'+w+'-'+view)
        mask=(abs(g[:,2]+8.66)<.004)&(g[:,0]>=3.595)&(g[:,0]<5.795)
        p=project(g[mask,:3],view)
        p=p[(p[:,1]>88)&(p[:,1]<1017)&(p[:,0]>5)&(p[:,0]<2555)]
        t=np.arange(-80,81)
        v=map_coordinates(h,[p[:,1,None]+t,p[:,0,None]+t*0],order=1,mode='nearest').mean(0)
        e=(v[4:]-v[:-4])/4
        print(w,view,'peak',t[abs(e).argmax()+2],np.round(v[40:121:4],2))
    print(w,'mean grade')
    for z in np.arange(-8.66,-8.49,.01):
        m=(abs(g[:,2]-z)<.004)&(g[:,0]>3.6)&(g[:,0]<5.8)
        print(round(z,3),np.round(g[m][:,[1,5,7]].mean(0),4))