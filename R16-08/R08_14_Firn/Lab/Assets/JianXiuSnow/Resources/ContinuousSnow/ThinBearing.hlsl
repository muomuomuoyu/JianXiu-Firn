// Certificate holds the maximum occupied vertical span under an open upper facet.
// All positive-weight survey corners must be thin, funded and from the same support.
float thinBearingRise(uint4 cells,float4 weights,float own,float span){
    if(span<=0. || span>.00039 || own<=span)return 0.;
    float funded=own,group=0.;
    [unroll]for(uint k=0;k<4;k++){
        if(weights[k]<=0.)continue;
        float4 top=FreeTops[cells[k]];
        float survey=-top.z;
        if(survey<=0. || top.y<=span || (group>0.&&group!=survey))return 0.;
        group=survey;funded=min(funded,top.y);
    }
    if(group<=0.)return 0.;
    // Free surface reconstruction takes over when the supported pack is seated.
    return max(0.,funded-span)*(1.-smoothstep(.0012,.0055,own));
}
