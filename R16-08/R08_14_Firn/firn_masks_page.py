"""Publish the unretouched triangle occupancy bitsets. No scene colour or background."""
import base64,zlib,struct,json
from pathlib import Path
D=Path(__file__).parent
B=D/'bench'
def chunk(tag,s):
    return struct.pack('>I',len(s))+tag+s+struct.pack('>I',zlib.crc32(tag+s))
data={}
for group in ['axial','updated']:
    frames=[]
    for i in [0,4,8,12]:
        buf=(B/'temp'/(group+str(i)+'.bits')).read_bytes()
        assert len(buf)==768*384//8
        frames.append(base64.b64encode(buf).decode())
        if group=='updated' and i==0:
            reverse=bytes(int(bin(j+256)[:2:-1],2) for j in range(256))
            scan=b''.join(b'\0'+buf[y:y+96].translate(reverse) for y in range(0,len(buf),96))
            png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>2I5B',768,384,1,3,0,0,0))+chunk(b'PLTE',bytes((218,226,229,29,60,55)))+chunk(b'IDAT',zlib.compress(scan))+chunk(b'IEND',b'')
            (B/'blade-mask.png').write_bytes(png)
    data[group]=frames
doc="""<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>云杉针叶 · 投影覆盖</title><style>body{margin:0 auto;padding:24px;max-width:970px;background:#121e25;color:#eff8f5;font:16px/1.65 "Microsoft Yahei",sans-serif}h1{font-size:clamp(23px,4vw,36px);margin:.35em 0}a,small,output{color:#8edfc8}p{color:#ccd7dd}canvas{display:block;width:min(768px,100%);height:auto;margin:20px auto;background:#dae2e5;image-rendering:pixelated}section{display:flex;gap:12px;flex-wrap:wrap;align-items:center}button{font:inherit;padding:.35em 1em;color:#d9e3ea;background:#18272e;border:1px solid #52646e;border-radius:4px;cursor:pointer}button[aria-pressed=true]{color:#102d2c;background:#99e5d1}input{accent-color:#99e5d1;flex:1;min-width:120px}footer{font-size:14px;color:#cad3d9}</style>
<main><small>剑修　 /　Firn　　 <a href="积雪轮廓与坡脚剖面.html">建筑剖面</a>　　 <a href="局部实拍与针叶往返.html">Unity 历史实拍</a></small>
<h1>近景云杉的针叶投影</h1>
<p>DX11 几何诊断。这里显示当前藏经阁场景中一棵云杉的针叶三角形，按原生 2560 × 1105 机位截取 768 × 384 区域。深色表示像素中心被至少一片针叶覆盖。没有加入木枝、挂雪、光照或时间抗锯齿。</p>
<section><button onclick="show(0)">调整前</button><button onclick="show(1)">调整后</button><button onclick="show(2)">差异</button><output id="count"></output></section>
<canvas aria-label="近景云杉针叶的二值覆盖图" width=768 height=384></canvas>
<section>镜头位置 <input aria-label="镜头位置" type=range min=0 max=3 step=1 value=0 oninput="show(mode)"><span></span></section>
<footer>差异视图中青色表示新增覆盖，橙色表示失去覆盖。横移按每帧约 0.71 像素采样，拖动可选取四个位置。完整测量使用 13 个位置。图中只比较栅格覆盖，动态闪烁仍需 Unity 往返实拍判断。</footer></main>
<script>const d=DATA,canvas=document.querySelector('canvas'),ctx=canvas.getContext('2d'),img=ctx.createImageData(768,384),b=document.querySelectorAll('button')
let mode=1
function show(m){mode=m;const k=+document.querySelector('input').value;const a=atob(d.axial[k]),c=atob(d.updated[k]);let plus=0,minus=0,n=0;
for(let i=0;i<768*384;i++){const p=(a.charCodeAt(i>>3)>>(i&7))&1,q=(c.charCodeAt(i>>3)>>(i&7))&1;plus+=q>p;minus+=p>q;n+=m?q:p;const rgb=m==2&&p!=q?(q?[0,165,146]:[242,114,52]):(m?q:p)?[29,60,55]:[218,226,229];img.data.set([...rgb,255],4*i)}
ctx.putImageData(img,0,0);b.forEach((v,i)=>v.setAttribute('aria-pressed',i==m));document.querySelector('output').textContent=m==2?'新增 '+plus+'　减少 '+minus+' 像素':'覆盖 '+(n/768/384*100).toFixed(2)+'%';document.querySelector('span').textContent='第 '+(4*k)+' 帧'}
show(1)</script></html>"""
(D/'针叶投影检查.html').write_text(doc.replace('DATA',json.dumps(data)),encoding='utf8')
print('4 poses 2 masks',len(data))
