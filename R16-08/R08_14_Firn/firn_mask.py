"""Occlusion union of the actual folded blade faces in the native 69 degree tree view.
Binary coverage only. No temporal filter, snow optics, wood, shadows or background."""
from firn_needles import *
from scipy.ndimage import map_coordinates,uniform_filter
shader="""
StructuredBuffer<float3> Pos:register(t0);
RWByteAddressBuffer Pixels:register(u0);
float wedge(float2 u,float2 v){return u.x*v.y-u.y*v.x;}
bool face(float2 a,float2 b,float2 samplePos){
    float det=wedge(a,b);
    float dir=sign(det);
    float x=dir*wedge(a,samplePos),y=dir*wedge(samplePos,b);
    return x>=0.&&y>=0.&&x+y<=abs(det)&&dir!=0.;
}
float2 project(float3 p,float2 r){
    float d=p.x*r.y+p.z*r.x;
    return float2(1279.5,552.)+float2(p.x*r.x-p.z*r.y,-p.y)*FOCAL/d-float2(X0,Y0);
}
[numthreads(128,1,1)]
void Cover(uint3 group:SV_GroupID,uint lane:SV_GroupIndex){
    uint i=128*group.x+lane,j=group.y;
    if(i>=NUM)return;
    float angle=atan(.71/FOCAL)*j;
    float2 r=float2(cos(angle),sin(angle));
    float2 p=project(Pos[i*4+3],r);
    float2 a=project(Pos[i*4],r),b=project(Pos[i*4+1],r),c=project(Pos[i*4+2],r);
    int2 low=max(int2(0,0),int2(ceil(min(min(p,a),min(b,c)))));
    int2 high=min(int2(WIDTH-1,HEIGHT-1),int2(floor(max(max(p,a),max(b,c)))));
    a-=p;b-=p;c-=p;
    [loop]for(int y=low.y;y<=high.y;y++)
        [loop]for(int x=low.x;x<=high.x;x++){
            float2 q=float2(x,y)-p;
            if(face(a,b,q)||face(b,c,q)){
                uint at=(j*HEIGHT+y)*WIDTH+x;
                Pixels.InterlockedOr((at>>5)*4,1u<<(at&31u));
            }
        }
}
"""
w,h,x0,y0=768,384,1200,280
steps=13
foc=552.5/np.tan(np.radians(json.loads((scene/'deep/needles/view.json').read_text())['fov']/2))
def raster(v):
    eye,basis=camera(69)
    roots,tips=sprigs()
    q=(v[:,tips]-eye)@basis.T
    z=q[:,:,2]
    xp,yp=(q[:,:,:2]*foc/np.maximum(.001,q[:,:,2:3])).transpose(2,0,1)
    ok=(z>.07)&(abs(xp+1279.5-x0-w/2)<w/2+foc*.06/np.maximum(.07,z)+20)&(abs(552-yp-y0-h/2)<h/2+foc*.06/np.maximum(.07,z)+20)
    shoot,idx=np.where(ok)
    side=(tips[idx]-roots[idx]-3)%3
    tri=roots[idx,None]+(side[:,None]+np.arange(3))%3
    data=(v[shoot[:,None],np.c_[tri,tips[idx]]]-eye)@basis.T
    data=np.ascontiguousarray(data[data[:,:,2].min(axis=1)>.07],'f4')
    n=len(data)
    g=Hardware()
    try:
        g.input(data,0,12)
        size=w*h*steps//8
        target=g.buf(size,128,np.zeros(size//4,'u4'))
        desc=(U*5)(39,1,0,size//4,1)
        view=g.create(8,(P,target),(P,desc))
        call(g.c,68,None,(U,0),(U,1),(P,C.byref(view)),(P,None))
        defines=''.join('#define '+k+' '+str(val)+'\n' for k,val in dict(WIDTH=w,HEIGHT=h,X0=x0,Y0=y0,NUM=n,FOCAL=round(float(foc),5)).items())
        code=compile_shader(defines+shader,'Cover','NeedleSweep.compute')
        cs=g.create(18,(P,C.c_char_p(code)),(C.c_size_t,len(code)),(P,None))
        call(g.c,69,None,(P,cs),(P,None),(U,0))
        call(g.c,41,None,(U,(n+127)//128),(U,steps),(U,1))
        # Read back as uints, including words corresponding to signalling NaNs.
        buf=download(g,target,g.buf(size,0),size).view('u1')
        return np.unpackbits(buf,bitorder='little').reshape(steps,h,w),n
    finally:g.close()
def compare(mask):
    y,x=np.mgrid[16:h-16,24:w-24]
    x=(x+x0-1279.5)/foc
    y=(552-y-y0)/foc
    reg=[]
    for i,img in enumerate(mask):
        a=np.arctan(.71/foc)*i
        d=np.cos(a)+x*np.sin(a)
        px=1279.5-x0+foc*(x*np.cos(a)-np.sin(a))/d
        py=552-y0-foc*y/d
        reg.append(map_coordinates(img.astype('f4'),[py,px],order=1,mode='nearest'))
    q=np.stack(reg)
    out={}
    for k in (1,4,8):
        tile=uniform_filter(q,size=(1,k,k))
        out[str(k)]=dict(mean=float(tile.mean()),rms=float(np.mean(tile.var(axis=0))**.5),meanAbsStep=float(abs(np.diff(tile,axis=0)).mean()))
    return out
def main():
    report={}
    for name in ['axial','updated']:
        for _ in range(40):
            if free_mb()>2300:break
            time.sleep(1)
        if free_mb()<1650:raise RuntimeError('No space for the crown audit')
        v,d=replay('axial' if name=='axial' else False)
        assert d.max()<.01
        mask,n=raster(v)
        del v
        assert .05<mask.mean()<.85
        report[name]=dict(blades=n,coverage=compare(mask))
        print(name,n,report[name]['coverage'],flush=True)
        for i in [0,4,8,12]:
            (B/'temp'/(name+str(i)+'.bits')).write_bytes(np.packbits(mask[i],bitorder='little').tobytes())
    (B/'needle-pan.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
