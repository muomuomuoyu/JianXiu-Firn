"""Native pose comparisons. Rectangles enclose successive rail/tread contacts;
the independent wide mask includes the entire slope, including lit stone."""
from firn_paired import D,crop,curve,np,json
from firn_pixels import rail
from contour_edge import SAMPLES
import sys
def study(live=False):
    roots=[D/'firCoupled',D/'firSplice'] if live else [D/'bench/passBase',D/'quick']
    report={}
    for phase in ('first','steady','deep','settled'):
        key=phase+'-steps'
        data=[]
        for r in roots:
            g=crop(r,('' if live else 'jx-apron-steps-')+key)
            a=rail(r,phase,live)
            a['pockets']=[int((g[y-27:y+27,x-30:x+30]<150).sum()) for x,y in [(2150,290),(2214,356),(2280,436),(2350,520)]]
            # Keep the stone lion and the wall beyond the stair out of
            # this narrow relief measurement. Both slots share the mask.
            y=np.arange(254,548)
            x=np.rint(.882*y+1897).astype(int)[:,None]+np.arange(-16,17)
            strip=g[y[:,None],x]
            a['seamBelow125']=int((strip<125).sum())
            a['seamBelow150']=int((strip<150).sum())
            a['endBelow125']=int((g[65:91,1944:1968]<125).sum())
            a['endBelow150']=int((g[65:91,1944:1968]<150).sum())
            data.append(a)
        report[key]=data
        print(key,[(x['below150'],x['seamBelow125'],x['seamBelow150'],x['endBelow125'],x['endBelow150']) for x in data])
        if phase in ('first','deep'):
            for view,rect in SAMPLES.items():
                if live and view not in ('edge','drip'):continue
                data=[curve(root,phase,view,rect,live) for root in roots]
                report[phase+'-'+view]=data
                print(phase,view,data)
    (D/'bench'/('splice-live-image.json' if live else 'splice-local-image.json')).write_text(json.dumps(report,indent=2))
if __name__=='__main__':study('--live' in sys.argv)
