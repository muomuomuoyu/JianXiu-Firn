#ifndef JX_SNOW_PATH14
#define JX_SNOW_PATH14
// A lit, continuous roof can have both a free-face exposure and a
// diffuse path. Encode only that pair in [8,16). The second channel
// remains the actual floating-point vertical depth at all times.
// 11 bits of sky and 12 bits of path (4 micrometres per step).
bool hasRoofPath14(float tag){return (asuint(tag)&0xff800000u)==0x41000000u;}
float roofTag14(float tag,float path){
    uint sky=uint(round(saturate(tag-1.)*2047.));
    uint lengthQ=min(4095u,uint(round(max(0.,path)*250000.)));
    return asfloat(0x41000000u|(sky<<12)|lengthQ);
}
float roofPath14(float tag,float depth){
    return hasRoofPath14(tag)?float(asuint(tag)&4095u)*.000004:depth;
}
float roofFace14(float tag){
    if(!hasRoofPath14(tag))return tag;
    uint sky=(asuint(tag)>>12)&2047u;
    return sky?1.+float(sky)/2047.:0.;
}
#endif