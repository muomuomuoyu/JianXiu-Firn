#ifndef TIANJIAN_SNOWLAB_PAVILION_EXPOSURE
#define TIANJIAN_SNOWLAB_PAVILION_EXPOSURE
float PavilionExposure(float3 p,float3 origin,float3 halfSize)
{
    float3 q=p-origin;
    float screen=smoothstep(-halfSize.x-.26,-halfSize.x+.49,q.x)
                *(1-smoothstep(halfSize.x+.30,halfSize.x+5.0,q.x));
    float lane=1-smoothstep(.66*halfSize.z,halfSize.z+1.23,abs(q.z-.13*q.x));
    float top=1-smoothstep(halfSize.y-.36,halfSize.y+.75,q.y);
    return 1-.78*screen*lane*top;
}
float3 PavilionGrainPath(float3 p,float3 origin,float3 halfSize)
{
    float3 q=p-origin;
    float distanceInStream=clamp(q.x+halfSize.x,0,10.5);
    float lateral=1-smoothstep(.55*halfSize.z,halfSize.z+1.12,abs(q.z-.12*q.x));
    float belowRoof=1-smoothstep(halfSize.y-.36,halfSize.y+.75,q.y);
    float sheltered=distanceInStream*.72*lateral*belowRoof;
    // Compress the downwind path behind the screen; the particle's velocity there is lower.
    p.x-=sheltered;
    p.z+=sheltered*.09;
    return p;
}
#endif
