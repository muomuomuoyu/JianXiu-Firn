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
        data=np.memmap(D/'firSplice'/'steady'/(name+'.bin'),'<u4','r')
        g.input(data,slot,stride)
    run(chain[:-2])
    before=download(g,a,stage,n*4)
    run(chain[-2:])
    after=download(g,a,stage,n*4)
    run(['ResetBanks','Surface'])
    out=download(g,output,g.buf(capacity,0),capacity).reshape(-1,8)[:n]
    pos=nodes[:,:3].view('f4')
    x,y,z=out[:,:3].T
    h,t=np.deg2rad([25.,32.])
    front=np.array([np.sin(h)*np.cos(t),-np.sin(t),np.cos(h)*np.cos(t)])
    right=np.array([np.cos(h),0.,-np.sin(h)])
    up=np.cross(front,right)
    p=out[:,:3]-np.array([3.65,.68,-7.18])+5.25*front
    from PIL import Image
    image=np.asarray(Image.open(D/'firSplice/steady-steps.png'))[:,:,1]
    for fov in [34]:
        f=552.5/np.tan(np.deg2rad(fov)*.5)
        px=1279.5+f*(p@right)/(p@front);py=552.-f*(p@up)/(p@front)
        box=(abs(px-2298)<23)&(abs(py-438)<22)
        shade=image[np.clip(np.rint(py).astype(int),0,1104),np.clip(np.rint(px).astype(int),0,2559)]
        band=box&(shade<125)&(abs(px-.882*py-1897)<16.)
        print("sampled",np.c_[px[band],py[band],shade[band],pos[band],out[band,3:8]].round(4))
        for code in range(722,739):
            stripe=box & (np.round(x*100)==code)
            if stripe.any():
                print("stripe",code,int(stripe.sum()),int(shade[stripe].min()),round(float(shade[stripe].mean()),2),out[stripe,3:8].mean(axis=0).round(5))
        ids=np.where(band)[0]
        print('fov',fov,'points',len(ids),flush=True)
        for k in ids[::max(1,len(ids)//7)]:
            print(k,np.round([px[k],py[k]],1),np.round(pos[k],3),np.round(out[k,1:8],4),np.round([before[k],after[k]],5))
        dist=(px-2298)**2+(py-438)**2
        k=dist.argmin()
        if dist[k]<70:
            row=np.where((abs(pos[:,2]-pos[k,2])<.001)&(abs(x-x[k])<.14))[0]
            print('sections (x,bed,pre,post,actual,nx,ny,nz,path,depth)')
            for r in row[np.argsort(x[row])]:
                print(np.round(np.r_[x[r],pos[r,1],before[r],after[r],out[r,1],out[r,3:8]],4))
finally:g.close()