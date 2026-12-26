from compile13 import *
for name,kernels in [('SnowMPM','PlanLayers14 ClearMaterial ResetFlight14 Seed SeedFlight14 Scatter Gather Finish PrepareCount Impact14 Land14 EmitFragments14 LaunchRoof14 CrossSurface14'),('MeshClimate','ExchangeLoadedPack')]:
    f=name+'.compute'
    s=read(f)
    code=re.sub(r'^#pragma kernel .*','',s,flags=re.M)
    for option in ['',('JX_GRID_TAIL14' if name=='SnowMPM' else 'JX_DIRECT_AGE14')]:
        for kernel in kernels.split():
            src='#define JX_SPARSE14 1\n'+('#define '+option+' 1\n' if option else '')+code
            compiled=compile_shader(src,kernel,f)
            assert len(compiled)>100
            print(name,option,kernel,len(compiled),flush=True)
