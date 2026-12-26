from contour_edge import D,json,measure
report={}
for f in sorted((D/'quick').glob('jx-chord*-edge-deep-*.png')):
    key='quick/'+f.stem
    report[key]=measure(key)
(D/'bench/chords.json').write_text(json.dumps(report,indent=2))
