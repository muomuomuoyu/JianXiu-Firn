// Exposed shoulder profile shared by rectangular and sampled receivers.
float lipNoise(float2 p){
    return field(p*3.45+.85*field(p*2.3))+.58*field(p*8.7+1.26*field(p*4.1))+.27*field(p*24);
}
float erosionAt(float wear,float clusters){
    return smoothstep(.08,.93,.32+.52*wear+.78*clusters);
}
