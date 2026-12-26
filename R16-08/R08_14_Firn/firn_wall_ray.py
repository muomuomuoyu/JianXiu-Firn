"""Intersect the exact support triangles at the fascia and coping. No render changes."""
from firn_projection import *
def ray(x,y,corrected):
    eye,basis=pose('inside')
    f=552.5/np.tan(np.radians(17.))
    direction=np.array([(x-1279.5)/f,(552.-y)/f,1.])@basis
    data=[]
    for group,(v,t) in enumerate(supports(corrected)):
        q=v[t]
        # Moller-Trumbore, two sided
        e=q[:,1]-q[:,0];h=q[:,2]-q[:,0]
        u=np.cross(direction,h)
        a=np.sum(e*u,axis=1)
        ok=abs(a)>1e-10
        a[~ok]=1
        z=eye-q[:,0]
        c=np.cross(z,e)
        s=(z*u).sum(1)/a;w=(direction*c).sum(1)/a
        dist=(h*c).sum(1)/a
        for i in np.flatnonzero(ok&(dist>0)&(s>=0)&(w>=0)&(w+s<=1)):
            data.append([float(dist[i]),group,int(i),*(eye+dist[i]*direction).tolist()])
    data.sort()
    print(x,y)
    for row in data[:7]:print(' ',row[1:3],np.round(row[0],8),np.round(row[3:],7))
    return data
if __name__=='__main__':
    d={k:[ray(x,y,c) for x,y in [(824,336),(826,336),(832,338),(748,332)]] for k,c in [('before',False),('after',True)]}
    for a,b in zip(d['before'][:3],d['after'][:3]):
        assert abs(a[0][0]-a[1][0])<1e-6 and b[0][1]==3 and .00069<b[1][0]-b[0][0]<.00073
    (B/'timber-hit.json').write_text(json.dumps(d,indent=2))
