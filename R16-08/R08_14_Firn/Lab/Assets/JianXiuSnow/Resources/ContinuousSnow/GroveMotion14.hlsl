// One deterministic motion law for culling, integration and rendering.
// Only a packet index is needed in the visible list.
float grovePhase14(uint i){return frac((i%997u)*.61803398875);}
float3 groveVelocity14(uint i,float age,float2 wind){
    // Linear drag with a five m/s terminal speed and attenuated wind in the grove.
    float settle=1-exp(-1.962*age);
    float2 drift=wind*lerp(.095,.215,grovePhase14(i));
    float seed=grovePhase14(i)*6.2831853;
    float curl=sin(seed*3+age*5.7);
    drift+=settle*float2(.35*cos(seed+age*4.1),.29*curl);
    bool small=(i&1u)!=0;
    float shatter=smoothstep(.12,.37,age);
    drift+=shatter*(small?.74:-.22)*float2(cos(seed),sin(seed*.94));
    float terminal=4.86+.44*cos(1.7*seed)-shatter*(small?1.32:0);
    return float3(drift.x,(-terminal+.18*curl)*settle,drift.y);
}