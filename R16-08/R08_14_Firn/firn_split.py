from firn_adhesion import scan
import firn_adhesion as f
from firn_projection import *
import json
def modify(s):
    start=s.index('            // An unburied, inclined lip')
    end=s.index('            if(abs(bh-bed)<.008){',start)
    block="""            // The downslope footprint reaches a second cell only when
            // there is a reciprocal, wet, monotonic path across the sill.
            // Evaluate exactly the same interval from either endpoint.
            float edgeSlip=0.,adhered=.00245;
            if(abs(bh-bed)>.0001 && max(d,z)>.00245){
                float pitch=min(pitchOf(k),pitchOf(b));
                float tilt=abs(bh-bed)/((r+1.)*pitch);
                float high=bh>bed?z:d;
                float gate=smoothstep(.22,.62,tilt)*(1.-smoothstep(1.25,2.1,tilt));
                if(r>0){
                    float reach=max(abs(bh-sill),abs(bed-sill))/pitch;
                    gate*=smoothstep(0.,.3,min(max(bh,bed)-sill,sill-min(bh,bed))/pitch)*(1.-smoothstep(1.25,2.1,reach));
                }
                if(gate>0.){
                    uint donor=bh>bed?b:k;
                    uint4 linked=adjacent(donor);
                    float dx=max(bh,bed)-min(anchor(linked.x).y,anchor(linked.y).y);
                    float dz=max(bh,bed)-min(anchor(linked.z).y,anchor(linked.w).y);
                    gate*=smoothstep(2.1,4.,min(dx,dz)/pitch);
                }
                gate*=smoothstep(.0012,.003,min(d,z))*(1.-smoothstep(.8,1.55,min(d,z)/pitch));
                float radiusWeight=r==0?1.-Trial.x:Trial.x;
                adhered=lerp(.00245,Trial.z,gate*min(1.,radiusWeight*4.));
                float head=bh-bed+z-d;
                float fall=max(0.,sign(bh-bed)*head/(r+1.)-Trial.y*pitch);
                float slide=radiusWeight*gate*min(Trial.w*fall,.115*max(0.,high-adhered));
                edgeSlip=sign(bh-bed)*slide;
            }
"""
    s=s[:start]+block+s[end:]
    s=s.replace('}else delta+=edgeSlip;','}')
    s=s.replace('                    delta+=clamp(together+bendFlux+edgeSlip,-.115*max(0.,d-adhered),.115*max(0.,z-adhered));\n                }','                    delta+=clamp(together+bendFlux+edgeSlip,-.115*max(0.,d-adhered),.115*max(0.,z-adhered));\n                }else delta+=edgeSlip;')
    return 'cbuffer TrialCost:register(b13){float4 Trial;}\n'+s
def main():
    f.modify=modify
    views=('outside','drip','edge')
    states=[(0.,.48,.00245,.085)]+[(r,.29,.00135,.1) for r in (0.,.18,.40,.65,.85,1.)]
    result=scan((views,states,envelope))
    (B/'slope-split.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':main()
