#ifndef JX_LEAF_RANK14
#define JX_LEAF_RANK14
// One prefix and one occupancy mask per consecutive 32 parent cells.
// The row order in the survey is strictly ascending. No interpolated
// quantity or physical state is encoded in the lookup table.
uint leafRow14(uint before,uint mask,uint i){
    uint bit=1u<<(i&31u);
    return (mask&bit)!=0u?before+1u+countbits(mask&(bit-1u)):0u;
}
#define JX_LEAF_AT14(table,index) leafRow14(table[2u*((index)>>5u)],table[2u*((index)>>5u)+1u],index)
#endif