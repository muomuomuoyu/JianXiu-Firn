// Links are relative to the global receiver, never the upload page.
// Layouts 1..3 retain self links. Only the verified gallery (layouts 4, 5)
// has strictly directed links, with magnitude zero reserved for no link.
uint ShortBed14;
// Layouts 0..4 retain the original +12/+16/+20/+24 convention.
// Layout 5 uses the high half of the 4096-word axes header to address
// one page-local dictionary per attribute. All values remain bitwise exact.
// Layout 2 starts with 4096 original IEEE words. The virtual first
// attribute is inside the prefix, so even receiver zero cannot underflow.
// Layout 4 has three rank words per 32 receivers after the axis prefix.
static const uint RankedBase14=16380u+12u*((7746300u+31u)/32u);
uint bedOffset14(uint i){
    if(ShortBed14==5u)return RankedBase14+16u*i;
    if(ShortBed14==4u)return RankedBase14+24u*i;
    if(ShortBed14==3u)return 16380u+28u*i;
    return ShortBed14==2u?16380u+32u*i:i*(ShortBed14!=0u?36u:44u);
}
int bedColumn14(uint p){
    int result14=0;
    [branch]if(ShortBed14>=4u){
        uint i=ShortBed14==5u?(p-RankedBase14)>>4:(p-RankedBase14)/24u;
        uint3 group14=Bed.Load3(16384u+12u*(i>>5));
        uint bit14=1u<<(i&31u);
        int slot14=(group14.y&bit14)!=0u?int(group14.x+countbits(group14.y&(bit14-1u))+1u):0;
        result14=(group14.z&bit14)!=0u?~slot14:slot14;
    }else{
        int cell=asint(Bed.Load(p+24u));
        result14=ShortBed14==3u?(cell<<8)>>8:cell;
    }
    return result14;
}
uint bedTable14(uint i){return 8192u+16u*(i>>16);}
uint bedClearance14(uint i){
    uint p=bedOffset14(i);
    uint value14=0u;
    [branch]if(ShortBed14==5u)
        value14=Bed.Load(4u*(Bed.Load(bedTable14(i)+4u)+(Bed.Load(p+8u)>>16)));
    else value14=Bed.Load(p+12u);
    return value14;
}
uint bedSkies14(uint i){
    uint p=bedOffset14(i);
    uint value14=0u;
    [branch]if(ShortBed14==5u)
        value14=Bed.Load(4u*(Bed.Load(bedTable14(i)+8u)+(Bed.Load(p+12u)&65535u)));
    else value14=Bed.Load(p+16u);
    return value14;
}
uint bedFlags14(uint i){
    uint p=bedOffset14(i);
    uint value14=0u;
    [branch]if(ShortBed14==5u)
        value14=Bed.Load(4u*(Bed.Load(bedTable14(i)+12u)+(Bed.Load(p+12u)>>16)));
    else value14=Bed.Load(p+20u);
    return value14;
}
float4 bedSite14(uint i){
    uint p=bedOffset14(i);
    uint4 result=0;
    [branch]if(ShortBed14>=2u){
        uint3 r=Bed.Load3(p+4u);
        uint bits=ShortBed14>=4u?11u:ShortBed14==3u?12u:16u;
        uint mask=(1u<<bits)-1u;
        uint x=Bed.Load((r.x&mask)*4u);
        uint z=Bed.Load(((r.x>>bits)&mask)*4u);
        [branch]if(ShortBed14==5u){
            uint2 table14=Bed.Load2(bedTable14(i));
            uint y=Bed.Load(4u*(table14.x+(r.y&65535u)));
            uint cap=Bed.Load(4u*(table14.y+(r.y>>16)));
            result=uint4(x,y,z,cap);
        }else result=uint4(x,r.y,z,r.z);
    }else result=Bed.Load4(p);
    return asfloat(result);
}
int4 bedLinks14(uint i){
    uint offset=bedOffset14(i)+28u;
    int4 outputLinks=int4(-1,-1,-1,-1);
    [branch]if(ShortBed14>=4u){
        uint x14=Bed.Load(offset-24u),z14=Bed.Load(offset-(ShortBed14==5u?12u:4u));
        int l14=int(((x14>>22)&31u)|((z14>>25)&32u));
        int r14=int((x14>>27)|((z14>>26)&32u));
        int f14=int(z14&32767u),b14=int((z14>>15)&32767u);
        outputLinks=int4(l14==0?-1:int(i)+l14,r14==0?-1:int(i)-r14,
                         f14==0?-1:int(i)+f14,b14==0?-1:int(i)-b14);
    }else if(ShortBed14==3u){
        int l=asint(Bed.Load(offset-24u))>>24;
        int r=asint(Bed.Load(offset-4u))>>24;
        int z=asint(Bed.Load(offset));
        int a=(z<<16)>>16,b=z>>16;
        outputLinks=int4(l==-128?-1:int(i)+l,r==-128?-1:int(i)+r,
                         a==-32768?-1:int(i)+a,b==-32768?-1:int(i)+b);
    }else if(ShortBed14!=0u){
        uint2 packed=Bed.Load2(offset);
        int4 delta=asint(packed.xxyy<<uint4(16,0,16,0))>>16;
        [unroll]for(int k=0;k<4;k++)
            outputLinks[k]=delta[k]==-32768?-1:int(i)+delta[k];
    }else{
        outputLinks=asint(Bed.Load4(offset));
    }
    return outputLinks;
}