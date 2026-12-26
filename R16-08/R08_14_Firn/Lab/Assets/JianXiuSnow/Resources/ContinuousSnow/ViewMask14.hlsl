#ifndef JX_VIEW_MASK14
#define JX_VIEW_MASK14
// One 2-bit lane per support point. Keep caster-only (1) distinct
// from direct visibility (3) even at the boundary of the last group.
StructuredBuffer<uint> Included;
uint ViewBits14(uint node)
{
    return (Included[node >> 4] >> ((node & 15u) * 2u)) & 3u;
}
#endif
