"""Photometric high-contrast pinholes completely enclosed by a lit snow neighbourhood.
The comparison uses actual RGB frame data. No changes to captures."""
from jx_pixels import D,np,json,read
from scipy.ndimage import maximum_filter,median_filter,label,minimum_filter
import sys
def count(key,view):
    roi={'outside':(570,781,315,461),'drip':(285,623,245,449),'edge':(490,788,288,493),'inside':(440,844,235,545)}
    x,X,y,Y=roi[view]
    a=read(key)[y:Y,x:X].astype(float)
    ring=median_filter(a,7)
    loss=ring-a
    # Stay away from both the natural silhouette and the dark timber.
    inside=minimum_filter(ring,7)>140
    peaks=inside & (loss>22)
    spots=label(peaks)[1]
    return dict(count=spots,pixels=int(peaks.sum()),deepest=round(float(loss[inside].max()),2))
def main():
    report={}
    for i in range(-1,12):
        row=[]
        for v in ['drip','outside','edge']:
            prefix=('zlook' if v=='outside' else 'liveprobe')
            a=f'../R08_14_Contour/quick/jx-{prefix}-edge-deep-{v}' if i<0 else (f'quick/jx-chord{i:02d}-edge-deep-{v}' if 'test' in sys.argv else f'quick/jx-{prefix}-edge-deep-{v}')
            if not (D/(a+'.png')).exists():continue
            val=count(a,v)
            row.extend([val['pixels'],val['deepest']])
            report[a]=val
        if row:print(i,row)
        if 'test' not in sys.argv and i>=0:break
    (D/'bench'/('pinholes-trial.json' if 'test' in sys.argv else 'pinholes.json')).write_text(json.dumps(report,indent=2))
if __name__=='__main__':main()