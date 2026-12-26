#ifndef JIANXIU_SNOW_POWDER
#define JIANXIU_SNOW_POWDER

static const float SnowIceIOR = 1.31;
float snowIceFresnel0()
{
    float ratio = (SnowIceIOR - 1.0) / (SnowIceIOR + 1.0);
    return ratio * ratio;
}
#define JX_ICE_INTERFACE_DEFINED 1

// Fold the variance of unresolved analytic grain slopes into the GGX lobe.
// For independent uniform lattice corners with cubic interpolation the
// one-axis gradient variance is (1/5)*(26/35)^2. This approximation is
// restricted to the two explicit lattice bands, so it does not double-count
// the mip-filtered grain map. HDRP alpha is perceptual roughness squared.
float snowFilteredSmoothness(float gloss, float exposure, float coarse, float fine)
{
    float lostVariance = .11036735 * exposure * exposure *
        (.105 * .105 * (1.0 - coarse * coarse) + .205 * .205 * (1.0 - fine * fine));
    float perceptual = 1.0 - gloss;
    float alpha = perceptual * perceptual;
    return 1.0 - sqrt(sqrt(saturate(alpha * alpha + lostVariance)));
}

// Near-surface powder attenuates over millimetres. Lighting supplies the
// blue of the skylight and the darkening from objects above the surface.
float3 snowPowderAlbedo(float thickness, float pore, float packing, float glaze)
{
    float bulk = 1.0 - exp(-max(thickness, 0.0) / .0038);
    float3 fresh = float3(.884, .895, .902);
    float3 compact = float3(.736,.802,.854);
    float3 reflectance = lerp(fresh, compact, saturate(.62 * packing + .85 * glaze));
    return reflectance * lerp(.81,1.,bulk) * lerp(.961,1.031,pore);
}

// Fresh powder contains many randomized small facets. Only a small fraction
// of a pixel can form a resolved bright facet; an ice crust can be continuous.
float snowPowderSmoothness(float facet, float pore, float packing, float crust, float glaze)
{
    float fresh = lerp(.17,.24,pore);
    float solid = saturate(.34*packing+.23*crust+.67*glaze);
    return saturate(lerp(fresh,.69,solid) + lerp(.12,.21,solid)*facet);
}

// Source-conforming vertices store their rise along gravity separately from
// the thickness across the contact. Use the same value in every depth pass.
float snowStreamDepth(float encodedContact, float rise)
{
    return max(0.0,rise) * (encodedContact < 0.0 ? saturate(-encodedContact - 1.0) : 1.0);
}

// Frozen world-space pore aggregates. The derivative is analytic so changing
// the camera or tessellation does not move the glints or crease a material seam.
float snowLattice(float3 p)
{
    p=frac(p*float3(.1031,.1030,.0973));
    p+=dot(p,p.yxz+33.33);
    return frac((p.x+p.y)*p.z);
}

// RGB is the derivative with respect to lattice coordinates. A is the value.
float4 snowAggregate(float3 q)
{
    float3 k=floor(q), t=frac(q), u=t*t*(3.0-2.0*t);
    float3 du=6.0*t*(1.0-t);
    float a=snowLattice(k), b=snowLattice(k+float3(1,0,0));
    float c=snowLattice(k+float3(0,1,0)), d=snowLattice(k+float3(1,1,0));
    float e=snowLattice(k+float3(0,0,1)), f=snowLattice(k+float3(1,0,1));
    float g=snowLattice(k+float3(0,1,1)), h=snowLattice(k+float3(1,1,1));
    float ab=lerp(a,b,u.x), cd=lerp(c,d,u.x);
    float ef=lerp(e,f,u.x), gh=lerp(g,h,u.x);
    float lower=lerp(ab,cd,u.y), upper=lerp(ef,gh,u.y);
    float3 gradient=float3(lerp(lerp(b-a,d-c,u.y),lerp(f-e,h-g,u.y),u.z),
                           lerp(cd-ab,gh-ef,u.z),upper-lower)*du;
    return float4(gradient,lerp(lower,upper,u.z));
}

// All distances are metres. Resolve pore clusters only while they subtend a
// pixel. Fine slopes supplied by the mipmapped grain map are already filtered.
void snowSurfaceSample(float3 world,float3 geom,float footprint,float thickness,
    float packing,float crust,float glaze,float3 fineSlope,float3 crystalSlope,
    float pore,float facet,out float3 normal,out float3 albedo,out float smoothness,out float ao)
{
    float loose=saturate(1.0-.72*packing-.36*crust-.62*glaze);
    float build=1.0-exp(-max(thickness,0.0)/.0025);

    // The gradient of a sintered aggregate is band limited by the projected
    // pixel footprint. Reserve most of its slope variance for the fine
    // population. Centimetre-scale relief comes from the accumulated snow.
    float smallResolved=1.0-smoothstep(.00028,.00112,footprint);
    float aggregateResolved=1.0-smoothstep(.00076,.0029,footprint);
    float4 aggregate=float4(0,0,0,.5),small=float4(0,0,0,.5);
    if(aggregateResolved>.001)aggregate=snowAggregate(world/.0042+float3(7.19,16.25,3.43));
    if(smallResolved>.001)small=snowAggregate(world/.0017+float3(27.33,5.51,14.16));
    float exposure=(.30+.70*build)*(.29+.71*loose);
    float3 slope=exposure*(.105*aggregate.xyz*aggregateResolved+.205*small.xyz*smallResolved);
    // Texture micro-slopes are mean filtered in the mip chain. Pixel-poor
    // facets contribute roughness, not high-contrast bumps or flashing dots.
    slope+=exposure*(.36*fineSlope+.19*crystalSlope);
    slope-=geom*dot(geom,slope);
    normal=normalize(geom-slope);
    float pores=saturate(pore+.17*(aggregate.w-.5)*aggregateResolved+.12*(small.w-.5)*smallResolved);
    albedo=snowPowderAlbedo(thickness,pores,packing,glaze);
    float falloff=saturate((1-abs(geom.y))*.92)*smoothstep(.001,.036,thickness);
    albedo*=lerp(float3(1.,1.,1.),float3(.84,.923,.986),falloff);
    float frost=aggregateResolved*loose*facet;
    albedo+=.035*frost;
    float gloss=snowPowderSmoothness(facet*smallResolved,pores,packing,crust,glaze);
    smoothness=snowFilteredSmoothness(gloss,exposure,aggregateResolved,smallResolved);
    ao=saturate(lerp(.923,1.,pores)-.027*packing);
}

#define JX_POWDER_CONTACT_AVAILABLE 1
#define JX_POWDER_PIXEL_FOOTPRINT 1

// Centre the aggregate field and account for the variance lost to trilinear
// interpolation. Clamping symmetrically retains zero mean across grain phases.
float snowContactGrain(float3 q)
{
    float3 t=frac(q);
    t=t*t*(3.0-2.0*t);
    float3 energy=t*t+(1.0-t)*(1.0-t);
    return clamp((2.0*snowAggregate(q).w-1.0)*1.55*rsqrt(energy.x*energy.y*energy.z),-1.0,1.0);
}

// Projected grain area for a loose snow layer. Depth is normal to the support.
// Two effective extinction lengths (metres) keep voids open beyond the first
// few grains. Grain locations redistribute coverage without changing its mean.
float snowContactMean(float depth, float joinDepth)
{
    float mean = 1.0 - (.72 * exp(-depth / .0017) + .28 * exp(-depth / .0039));
    // Match both value and slope as the opaque renderer takes over.
    return mean + (1.0 - mean) * smoothstep(.66 * joinDepth, joinDepth, depth);
}

// A band covering an L-by-L patch averages approximately (L/d)^2 primary grain
// columns. Its coverage deviation scales as d/L. Keep the established primary
// crystal amplitude. Area averaged out of the coarse bands stays in the mean.
static const float SnowGrainSize=.00039, SnowFragmentSize=.00092, SnowClusterSize=.0030;
static const float SnowCoverageAmplitude=.21;
static const float SnowFragmentAmplitude=SnowCoverageAmplitude*SnowGrainSize/SnowFragmentSize;
static const float SnowClusterAmplitude=SnowCoverageAmplitude*SnowGrainSize/SnowClusterSize;

// Integrate the world-locked grain map over the projected footprint. Explicit
// gradients preserve the same scale in thin-film and shadow passes on DX11.
float2 snowCoordinates(float3 p){return p.xz+float2(.312,-.577)*p.y;}
float snowCoverageBand(float3 world,float3 phase,float size,float3 dx,float3 dy,float diameter)
{
    float scale=1./(512.*size);
    float2 uv=snowCoordinates(world)*scale+phase.xy;
    float2 grain=SAMPLE_TEXTURE2D_GRAD(_Grains,sampler_Grains,uv,snowCoordinates(dx)*scale,snowCoordinates(dy)*scale).rg;
    return clamp((grain.x-grain.y)*2.,-1.,1.)*(1.-smoothstep(1.,6.,diameter/size));
}

float snowContactPixel(float3 world, float depth, float3 dx, float3 dy, float joinDepth)
{
    depth=clamp(depth,0.,joinDepth);
    float diameter=max(length(dx),length(dy));
    float coarse=snowCoverageBand(world,float3(5.6,3.1,8.8),SnowClusterSize,dx,dy,diameter);
    float frag=snowCoverageBand(world,float3(19.1,7.4,2.5),SnowFragmentSize,dx,dy,diameter);
    float crystal=snowCoverageBand(world,float3(22.1,32.7,4.4),SnowGrainSize,dx,dy,diameter);
    float contrast=SnowClusterAmplitude*coarse+SnowFragmentAmplitude*frag+SnowCoverageAmplitude*crystal;
    float mean=snowContactMean(depth,joinDepth);
    return saturate(mean+contrast*min(mean,1.0-mean));
}

float snowContactOpacity(float3 world, float depth, float footprint, float joinDepth)
{
    return snowContactPixel(world,depth,float3(footprint,0,0),float3(0,0,footprint),joinDepth);
}

// 8x8 ordered shadow coverage. Empty and opaque cells have exact endpoints.
float snowShadowThreshold(uint2 texel)
{
    uint2 cell=texel&7u;
    uint rank=0;
    [unroll] for(uint k=0;k<3;k++){
        uint x=(cell.x>>k)&1u, y=(cell.y>>k)&1u;
        rank=(rank<<2u)|((x^y)<<1u)|y;
    }
    return (float(rank)+.5)/64.;
}

float3 snowPerpendicularTangent(float3 n)
{
    float3 axis = abs(n.y) < .85 ? float3(0,1,0) : float3(0,0,1);
    return normalize(cross(axis,n));
}
#endif
