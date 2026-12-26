// Exact footprint bond. Evaluate from the immutable, patched bed instead
// of retaining a second 32-bit lane at every receiver. Reuse existing
// flags and links when the caller already needs them for transport.
float supportBond14(uint meta,int4 links,float pitch){
    uint run=(meta>>1)&63u;
    [unroll]for(uint k=0;k<4;k++){
        if(links[k]<0 && (meta&(256u<<k))==0)run=0;
    }
    // The bonded layer cannot be larger than the supporting footprint allows.
    // Walls buttress their own boundary. A free rim has half a sample of fetch.
    float supportBond=min(.037,.0015+.31*pitch*(float(run)+.5));
    // Only snow close enough to a physical support can remain bonded. The
    // smoothed substrate grade describes the real support over several samples.
    // On a steep flank the excess is still available to reciprocal downslope flux.
    float grade=float((meta>>16)&255u)/80.;
    supportBond/=1+6.0*max(0,grade-.55);
    return supportBond;
}
#define SITE_BOND14(siteId) supportBond14(bedFlags14((siteId)),bedLinks14((siteId)),Step)

// Vertical stock depth leaving one verified open side in a solver tick.
float releasedLipDepth(float stock,float bonded,uint flags,float pitch){
    float grade=float((flags>>16)&255u)/80.;
    float run=.5*pitch*rsqrt(1+grade*grade);
    return .19*max(0,stock-bonded-.57*run);
}
