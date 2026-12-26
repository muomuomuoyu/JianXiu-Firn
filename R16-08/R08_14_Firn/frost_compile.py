from compile13 import *
import subprocess
def scripts():
    data=Path('E:/Unity/Editors/6000.3.24f1/Editor/Data')
    lab=D/'Lab'
    args=next((lab/'Library/Bee/artifacts').glob('*.dag/Assembly-CSharp.rsp'))
    rsp=D/'bench/frost-check.rsp'
    source=args.read_text('utf-8-sig')
    source=re.sub('^-(out|refout):.*$',r'-\1:"../bench/frost.\1.dll"',source,flags=re.M)
    assert source.count('../bench/frost.')==2 and '-out:"Library/' not in source
    rsp.write_text(source,'utf-8')
    subprocess.run([data/'NetCoreRuntime/dotnet.exe',data/'DotNetSdkRoslyn/csc.dll','-nologo','-noconfig','@'+str(rsp)],cwd=lab,check=True)
    print('ROSLYN PASS',flush=True)
def shaders():
    total=0
    for name in ['DriftingLanding','LipLanding','SnowMPM','MeshClimate','SnowSolid','CanopySnow']:
        f=name+'.compute'
        s=read(f)
        kernels=re.findall(r'^#pragma kernel (\w+)',s,re.M)
        code=re.sub(r'^#pragma kernel .*','',s,flags=re.M)
        defs={'MeshClimate':'JX_DIRECT_AGE14','SnowMPM':'JX_GRID_TAIL14','SnowSolid':'JX_SHARED_NODES'}
        for mode in ['',*([defs[name]] if name in defs else [])]:
            for kernel in kernels:
                compiled=compile_shader(('#define '+mode+' 1\n' if mode else '')+code,kernel,f)
                assert len(compiled)>100
                total+=1
            print(name,mode,len(kernels),flush=True)
    print('DX11 PASS',total,flush=True)
if __name__=='__main__':
    if 'shader' not in sys.argv:scripts()
    if 'csharp' not in sys.argv:shaders()