from fir_common import *
out={}
for mode in ('arc4Short','arc4Base','arc4Long','arc4Strong','arc4Ring'):
    c=compare(mode)
    seq=[read(f'bench/motion/{mode}-{i}')[440:726,1286:1764] for i in range(0,12,2)]
    detail=float(np.mean([np.mean(np.abs(np.diff(a,axis=1))) for a in seq]))
    print('candidate',mode,*(round(c['tips'][k][1],4) for k in ('motion','return')),round(detail,4))
    out[mode]=dict(sections=c,detail=detail)
(D/'bench/needle-choices.json').write_text(json.dumps(out,indent=2))