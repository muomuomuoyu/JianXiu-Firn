#ifndef JIANXIU_SNOW_COVERAGE
#define JIANXIU_SNOW_COVERAGE

// At one micrometre, even the brightest contact grain covers less than 0.11% of a pixel.
static const float SnowContactCullDepth=.000001;
static const float SnowMinVisibleDepth=.000119;
static const float SnowFullCoverageDepth=.0012;

// deposit is bilinearly/mip filtered from the same world-space crystal texture
// used for lighting. Neighbouring pixels remain continuous at lattice boundaries.
float snowGrainThreshold(float deposit,float bedGreen,float driftBlue,float worldStream,float sideWeight){
    float crystals=smoothstep(.18,.77,deposit);
    float bedLimit=lerp(.00012,SnowFullCoverageDepth,crystals);
    if(worldStream>.5)return bedLimit;
    float mantle=saturate(.38*deposit+.21*bedGreen+.68*driftBlue-.157);
    float columnLimit=lerp(.00018,.00095,mantle);
    return lerp(bedLimit,columnLimit,smoothstep(.55,.90,sideWeight));
}
#endif
