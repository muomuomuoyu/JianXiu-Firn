#ifndef JX_SUBCELL_STOCK_MATH
#define JX_SUBCELL_STOCK_MATH
// Shared scalar code. All quantities are in mm, mm2, mm3 in this local replay.
// A production integration must use a consistent unit scale.
float scSat(float x){return min(1.0f,max(0.0f,x));}
float scSmooth(float a,float b,float x){float t=scSat((x-a)/(b-a));return t*t*(3.0f-2.0f*t);}
float scDepth(float volume,float area){return volume/area;}
float scRequest(float vi,float vj,float ai,float aj,float hi,float hj,float distance,float exchangeArea,float windAlong){
    float di=scDepth(vi,ai),dj=scDepth(vj,aj);
    float diff=(hi-hj)+(di-dj);
    float creep=.017f*scSmooth(25.0f,130.0f,min(di,dj));
    float excess=max(0.0f,abs(diff)-.57f*distance);
    float move=(.19f-creep)*(diff>=0.0f?excess:-excess)+creep*diff;
    float transport=.026f*windAlong;
    move+=transport*min(15.0f,transport>=0.0f?di:dj);
    return move*exchangeArea;
}
float scOutScale(float volume,float area,float bond,float request){
    return request>0.0f?scSat(max(0.0f,volume-area*bond)/request):1.0f;
}
float scInScale(float volume,float area,float cap,float request){
    return request>0.0f?scSat(max(0.0f,area*cap-volume)/request):1.0f;
}
float scAcceptedEdge(float q,float outA,float inA,float outB,float inB){return q*(q>=0.0f?min(outA,inB):min(outB,inA));}
float scDeposition(float volume,float area,float cap,float offered){return min(offered,max(0.0f,area*cap-volume));}
#endif
