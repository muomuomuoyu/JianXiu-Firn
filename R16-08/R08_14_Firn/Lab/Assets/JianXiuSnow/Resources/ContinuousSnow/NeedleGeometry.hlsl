// The same eight branches and phase functions define twigs and their snow.
ByteAddressBuffer SpraySource;
RWByteAddressBuffer BladeVerts;
uint FirstShoot;
static const uint JointStart14=1608u;
static const uint SprigStride14=JointStart14+7u*6u;
float3 axisVertex(uint id){return asfloat(SpraySource.Load3(32*id));}
uint packBladeN14(float3 n){
    // D3D11 R8G8B8A8_SNORM, fourth component unused by Lit.
    int3 q=int3(round(127.*clamp(n,-1.,1.)));
    uint3 b=asuint(q)&255u;
    return b.x|(b.y<<8)|(b.z<<16);
}
float3 unpackBladeN14(uint v){
    uint3 b=uint3(v,v>>8,v>>16)&255u;
    int3 q=int3(b^128u)-128;
    return safe(float3(q)*(1./127.));
}
void crust(uint i,float3 p,float3 n,float2 tex){
    BladeVerts.Store3(i*20,asuint(p));
    BladeVerts.Store2(i*20+12,uint2(packBladeN14(n),coniferHalf2(tex)));
}
void blade(uint i,float3 p,float3 n,float tint){crust(i,p,n,float2(.0625+saturate(tint)*.375,.5));}
void wood(uint v,float3 a,float3 bend,float3 b,float3 view,float3 side,float r){
    // Three closed cross sections. The woody axis keeps its silhouette
    // when the eye passes underneath it or looks across the bend.
    [unroll]for(uint j=0;j<4;j++){
        float3 n=j==0?view:j==1?side:j==2?-view:-side;
        float3 offset=n*r;
        float tint=.089+.024*saturate(n.y);
        blade(v+j,a+offset,n,tint);
        blade(v+4+j,bend+offset*.71,n,tint+.028);
        blade(v+8+j,b+offset*.30,n,tint+.062);
    }
}
float3 needlePath(float3 a,float3 b,float3 c,float t){
    return lerp(lerp(a,b,t),lerp(b,c,t),t);
}
// A deforming saddle of snow on the real twig. The main stem sections share
// one longitudinal field. Mass still belongs to Storage, even where caps meet.
void mantle(uint v,float3 a,float3 bend,float3 c,float phase,float snow,uint child,
            uint owner,uint segment,out float4 seatProfile){
    seatProfile=0;
    float3 along=safe(c-a),up=float3(0,1,0);
    float3 side=safe(cross(along,float3(.01,1,.05)));
    float3 n=safe(cross(side,along));
    float size=max(.026,length(c-a));
    bool bough=child==0;
    float leader=child<2?1.:0.;
    float part=segment<4u?.25:.5;
    float offset=segment<4u?segment*.25:.5*float((segment-4u)/2u);
    float family=frac(float(owner)*.618034+float(segment<4u?0u:1u+(segment&1u))*.347)*6.283185;
    float seed=bough?family:phase;
    // Steep branch tips have less projected collecting area. Fresh snow
    // remains in the crotch before spreading along the supporting needles.
    float slope=1.-smoothstep(.20,.87,abs(along.y));
    float shelter=.70+.27*sin(seed*2.7);
    float caught=snow*(.30+1.23*slope)*(.32+.73*shelter+.19*leader);
    float wet=smoothstep(.0015,.018,caught)*(.45+.55*slope);
    float t=bough?.50:.37+.055*leader+.15*sin(seed*3.1);
    float3 seat=needlePath(a,bend,c,t);
    if(wet<.004){
        [loop]for(uint q=0;q<66;q++)blade(v+q,seat,n,.9);
        return;
    }
    float radius=wet*min(.035+.018*leader,.206*size+.018)*(.90+.21*cos(seed*1.6));
    float h=min(.018+.008*leader,caught*.62)*(.35+.65*wet);
    // Snow carried by a hanging branch collects at the fork. The
    // exposed tip has less room across the needles and sheds first.
    float hanging=smoothstep(.22,.80,-along.y);
    float exposedTip=smoothstep(.46,.93,offset+part*.5);
    float shed=hanging*(bough?.36+.64*exposedTip:.82);
    // A broad pillow cannot balance on the underside of a steep sprig.
    // Bring the remaining mantle back to its fork. Thin twigs also
    // constrain the transverse size via their usable needle span.
    float nest=1.-.48*shed;
    h*=nest;
    radius*=lerp(.83,1.,slope)*(1.-.34*shed);
    if(!bough)t=lerp(t,.24+.07*sin(seed*2.7),shed);
    float span=wet*min(min(t,.99-t),min((.049+leader*.022)/size,.40+.09*cos(seed)));
    float spanA=span,spanB=span;
    if(bough){
        float bond=smoothstep(.013,.041,caught)*slope*(.76+.24*cos(phase*4.));
        // The thick wooden axis is continuous for all four pieces of
        // this survey pad. A fork needs needle support, a covered stem
        // can carry snow up to the neighbouring section itself.
        if(segment<4u && owner%3u!=2u)
            bond=max(bond,smoothstep(.007,.018,snow)*slope);
        float reach=min(.087,.009/size);
        spanA=lerp(span,.49+(offset>0?reach:0.),bond);
        spanB=lerp(span,.48+(offset+part<1.?reach:0.),bond);
    }
    // On a secondary shoot it is the crotch that retains the cap.
    // The thin terminal length unloads under gravity, leaving its
    // needles exposed even when the parent pad is carrying a deep load.
    if(child>=2u){
        float retention=slope*(1.-.68*exposedTip*hanging);
        float viable=lerp(.011,.026,retention);
        spanB=min(spanB,viable/size);
        spanA=min(spanA,(viable+.004)/size);
    }
    spanB*=1.-.31*shed;
    float run=(spanA+spanB)*size;
    radius=min(radius,.42*run+.007*wet);
    h=min(h,.30*run+.005*wet);
    float skew=sin(seed*4.63);
    float2 patch=float2(.753+.021*skew,.5+.077*sin(seed*5.2));
    float du=min(.166,(spanA+spanB)*size*1.24);
    float wind=dot(side.xz,Wind)/max(10.,length(Wind));
    // Ends meet the bark, with curved shoulders instead of pointed tips.
    crust(v,needlePath(a,bend,c,t-spanA)+n*h*.09,safe(-along+.28*n),patch-float2(du,0));
    crust(v+65,needlePath(a,bend,c,t+spanB)+n*h*.085,safe(along+.28*n),patch+float2(du,0));
    [loop]for(uint band=0;band<8;band++){
        float x=sin((float(band)-3.5)*.371);
        float u=t+(x<0?spanA:spanB)*x;
        float3 spine=needlePath(a,bend,c,u);
        float3 tangent=safe(lerp(bend-a,c-bend,u));
        float3 lateral=safe(cross(tangent,float3(.01,1,.05)));
        float3 top=safe(cross(lateral,tangent));
        // A pocket has only eight longitudinal rings. Sample a smooth
        // physical arc instead of squeezing the same high frequencies
        // into a short fork and a long unsupported end of the crown.
        float axis=bough?(offset+part*u)*1.76:u;
        float lobe=sin(seed*3.5+axis*9.3);
        float ridge=cos(seed*2.6+axis*12.7);
        // Uneven lips straddle a node only at high load. Let the
        // narrow section sit lower on exposed outer shoots.
        float gate=pow(saturate(1.-x*x),bough?.31:.36);
        // Keep a round end grain even on a steep, sparsely loaded tip.
        // Reduce both axes together at a break so the fork shows through.
        float split=sin(axis*7.9+phase*2.7+.44*lobe);
        gate*=1.-.52*smoothstep(.37,1.09,split-.25*ridge)*(1.-.18*wet);
        float fringe=sin(phase*4.7+u*9.6)+.52*cos(seed+u*13.5);
        float apron=.98+.17*lobe+.110*ridge+.12*fringe;
        float pinch=1.- .58*smoothstep(.32,1.05,-.65*lobe-.38*ridge-.31*fringe);
        // Use the exposed run in metres to limit curvature on a
        // small secondary fork. A second artificial waist between
        // two supported sections used to split one seat into beads.
        float fineFork=child>=2u?1.-smoothstep(.075,.165,run):0.;
        float spreadGate=pow(saturate(1.-x*x),.54);
        gate=lerp(gate,spreadGate,.82*fineFork);
        pinch=lerp(pinch,1.,.80*fineFork);
        apron=lerp(apron,.84-.20*x,.78*fineFork);
        float width=radius*gate*apron*pinch*(1.-.32*x*shed);
        // A twig can only bridge as far as the paired needles reach.
        // Taper the widest shelves without a flat, clipped silhouette.
        // Main stems carry additional support from neighbouring sprays.
        float reach=bough?.081:.040+.008*leader;
        width*=reach*rsqrt(reach*reach+width*width);
        float depth=h*gate*(.85+.17*lobe+.13*ridge+.152*fringe)*(.50+.50*pinch);
        if(child>=2u){
            // Fine shoots bear a film along their spine. Their parent
            // pad already carries the deeper drift on the main branch.
            float support=saturate(1.-u);
            float cap=min(.42*width,.0032+.0045*support);
            depth=lerp(depth,min(depth,cap),fineFork);
            width*=lerp(1.,.52+.22*support,fineFork);
        }
        float bias=.23*wind+.205*sin(axis*9.7+seed)+.12*skew+.091*fringe;
        // Keep the entire footprint close enough to straddle the axis.
        // Pull the overhang down only on the outboard side.
        spine+=lateral*width*clamp(bias,-.34,.34)+top*depth*(.41+.082*ridge);
        // Rotate the octagon harmonics once per band. The two orthogonal
        // coefficients describe the loaded and scoured flanks independently.
        float gustA,gustB;sincos(seed*3.3+axis*17.,gustA,gustB);
        float flakeA,flakeB;sincos(axis*13.4+seed,flakeA,flakeB);
        [unroll]for(uint j=0;j<8;j++){
            const float2 rim[8]={float2(0,1),float2(.7071,.7071),float2(1,0),float2(.7071,-.7071),
                                 float2(0,-1),float2(-.7071,-.7071),float2(-1,0),float2(-.7071,.7071)};
            float y=rim[j].x,z=rim[j].y;
            float drift=((j&1u)!=0?-1.:1.)*(gustA*z+gustB*y);
            float flake=flakeB*(1.-1.84*z*z)-flakeA*z*(1.97-1.54*z*z);
            // The dust gathers in pockets rather than an even cylinder.
            float knot=drift*flake;
            float ledge=smoothstep(.02,.94,drift*.51+.33*ridge+.45*z*wind);
            float across=width*z*(1.+z*(.17*skew+.14*flake)+.07*drift+.058*knot-.26*ledge);
            float thick=depth*(y<0?.53:1.)*y*(1.+.11*drift+.08*flake);
            // The low side settles under gravity. Keep the centre embedded
            // along the wood so the load cannot float off at low coverage.
            float loadSide=saturate(.38+.45*lobe+.25*drift+.4*z*wind);
            float sag=z*z*min(width*.43,depth*.82)*(.59+.48*z*wind+.28*flake+.75*loadSide);
            float3 p=spine+lateral*across+top*thick-up*sag*(1.-.27*ledge);
            p+=tangent*(min(.006,size*.055)*gate*(z*skew+.49*drift));
            float3 unit=safe(top*(y+.17*z*z+.064*knot)+lateral*(z*(.71+.28*y)+.12*flake)+tangent*(x*.71-.18*ridge+.12*drift));
            float2 uv=patch+float2(du*x+across*.42,across*5.2+thick*2.1);
            crust(v+1+band*8+j,p,unit,uv);
        }
    }
    // Share the actual seat and its two spans with the supporting
    // needles. No extra collection or storage is involved.
    seatProfile=float4(t,rcp(max(.002,spanA)),rcp(max(.002,spanB)),wet*nest);
}
// Vertex offsets for 8 woody axes, followed by the four snow saddles.
// Total allocation and the wood at the two ends of a join are invariant.
static const uint shootStart14[9]={0,102,366,558,750,918,1080,1212,1344};
static const uint twins14[8]={10,28,20,20,16,16,12,12};
uint bladeCount14(uint k){
    uint twins=twins14[k];
    return 6u*twins+(shootStart14[k+1]-shootStart14[k]-12u-9u*twins)/2u;
}
uint needleBase14(uint k,uint id,out uint slot,out uint node){
    uint twins=twins14[k];
    uint end=twins*6u;
    uint extra=id> end?id-end:0u;
    node=id<end?id/6u:twins+extra/3u;
    slot=id<end?id%6u:extra%3u;
    return id<end?9u*node:9u*twins+6u*(extra/3u);
}
[numthreads(64,1,1)]
void Needles(uint axisID:SV_DispatchThreadID){
    uint shoot=axisID/8u,child=axisID%8u;
    if(shoot>=1320u)return;
    shoot+=FirstShoot;
    uint start=axisID/8u*SprigStride14;
    uint v=start+shootStart14[child];
    uint pad=NearTrees[shoot/1320u]*165u+shoot%1320u/8u;
    uint k=shoot*43u;
    float3 a=axisVertex(k+1),b=axisVertex(k+4),c=axisVertex(k+7);
    float3 up=float3(0,1,0);
    float3 along=safe(c-a);
    float3 across=safe(cross(along,up));
    float phase=frac(float(shoot%1320u)*.618034+child*.317+frac(pad*.0313))*6.283185;
    float3 centreRoot=a,centreTip=c;
    float3 mid=2.*b-.5*(a+c);
    float height=ShowSnow?max(0.,Storage[pad].x):0.;
    float scale=clamp(length(c-a),.077,.41);
    float stem=.00255;
    if(child==0){
        // Eight intervals of the three supporting boughs. Secondary
        // shoots attach directly to these deformed spines.
        uint j=shoot%8u;
        uint section=pad*36u+(j<4?0u:(j%2+1)*9u);
        float start=j<4?.25*j:.5*float((j-4u)/2u);
        float end=start+(j<4?.25:.5);
        centreRoot=onBough(section,start);centreTip=onBough(section,end);
        mid=2.*onBough(section,.5*(start+end))-.5*(centreRoot+centreTip);
        stem=.0067-.0033*start;
    }else if(child>=2){
        float s=child%2u?-1.:1.;
        float t=.1+.114*(child-2)+.066*cos(phase*2.);
        centreRoot=needlePath(a,mid,c,t);
        float3 forward=safe(lerp(mid-a,c-mid,t));
        float3 spread=safe(cross(forward,up));
        float3 r=spread*s*(.69+.26*cos(phase))+forward*(.65+.32*sin(phase));
        r+=up*(.45*cos(phase*3.1)-.09-.22*t-.19*smoothstep(.011,.045,height));
        centreTip=centreRoot+safe(r)*(scale*(.58+.17*sin(phase*4.))*(1.-.40*t));
        mid=lerp(centreRoot,centreTip,.52)+scale*(.085*spread*sin(phase)-(.048+.043*cos(phase*3.6))*up);
        stem=.00161;
    }
    float3 dir=safe(centreTip-centreRoot);
    float3 side=safe(cross(dir,float3(.01,1,.05)));
    float3 norm=safe(cross(side,dir));
    float3 elbow=needlePath(centreRoot,mid,centreTip,.5);
    wood(v,centreRoot,elbow,centreTip,norm,side,stem);
    uint pair=(pad*71u+shoot%8u*11u)%3u;
    float4 seat=0;
    if(child<2u || (child-2u)/2u==pair){
        uint pocket=child<2u?child:2u+(child&1u);
        mantle(start+1344u+pocket*66u,centreRoot,mid,centreTip,phase,height,child,pad,shoot%8u,seat);
    }
    float seed=sin(phase*13.4);
    float wet=smoothstep(.002,.038,height);
    // A rotating three-sided stem section shares only its buried basal
    // corners. The three needles attach to distinct sides of the wood.
    // Small longitudinal stagger and independent tip azimuth avoid whorls
    // in the silhouette, at unchanged vertex storage.
    uint insertions=bladeCount14(child);
    float vigour=smoothstep(.058,.185,length(centreTip-centreRoot));
    [loop]for(uint i=0;i<insertions;i++){
        float jitter=sin(4.137*i+phase*3.1);
        uint slot,nodeIndex;
        uint j=v+12u+needleBase14(child,i,slot,nodeIndex);
        uint sideId=slot%3u;
        float tier=slot>=3u?1.:-1.;
        float nodes=float(insertions/3u-twins14[child]);
        // Each triangle starts between two corners of this ring.
        // Jitter the ring as a unit. Independent offsets formerly
        // made the basal edge centimetres wide on a long bough.
        float t=(float(nodeIndex)+.5+.298*sin(float(nodeIndex)*4.137+phase*3.1))/nodes;
        // Insertion density increases toward the terminal bud. Retain
        // monotonic arc order and continuous spiral orientation.
        t+=t*(1.-t)*(.21+.08*seed);
        float rot=phase+nodeIndex*2.39996+2.0943951*sideId+.29*cos(t*13.+phase);
        float s,co;sincos(rot,s,co);
        float3 attach=side*s+norm*co;
        sincos(rot+1.04719755+.45*tier+.25*sin(phase*3.+i*1.83),s,co);
        float3 tangent=safe(lerp(mid-centreRoot,centreTip-mid,t));
        float3 radial=side*s+norm*co;
        float3 binormal=safe(cross(tangent,radial));
        radial=cross(binormal,tangent);
        // The visible twig is two linear segments. Attach to it exactly
        // even at the midpoint where a quadratic curve leaves the wood.
        float3 core=t<.5?lerp(centreRoot,elbow,2.*t):lerp(elbow,centreTip,2.*t-1.);
        float3 pos=core+radial*stem*(.59-.42*t);
        // A shared root ring is under the needle scales. Set its
        // width from local shoot vigour and node age rather than the
        // viewing distance. All three sides use the same section.
        float collar=.00109+.00014*vigour+.00009*seed-.00008*t;
        float3 attachment=core+attach*collar;
        float bud=smoothstep(.64,1.,t);
        float fan=.17*cos(t*7.+phase)+.055*sin(18.*t+phase*2.7);
        float delta=t-seat.x;
        float contact=seat.w*(1.-smoothstep(.52,1.32,abs(delta)*(delta<0?seat.y:seat.z)));
        float sweep=.098*vigour+.105*bud+.058*co+.11*tier+.046*jitter;
        // Open each side of the spray towards light. Lower, older
        // needles hang out from the wood. Terminal buds point ahead.
        float light=saturate(.51+.47*radial.y+.17*seed);
        float spread=(1.-bud)*(.19+.13*jitter)*(1.-.68*light);
        float3 axis=safe(radial*(.94-.24*t+fan-sweep+spread)
                +tangent*(.29+.48*t+.16*bud-fan+sweep-spread)
                +up*(.23+.16*seed+.12*light-.17*wet-.28*contact));
        // Shorter needles crowd the buds. The paired insertions at a
        // node differ in length, so their tips do not form a fan edge.
        float reach=(.027+.0048*jitter-.006*bud)*(.99+.09*seed+.10*cos(t*11.+phase))*(.89+.19*vigour);
        reach*=1.+.085*tier*sin(phase*2.7+float(nodeIndex)*.93);
        reach*=.93+.13*light+.11*sin(phase*6.2+float(nodeIndex)*1.47);
        float twist=.66*sin(phase*4.9+float(i)*1.31);
        float3 keel=safe(binormal+twist*cross(binormal,axis));
        float3 tip=pos+axis*reach;
        float3 n=safe(cross(axis,keel));
        // A folded blade has no distinguished front. Transport the
        // lighting direction onto its cross section without choosing
        // between two antipodal normals at grazing incidence.
        float3 skyward=radial+.67*up;
        n=safe(n*dot(n,skyward)+.46*up+.27*radial);
        // Older, woody axes are self-shaded. The fine terminal shoots
        // transmit more skylight, especially at the exposed bud.
        float mature=smoothstep(.0016,.00265,stem);
        float tint=clamp(.435+.133*t+.082*co+.074*seed+.031*jitter-.123*mature,.235,.665);
        float tuft=.45*sin(t*9.5+phase*2.2)+.18*seed;
        float frost=wet*smoothstep(-.40,.56,axis.y+tuft)*(.47+.53*smoothstep(.01,.24,t))*(.84+.16*co);
        // Snow binds most strongly at the root of a load-bearing
        // needle. Leave a mottled margin of dark tips below the seat.
        float bound=contact*smoothstep(-.48,.65,radial.y+.29*jitter+.22*seed);
        float crusted=lerp(frost,1.,saturate(bound*1.35));
        // The root is surrounded by the twig and the other needles on
        // its ring. Preserve root contrast without sharpening the exposed tip.
        float collarTint=max(.18,tint-.194*(.84+.16*(1.-light)));
        // A packed seat scatters more light than the sparse frost
        // on a free blade. Keep their transition inside the lookup ramp.
        float base=lerp(collarTint,.913+.045*bound,max(frost*.93,crusted*.97));
        // The root corners encode the transverse footprint. The other
        // coordinate retains the original material ramp.
        if(slot<3u)crust(j+sideId,attachment,safe(.68*attach+.70*up+.15*tangent),
            float2(.0625+.375*saturate(base),.18+.085*sideId));
        // A tapered needle admits diffuse skylight through its thin end.
        // Integrate the sky-facing sector of its section, independent of
        // which of the two faces survived this subpixel sample. Leave the
        // snow-covered fraction and the occluded collar on their own ramps.
        float open=saturate(.51+.29*axis.y+.20*light-.21*contact);
        float thin=saturate(.26+(.031-reach)*30.+.24*bud);
        float transmittance=(.43+.42*thin)*open;
        float3 ambient=safe(up*(1.-.52*axis.y*axis.y)-axis*(.39*axis.y)+.16*radial);
        float3 endNormal=safe(lerp(safe(n+.19*axis+(.36+.24*bud)*up),ambient,transmittance));
        float dryTip=min(.744,tint+.084+.057*bud+transmittance*.112);
        // A cone carries progressively less absorbing tissue toward its tip.
        // Integrate an azimuthal section rather than assigning a fully opaque
        // fibre normal to a blade that pinches to a zero-width endpoint.
        // The beam area projected perpendicular to this blade is reduced
        // by the obliquity of its root plane. Use the same axis for both
        // folds so a visibility change cannot switch the optical response.
        float section=abs(dot(axis,dir));
        float thickness=collar*(.34+.66*sqrt(section));
        // Use the mean path through a taper rather than its basal diameter.
        // Dense snow on the collar retains the longer absorption path.
        float path=thickness*lerp(1.,.51,thin*(1.-contact));
        // The last section tapers from twice the mean path to zero.
        // Integrate exp(-extinction*x) over that interval. Sampling only
        // the mean underestimates transmission on thin backlit blades.
        float tau=2.*.69314718*1180.*path;
        float integral=tau<.001?1.-.5*tau:(1.-exp2(-2.*1180.*path))/tau;
        float through=integral*(.44+.56*open);
        float diffuse=saturate(through*(1.-.72*contact));
        float3 transmitted=safe(up+.35*radial-.32*axis*axis.y);
        endNormal=safe(lerp(endNormal,transmitted,diffuse));
        float tail=lerp(dryTip,.802,diffuse);
        float tipTone=lerp(tail,.945,frost*smoothstep(-.1,.66,axis.y));
        crust(j+3u+slot,tip,endNormal,float2(.0625+.375*saturate(tipTone),.965));
    }
}

// Separate dispatch. All blades and the bent wood are immutable by this point.
// Each thread owns one cross-section, including its normals. No atomics, no
// feedback into Storage and no dependence on the camera or on nearby tree slots.
float3 needlePoint14(uint k){return asfloat(BladeVerts.Load3(k*20u));}
// The canopy generator uses a quadratic centreline. The rendered wood
// follows two chords. Join each real child ring to the closest point of
// the two real parent segments after their deformation is complete.
float3 ringCenter14(uint start){
    return .5*(needlePoint14(start)+needlePoint14(start+2u));
}
float3 closestWood14(float3 a,float3 b,float3 p){
    float3 d=b-a;
    return a+d*saturate(dot(p-a,d)/max(1.e-12,dot(d,d)));
}
void branchCollar14(uint shoot,uint child){
    uint start=shoot*SprigStride14;
    uint parent=start+shootStart14[child==1u?0u:1u];
    uint twig=start+shootStart14[child];
    float3 a=ringCenter14(parent),b=ringCenter14(parent+4u),c=ringCenter14(parent+8u);
    float3 root=ringCenter14(twig);
    float3 p=closestWood14(a,b,root),q=closestWood14(b,c,root);
    float3 seat=dot(root-p,root-p)<dot(root-q,root-q)?p:q;
    float3 span=root-seat;
    float gap=length(span);
    float3 along=gap>1.e-6?span/max(1.e-6,gap):float3(0,1,0);
    float3 side=safe(cross(along,abs(along.y)>.85?float3(1,0,0):float3(0,1,0)));
    float3 normal=cross(along,side);
    float radius=(child==1u?.00245:.00157)*smoothstep(.00024,.0011,gap);
    uint v=start+JointStart14+6u*(child-1u);
    [unroll]for(uint j=0;j<3;j++){
        float3 n=j==0u?side:side*(-.5)+normal*(j==1u?.8660254:-.8660254);
        float tint=.051+.033*saturate(n.y);
        blade(v+j,seat+n*radius,n,tint);
        blade(v+j+3u,root+n*(radius*.78),n,tint+.014);
    }
}
[numthreads(64,1,1)]
void FitCanopy(uint id:SV_DispatchThreadID){
    uint shoot=id/32u, pocket=id/8u%4u, band=id%8u;
    if(shoot>=1320u)return;
    if((id%32u)<7u)branchCollar14(shoot,id%32u+1u);
    uint node=NearTrees[FirstShoot/1320u]*165u+shoot/8u;
    uint pair=(node*71u+shoot%8u*11u)%3u;
    uint axis=pocket<2u?pocket:2u+2u*pair+(pocket&1u);
    uint v=shoot*SprigStride14+shootStart14[axis];
    uint ring=shoot*SprigStride14+1344u+66u*pocket+1u+8u*band;
    float3 rim=needlePoint14(ring);
    if(length(rim-needlePoint14(ring+4u))<.000015)return;
    float3 a=.5*(needlePoint14(v)+needlePoint14(v+2u));
    float3 b=.5*(needlePoint14(v+8u)+needlePoint14(v+10u));
    float3 t=safe(b-a);
    float3 side=safe(cross(t,float3(.01,1,.05)));
    float3 top=safe(cross(side,t));
    float3 center=.5*(rim+needlePoint14(ring+4u));
    float u=saturate(dot(center-a,t)/max(.001,length(b-a)));
    float3 elbow=.5*(needlePoint14(v+4u)+needlePoint14(v+6u));
    float3 spine=u<.5?lerp(a,elbow,2.*u):lerp(elbow,b,2.*u-1.);
    float2 reach=0, area=0, crown=0;
    float fork=0.,projectedArea=0.;
    float supportRadius=clamp(.17*length(b-a),.011,.036);
    [loop]for(uint q=0u;q<bladeCount14(axis);q++){
        uint slot,group;
        uint i=v+12u+needleBase14(axis,q,slot,group);
        uint face=slot%3u;
        float3 root=.5*(needlePoint14(i+face)+needlePoint14(i+(face+1u)%3u));
        float rz=dot(root-spine,t);
        {
            float3 tip=needlePoint14(i+3u+slot);
            float dz=dot(tip-spine,t);
            float nearest=rz*dz<0?0:min(abs(rz),abs(dz));
            // Clip the actual blade to this longitudinal slab. A needle
            // passing through the slab near its root cannot pay for the
            // projected span of a tip five centimetres farther down the twig.
            float eps=.14*supportRadius;
            float stepZ=dz-rz;
            float end=abs(stepZ)<.00001?1.:saturate(((stepZ>0.?eps:-eps)-rz)/stepZ);
            float3 arm=lerp(root,tip,end)-spine;
            float rise=dot(arm,top);
            float weight=(1.-smoothstep(.12,.79,nearest/supportRadius))*smoothstep(-.024,.005,rise);
            float across=dot(arm,side);
            float2 span=max(0.,float2(-across,across))*weight;
            reach=max(reach,span);
            // Interception is proportional to the horizontal projection.
            // A hanging tip can mark the edge without holding a full slab.
            float3 bladeDir=safe(tip-root);
            float projected=sqrt(saturate(1.-bladeDir.y*bladeDir.y));
            // Use the area of each actual clipped triangular blade
            // projected onto the horizontal collection plane.
            float3 baseLine=needlePoint14(i+face)-needlePoint14(i+(face+1u)%3u);
            projectedArea+=.5*abs(cross(baseLine,arm+spine-root).y)*weight;
            area+=span*(.57+.43*end)*projected;
            crown+=span*clamp(rise,-.009,.022)*projected;
        }
    }
    // Intersect this band with all seven secondary branches of the
    // same shoot. A nearby loaded crotch can support a much wider bank
    // on one side. A twig passing below or above this layer cannot.
    [loop]for(uint other=1u;other<8u;other++){
        if(other==axis)continue;
        uint off=shoot*SprigStride14+shootStart14[other];
        float3 lo=.5*(needlePoint14(off)+needlePoint14(off+2u));
        [unroll]for(uint j=1u;j<=2u;j++){
            float3 hi=.5*(needlePoint14(off+j*4u)+needlePoint14(off+j*4u+2u));
            float3 l=hi-lo;
            float3 arm=lo-spine+l*saturate(dot(spine-lo,l)/max(1.e-7,dot(l,l)));
            float rise=dot(arm,top),x=dot(arm,side);
            float wet=1.-smoothstep(.012,.035,abs(rise));
            wet*=1.-smoothstep(.016,.043,length(arm));
            float2 aid=max(0.,float2(-x,x)+.007)*wet;
            fork=max(fork,wet*length(cross(t,safe(l))));
            area+=2.*aid;
            crown+=2.*aid*clamp(rise,-.009,.022);
            reach=max(reach,aid);
            lo=hi;
        }
    }
    // Crotches bridge a short gap. Isolated downward blades cannot
    // support the previous full-width lip. Preserve the buried wood.
    float stem=axis==0u?.0067:axis==1u?.00255:.00161;
    float2 width=stem+.76*reach+min(.009,.065*area);
    // Primary bark bears the central load even when the exposed
    // needles are too sparse to span the space beside the branch.
    if(axis==0u && shoot%8u<4u && node%3u!=2u){
        float f=(float(shoot%8u)+u)*.25;
        float bark=Trees[node/165u].w*(node%3u==0u?
                lerp(.0045,.00235,f):lerp(.00235,.00068,f));
        stem=max(stem,.71*bark);
        width=max(width,stem+.29*reach);
        area+=.95*bark;
    }
    float2 density=saturate(area/(.023+2.6*stem));
    float2 elevation=crown/max(.0001,area);
    // Require several real blades before bridging the crown. A sparse
    // interval pinches back into the bark instead of leaving a long oval.
    float fill=saturate(.5*(density.x+density.y));
    float bed=smoothstep(.10,.74,fill);
    float packed=.16+.72*sqrt(fill)+.18*bed;
    // Keep the knot, taper the unsupported hanging skirt on both
    // axes. An inclined twig crossing this slice braces only its fork.
    float hang=smoothstep(.57,.93,abs(t.y))*(1.-smoothstep(.15,.80,fork));
    float coverage=projectedArea/max(.00001,2.*supportRadius*(width.x+width.y));
    float bedArea=smoothstep(.014,.105,coverage);
    float wood=(axis==0u && shoot%8u<4u && node%3u!=2u)?1.:0.;
    float strut=max(wood,smoothstep(.13,.74,fork));
    float brace=(1.-hang*(.70-.22*bed))*lerp(.46,1.,max(strut,bedArea));
    width=stem+(width-stem)*brace;
    // Decouple the two sides. A one-sided needle fan may hold a
    // shoulder but cannot support an entire cylindrical sleeve.
    float2 balance=area/max(.0001,area.x+area.y);
    float bilateral=2.*min(balance.x,balance.y);
    float hold=max(strut,bedArea*sqrt(bilateral));
    float exposed=axis>=2u?(1.-.66*strut)*smoothstep(.15,.80,u):0.;
    width=stem+(width-stem)*lerp(float2(.38,.38)+.42*balance,1.,hold)
                         *(1.-.41*exposed);
    packed*=brace*lerp(.56,1.,hold)*(1.-.44*exposed);
    float seating=smoothstep(.04,.31,u)*(1.-smoothstep(.74,.99,u));
    [unroll]for(uint l=0u;l<8u;l++){
        uint key=ring+l;
        float3 p=needlePoint14(key);
        // Re-seat the complete ring on the rendered bark. A mismatch of
        // even a few millimetres leaves a floating sliver under the mantle.
        float3 curve=needlePath(a,2.*elbow-.5*(a+b),b,u);
        p+=spine-curve;
        float3 d=p-spine;
        float x=dot(d,side), y=dot(d,top);
        float limit=x<0?width.x:width.y;
        float contact=x<0?density.x:density.y;
        limit=lerp(stem,limit,.16+.84*smoothstep(.055,.64,contact));
        float ratio=abs(x)/max(.001,limit);
        float fit=rsqrt(1.+ratio*ratio*ratio*ratio);
        float scale=lerp(fit,sqrt(fit),max(strut,bedArea));
        float supported=x<0?elevation.x:elevation.y;
        float seat=clamp(supported*22.,-.17,.25)*seating;
        float lift=lerp(.83,clamp(packed+seat,.17,1.21),smoothstep(.0,.003,y));
        float press=smoothstep(.08,.84,contact);
        float wing=(.30+.70*press)*saturate(abs(x)/max(.002,limit));
        float drift=clamp(supported,-.006,.013)*wing;
        // Settle exposed margins over the outer supported blade, while
        // keeping a lower skirt at the crotch. Do not lift the underside.
        drift-=min(.007,.32*limit)*wing*wing*(1.-.52*press);
        p+=top*drift*seating-side*(x*.24*(1.-press)*scale);
        p+=side*x*(scale-1.)+top*y*(lift-1.);
        float3 n=unpackBladeN14(BladeVerts.Load(key*20u+12));
        n=safe(n+side*(dot(n,side)*(rcp(max(.21,scale))-1.)
               -.45*seating*dot(n,top)*(elevation.y-elevation.x)/max(.012,width.x+width.y))
               +top*dot(n,top)*(rcp(lift)-1.));
        BladeVerts.Store3(key*20u,asuint(p));
        BladeVerts.Store(key*20u+12,packBladeN14(n));
    }
}

// A fourth dispatch owns only the two end bands at each meeting.
// The central cross sections have already been seated on the actual
// wood and needles. Join those profiles only if their wet margins touch.
// Threads at opposite ends of one piece never access the same ring.
float3 sectionN14(uint j){
    return unpackBladeN14(BladeVerts.Load(j*20u+12u));
}
void seatRing14(uint j,float3 p,float3 n,float f){
    BladeVerts.Store3(j*20u,asuint(lerp(needlePoint14(j),p,f)));
    float3 blended=safe(lerp(sectionN14(j),n,f));
    BladeVerts.Store(j*20u+12u,packBladeN14(blended));
}
// FitCanopy integrates the triangular support footprint above. A real
// needle has a convex cross-section. Approximate its projected coverage
// only after fitting the snow, without shifting the tip or attachment
// centroid. One lane owns all three corners, including shared twins.
// Needles rewrites the original ring on every build, so this never accrues.
[numthreads(64,1,1)]
void BladeCoverage14(uint id:SV_DispatchThreadID){
    uint axis=id/32u, shoot=axis/8u, child=axis%8u;
    if(shoot>=1320u)return;
    uint twins=twins14[child], rings=bladeCount14(child)/3u-twins;
    for(uint r=id%32u;r<rings;r+=32u){
        uint v=shoot*SprigStride14+shootStart14[child]+12u+6u*r+3u*min(r,twins);
        float3 a=needlePoint14(v),b=needlePoint14(v+1u),c=needlePoint14(v+2u);
        float3 m=a+((b-a)+(c-a))*(1./3.);
        // Compensate for the area lost by a triangular section.
        // Do not change the mass-support footprint or the end point.
        // The many needles rooted on a common triangular ring share
        // one centroid. Its inradius contracts rapidly in profile. Restore
        // more of the missing footprint for the thinner terminal shoots.
        float radius=max(.0001,length(a-m));
        // A folded needle projects a triangular aperture. Cover an
        // approximately circular section by matching the mean width
        // (circumference / pi) at all azimuths. Keep the centroid and
        // every fitted snow contact fixed.
        float perimeter=length(b-a)+length(c-b)+length(a-c);
        float circular=6.2831853*radius/max(.0001,perimeter)-1.;
        float scale=clamp(circular,0.,.235);
        // A radial blade does not grow normal to its shared stem ring.
        // Match the mean projected width across the individual leaf axes.
        // For each edge, the length transverse to the blade is the length
        // of its projection into the actual needle section. Average those
        // perimeters before scaling the common ring to avoid split roots.
        uint leaves=r<twins?6u:3u;
        float3 edgeSq=float3(dot(b-a,b-a),dot(c-b,c-b),dot(a-c,a-c));
        float3 total=0.;
        [loop]for(uint j=0;j<leaves;j++){
            float3 stem=needlePoint14(v+3u+j)-m;
            float3 axial=float3(dot(stem,b-a),dot(stem,c-b),dot(stem,a-c));
            total+=sqrt(max(0.,edgeSq-axial*axial/max(1e-10,dot(stem,stem))));
        }
        float ring=dot(total,1.)/leaves;
        float correction=perimeter/max(.0001,ring)-1.;
        // Limit the correction at extreme inclinations. Every root remains
        // within one collar radius of its pre-filtered attachment, including tilt.
        scale=clamp(scale+(1.+scale)*correction,0.,.75);
        // Fit a single area-preserving tilt to the shared ring. A leaf
        // seen along the ring plane otherwise collapses to a line in
        // one transverse direction. Projected cross-section area is proportional
        // to abs(dot(axisN,dir)). Follow its regularised logarithmic gradient
        // so near-degenerate sections contribute before well-supported ones.
        // A shared angular bound keeps roots attached even on opposing shoots.
        float3 axisN=normalize(cross(b-a,c-a));
        float3 turn=0.;
        [loop]for(uint q=0;q<leaves;q++){
            float3 dir=safe(needlePoint14(v+3u+q)-m);
            float z=dot(dir,axisN);
            turn+=cross(axisN,dir)*(z/(z*z+.0100));
        }
        turn*=.40/leaves;
        turn*=rsqrt(1.+8.*dot(turn,turn));
        float k=1./(1.+sqrt(saturate(1.-dot(turn,turn))));
        float3 u=cross(turn,a-m),w=cross(turn,b-m);
        a+=u+k*cross(turn,u);b+=w+k*cross(turn,w);
        c=m+((m-a)+(m-b));
        // Shared triangular bases serve three or six needles. Integrate
        // the cuticle and frost once around the collar. Each tip retains
        // its own illumination and frost fraction.
        float3 rootN=0.;
        float rootU=0.;
        [unroll]for(uint sector=0u;sector<3u;++sector){
            uint2 packed=BladeVerts.Load2((v+sector)*20u+12u);
            rootN+=unpackBladeN14(packed.x);
            rootU+=f16tof32(packed.y&65535u);
        }
        rootN=safe(rootN);
        // Preserve transverse derivatives for filtering on the two taper faces.
        float mean=rootU/3.;
        [unroll]for(uint corner=0u;corner<3u;++corner){
            uint address=(v+corner)*20u+12u;
            float3 old=unpackBladeN14(BladeVerts.Load(address));
            uint uv=BladeVerts.Load(address+4u);
            float u=f16tof32(uv&65535u);
            // The three roots are a single stem section. Limit the
            // azimuthal tint gradient across its sub-pixel footprint.
            float tint=lerp(f16tof32(uv>>16),.265,.50);
            uint rootUV=coniferHalf2(float2(lerp(u,mean,.40),tint));
            BladeVerts.Store2(address,uint2(packBladeN14(safe(lerp(old,rootN,.4))),rootUV));
        }
        BladeVerts.Store3(v*20u,asuint(a+scale*(a-m)));
        BladeVerts.Store3((v+1u)*20u,asuint(b+scale*(b-m)));
        BladeVerts.Store3((v+2u)*20u,asuint(c+scale*(c-m)));
    }
}
[numthreads(64,1,1)]
void JoinMantles14(uint id:SV_DispatchThreadID){
    if(id>=825u || !ShowSnow)return;
    uint pad=id/5u, joinNo=id%5u;
    uint i=NearTrees[FirstShoot/1320u]*165u+pad;
    float depth=Storage[i].x;
    if(depth<=.007)return;
    // The main leader has four parts, the lateral boughs two each.
    uint sa=joinNo<3u?joinNo:joinNo+1u;
    uint sb=sa+(sa<3u?1u:2u);
    uint A=(pad*8u+sa)*SprigStride14,B=(pad*8u+sb)*SprigStride14;
    uint L=A+1345u+56u,R=B+1345u;
    float3 shoulderA=needlePoint14(L-16u),shoulderB=needlePoint14(R+16u);
    float wA=length(shoulderA-needlePoint14(L-12u));
    float wB=length(shoulderB-needlePoint14(R+20u));
    if(min(wA,wB)<.001)return;
    float3 anchor=.5*(needlePoint14(A+8u)+needlePoint14(A+10u));
    float3 prev=.5*(needlePoint14(A)+needlePoint14(A+2u));
    float3 next=.5*(needlePoint14(B+8u)+needlePoint14(B+10u));
    float3 t=safe(next-prev);
    float3 lo=needlePoint14(L+8u),hi=needlePoint14(R-1u);
    float gap=max(0.,dot(hi-lo,t));
    float reserve=min(depth,.055)*(.98-.52*abs(t.y))+.14*min(wA,wB);
    bool woodSeat=joinNo<3u && i%3u!=2u;
    if(woodSeat)reserve+=min(.034,.12*length(next-prev));
    float contact=(1.-smoothstep(.36,1.,gap/max(.0001,reserve)))*
                   smoothstep(.007,woodSeat?.016:.026,depth)*(1.-smoothstep(.58,.94,abs(t.y)));
    if(contact<.001)return;
    // Sample both cross sections at a common axial position. No
    // extra vertices, stock, displaced roots or surface below a gap.
    float3 middle=.5*(lo+hi);
    float3 centre=anchor+clamp(dot(middle-anchor,t),-.003,.003)*t;
    float3 avg=0;
    [loop]for(uint q=0u;q<8u;q++){
        uint a=L+q,b=R+q;
        float3 x=needlePoint14(a-16u),y=needlePoint14(b+16u);
        float u=saturate(dot(centre-x,t)/max(.0001,dot(y-x,t)));
        float3 p=lerp(x,y,u);
        float3 normal=safe(lerp(sectionN14(a-16u),sectionN14(b+16u),u));
        normal=safe(normal-.84*t*dot(t,normal));
        avg+=p;
        // Feather the adjacent ring to avoid a trough at every cut.
        float3 xx=needlePoint14(a-8u),yy=needlePoint14(b+8u);
        float fraction=saturate(dot(xx-x,t)/max(.0001,dot(p-x,t)));
        float other=saturate(dot(y-yy,t)/max(.0001,dot(y-p,t)));
        seatRing14(a-8u,lerp(x,p,fraction),normal,.78*contact);
        seatRing14(b+8u,lerp(y,p,other),normal,.78*contact);
        seatRing14(a,p,normal,contact);
        seatRing14(b,p,normal,contact);
    }
    // Both original fans now lie within the contact cross-section.
    BladeVerts.Store3((L+8u)*20u,asuint(lerp(lo,avg*.125,contact)));
    BladeVerts.Store3((R-1u)*20u,asuint(lerp(hi,avg*.125,contact)));
}
