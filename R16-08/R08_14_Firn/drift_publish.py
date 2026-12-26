"""Actual PublishRoof14 DX11 draw packet. Include duplicate remaps, both formats, and a partial last wave."""
from firn_replay import *
def main():
    report={}
    for phase in ('first','deep'):
        with np.load(B/('drift-firCrest-'+phase+'.npz')) as file:
            source=np.ascontiguousarray(file['v'])
        ids=np.random.default_rng(42).permutation(len(source)).astype('u4')
        ids=np.r_[ids,ids[:37]]
        g=Hardware()
        try:
            g.input(ids,0,4)
            buf=g.buf(source.nbytes,128,source)
            desc=(U*5)(39,1,0,source.nbytes//4,1)
            view=g.create(8,(P,buf),(P,desc))
            call(g.c,68,None,(U,0),(U,1),(P,C.byref(view)),(P,None))
            for stride in (32,28):
                n=len(ids)
                size=stride*(n+1)
                v=allocate(g,size,1)
                s=re.sub(r'^#pragma kernel .*','',read('SnowSolid.compute'),flags=re.M)
                s=s.replace('uint RoofCount14,RoofStride14;',f'static const uint RoofCount14={n}u,RoofStride14={stride}u;')
                for k,slot in [('Output','u0'),('RoofSource14','t0'),('RoofDraw14','u1')]:
                    s=s.replace(' '+k+';',f' {k}:register({slot});')
                code=compile_shader(s,'PublishRoof14','SnowSolid.compute')
                kernel=g.create(18,(P,C.c_char_p(code)),(C.c_size_t,len(code)),(P,None))
                call(g.c,69,None,(P,kernel),(P,None),(U,0))
                call(g.c,41,None,(U,(n+127)//128),(U,1),(U,1))
                data=download(g,v,g.buf(size,0),size).reshape(-1,stride//4)[:n]
                expected=source[ids]
                for part in (np.s_[:,:3],np.s_[:,-2:]):
                    assert np.array_equal(data[part].view('u4'),expected[part].view('u4'))
                if stride==32:
                    assert np.array_equal(data.view('u4'),expected.view('u4'))
                    continue
                xyz=data[:,3:5].copy().view('<i2')[:,:3]/32767.
                unit=expected[:,3:6]
                err=np.abs(xyz-unit)
                valid=np.linalg.norm(unit,axis=1)>.98
                print('worst',np.max(err)*32767, np.max(np.abs(unit)))
                assert np.array_equal(np.rint(np.clip(unit,-1,1)*np.float32(32767)).astype('<i2'),data[:,3:5].copy().view('<i2')[:,:3])
                # Round-to-nearest integer after float32 multiplication.
                assert err.max()<=.5/32767 + np.finfo('f4').eps*.5
                angles=2*np.arcsin(.5*np.linalg.norm(xyz[valid]-unit[valid],axis=1))
                report[phase]=dict(vertices=n,maxComponentError=float(err.max()),maxChordDeg=float(np.rad2deg(angles.max())),unchangedPositionAndTags=True,fp32Identical=True)
                print(phase,report[phase])
        finally:g.close()
    (B/'drift-publish.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()
