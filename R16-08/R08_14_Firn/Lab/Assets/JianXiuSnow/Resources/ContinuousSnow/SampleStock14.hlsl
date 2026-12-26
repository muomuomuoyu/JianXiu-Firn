#ifndef JX_SAMPLE_STOCK14
#define JX_SAMPLE_STOCK14
// x, y, z, w are (--),(+-),(-+),(++). A control point outside
// the donor footprint falls back to its weighted parent depth.
#include "LeafRank14.hlsl"
StructuredBuffer<uint> ChildLookup;
StructuredBuffer<float4> PreviousLeaves,CurrentLeaves;
uint RefinedGroups;
float ReceiverPitch;
float receiverDepth(uint donor,float2 horizontal,float2 history,float blend){
    float mean=max(0.,lerp(history.y,history.x,blend));
    if(mean<=0.||RefinedGroups==0)return mean;
    uint row=JX_LEAF_AT14(ChildLookup,donor);
    if(row==0||row>RefinedGroups)return mean;
    float2 distanceInCells=abs(horizontal)/ReceiverPitch;
    float influence=1.-smoothstep(.38,.86,max(distanceInCells.x,distanceInCells.y));
    if(influence<=0.)return mean;
    float4 offsets=lerp(PreviousLeaves[row-1],CurrentLeaves[row-1],blend);
    float2 uv=saturate(.5+2.*horizontal/ReceiverPitch);
    float residual=lerp(lerp(offsets.x,offsets.y,uv.x),lerp(offsets.z,offsets.w,uv.x),uv.y);
    // The finer free surface can submerge an edge, but the support of
    // this interpolated contact still spans a fraction of a parent cell.
    float mobility=lerp(.66,.32,smoothstep(.011,.082,mean));
    return max(0.,mean+influence*mobility*residual);
}
#endif
