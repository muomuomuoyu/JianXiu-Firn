"""Readable, movable probes over captured geometry. No resampling of review photographs."""
import json
from pathlib import Path
D=Path(__file__).parent
B=D/'bench'
def get(k):
    return json.loads((B/(k+'.json')).read_text())
data=[]
roofs=get('roof-initial')
for key,label,base,roi in [('outside','翘角外侧',655,(553,233,272,236)),('drip','滴水',519,(412,176,278,236)),('edge','翘角正面',703,(604,228,270,240))]:
    a=roofs[key]
    b=get('roof-replay')[key]
    assert b['peak']<a['peak'] and b['rms']<a['rms']
    shot='quick/jx-'+('zlook' if key=='outside' else 'liveprobe')+'-edge-deep-'+key
    photo=get('wood-contact')[shot][1]['profile']
    assert len(photo)==len(b['profile'])
    data.append(dict(name=label,img=shot+'.png',box=roi,x=base,
                     old=a['profile'],new=b['profile'],ref=photo,unit='px',
                     summary='最大轮廓转角 %.2f° → %.2f°　均方根 %.2f° → %.2f°'%(a['peak'],b['peak'],a['rms'],b['rms'])))
a=get('flight-initial')
b=get('flight-replay')
for key,label in [('deep','深雪'),('squall','暴雪'),('easing','风减弱'),('settled','停雪')]:
    first=a[key];last=b[key]
    data.append(dict(name=label+'坡脚',x=0,old=first['new']['profileMm'],new=last['new']['profileMm'],ref=last['old']['profileMm'],unit='mm',
        summary='相邻列最大高差 %.2f → %.2f mm　最大相对雪量误差 %.2g'%(first['new']['peakCrossMm'],last['new']['peakCrossMm'],last['maxColumnRelative'])))
page="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>积雪剖面与实拍标定</title>
<style>
*{box-sizing:border-box}body{background:#101618;color:#e3e8e7;font:16px/1.7 "Microsoft Yahei",system-ui;margin:0}main{width:min(1200px,93%);margin:4vh auto}a{color:#8cdad9}small,p{color:#b4c5c6}h1{font-size:clamp(23px,3vw,34px);line-height:1.26}nav{display:flex;flex-wrap:wrap;gap:8px}button{background:#1d2b31;color:#c0d0d5;border:1px solid #3b555e;border-radius:4px;padding:.52em 1em;font:inherit;cursor:pointer}button.on{color:#10363a;background:#95dfdd}article{display:flex;gap:18px;align-items:center;margin:15px 0;flex-wrap:wrap}figure{margin:0;width:min(100%,328px)}section{flex:1;min-width:min(100%,510px)}svg{display:block;width:100%;background:#172328}span{margin-right:1em}footer{font-variant-numeric:tabular-nums}input{width:100%;accent-color:#69d9d4}figcaption{font-size:14px;color:#b8c5cb}h2{font-size:18px;margin:1.5em 0 .45em}
</style><main><small>剑修　 /　藏经阁　 /　Firn　　 <a href="局部实拍与针叶往返.html">实拍对照</a>　　 <a href="针叶投影检查.html">针叶投影</a></small>
<h1>积雪轮廓与坡脚剖面</h1><p>曲线来自独显计算后的几何数据。屋面用 Unity 本次局部实拍核对投影位置。曲线不包含材质、阴影和时间抗锯齿。</p>
<nav></nav><h2></h2><article><figure><svg id="image"></svg><figcaption>本版 Unity 实拍，细线标出当前列</figcaption></figure>
<section><div><span style="color:#f5ae74">调整前</span><span style="color:#62ede1">调整后</span><span id="ref" style="color:#c3bede"></span></div>
<svg id="plot" viewBox="0 0 760 366"></svg><input aria-label="移动剖面读数" type="range" min="0"><footer></footer></section></article>
<p id="note"></p>
<script>
const data=DATA,$=s=>document.querySelector(s),range=$('input');
let d;
function pick(i){
 d=data[i];document.querySelectorAll('button').forEach((b,j)=>b.className=i===j?'on':'');
 $('figure').hidden=!d.img;$('#ref').textContent=d.img?'本版实拍取样':'拟合前';
 $('h2').textContent=d.summary;range.max=d.new.length-1;
 range.value=d.img?d.new.reduce((j,v,i)=>Math.abs(v-d.old[i])>Math.abs(d.new[j]-d.old[j])?i:j,0):16;
 $('#note').textContent=d.img?'横轴是原图像素列，纵轴是轮廓距图像顶端的像素数。纵向已放大。投影包含真实木构遮挡。':'横轴沿进深取样，每格 1 厘米。纵轴是中间 1,201 列的平均表高。前后曲线接近，横向最大高差单独列在上方，覆盖整段坡脚，包括遮在庭院网格下的区域。';
 plot()
}
function plot(){
 const a=[...d.old,...d.new,...d.ref],i=+range.value,n=d.new.length;
 const lo=Math.min(...a),hi=Math.max(...a),x=j=>66+j*662/(n-1),y=t=>d.img?24+294*(t-lo)/(hi-lo):318-294*(t-lo)/(hi-lo);
 let s='';
 for(let k=0;k<=4;k++){
   let t=lo+(hi-lo)*k/4,j=Math.round(k*(n-1)/4);
   s+='<path stroke="#33444b" d="M66 '+y(t)+'H730"/><g fill="#b9c9d0" font-size="15"><text x="8" y="'+(y(t)+5)+'">'+t.toFixed(1)+'</text><text x="'+x(j)+'" y="350" text-anchor="middle">'+(j+d.x)+'</text></g>';
 }
 for(let [series,c] of [[d.ref,'#c3bede'],[d.old,'#f5ae74'],[d.new,'#62ede1']]){
   const pts=series.map((v,j)=>x(j)+','+y(v)).join(' ');
   s+='<polyline points="'+pts+'" fill="none" stroke="'+c+'" stroke-width="2.4"/><circle fill="'+c+'" cx="'+x(i)+'" cy="'+y(series[i])+'" r="4.3"/>';
 }
 $('#plot').innerHTML=s+'<path stroke="#e8fafa" opacity=".58" d="M'+x(i)+' 12V329"/>';
 $('footer').textContent=(d.img?'像素列 ':'进深 ')+(i+d.x)+(d.img?'':' cm')+'　'+d.old[i].toFixed(3)+' → '+d.new[i].toFixed(3)+' '+d.unit+'　差值 '+(d.new[i]-d.old[i]).toFixed(3)+' '+d.unit;
 if(d.img){
   $('#image').setAttribute('viewBox',d.box.join(' '));
   $('#image').innerHTML='<image href="'+d.img+'" width="2560" height="1105"/><path d="M'+(i+d.x+.5)+' 0V1105" stroke="#92ffec" stroke-width=".8" opacity=".72"/>';
 }
}
range.oninput=plot;
data.forEach((v,i)=>{const b=document.createElement('button');b.textContent=v.name;b.onclick=()=>pick(i);$('nav').append(b)});pick(0)
</script></main></html>"""
(D/'积雪轮廓与坡脚剖面.html').write_text(page.replace('DATA',json.dumps(data,ensure_ascii=False)),'utf-8')
print('profiles',len(data))
