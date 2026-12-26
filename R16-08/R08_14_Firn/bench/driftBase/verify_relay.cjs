const path=require('node:path'),{pathToFileURL}=require('node:url');
const {chromium}=require(process.argv[2]);
(async()=>{
 const browser=await chromium.launch({channel:'chrome',headless:true});
 try {
  const page=await browser.newPage({viewport:{width:1366,height:840}}),errors=[];
  page.on('pageerror',e=>errors.push(String(e)));
  await page.goto(pathToFileURL(path.resolve(__dirname,'针叶投影检查.html')).href);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   console.log(width,'pan',await page.evaluate(()=>{
    let checked=0;
    for(const b of document.querySelectorAll('button')){
      b.click();
      const knob=document.querySelector('input');
      for(const k of [0,1,2,3]){
        knob.value=k;knob.dispatchEvent(new Event('input'));
        if(!document.querySelector('output').textContent||document.documentElement.scrollWidth>innerWidth)throw Error('pan layout');
        if(b.getAttribute('aria-pressed')!='true')throw Error('pan toggle');
        checked++;
      }
    }
    return checked;
   }));
  }
  await page.goto(pathToFileURL(path.resolve(__dirname,'积雪轮廓与坡脚剖面.html')).href);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   console.log(width,'profiles',await page.evaluate(async ()=>{
    const buttons=document.querySelectorAll('button');
    if(buttons.length!==7)throw Error('profile count');
    for(const b of buttons){
     b.click();
     const slider=document.querySelector('input');
     for(const v of [0,+slider.max]){
      slider.value=v;slider.dispatchEvent(new Event('input'));
      if(document.querySelectorAll('#plot polyline').length!==3||/NaN|undefined/.test(document.querySelector('footer').innerText))throw Error('profile probe');
     }
     if(document.documentElement.scrollWidth>innerWidth)throw Error('profile overflow');
     if(!document.querySelector('figure').hidden){
      const im=new Image();im.src=document.querySelector('svg image').getAttribute('href');await im.decode();
      if(im.naturalWidth!==2560||im.naturalHeight!==1105)throw Error('image shape');
     }
    }
    return buttons.length;
   }));
  }
  await page.goto(pathToFileURL(path.resolve(__dirname,'整栋固定库存.html')).href);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   console.log(width,await page.evaluate(async full=>{
    if(document.documentElement.scrollWidth>innerWidth)throw Error('overflow');
    if(!full)return 'responsive';
    const links=new Set();
    for(const phase of document.querySelectorAll('#weather button')){
     phase.click();
     for(const camera of document.querySelectorAll('#view button')){
      camera.click();
      const f=document.querySelector('#shot');await f.decode();
      if(!f.src.includes('/quick/')||f.src!==document.querySelector('#raw').href||f.naturalWidth!==2560||f.naturalHeight!==1105)throw Error(f.src);
      links.add(f.src);
      const old=document.querySelector('#old');
      if(!old.hidden){
       old.click();await f.decode();
       if(!f.src.includes('/bench/crestBase/')||f.naturalWidth!==2560||f.naturalHeight!==1105)throw Error('control frame '+f.src);
       old.click();await f.decode();
       if(!links.has(f.src))throw Error('not restored');
      }
     }
    }
    document.querySelector('#native').click();
    if(links.size!==27||document.querySelector('#shot').offsetWidth!==2560)throw Error('replay check');
    document.querySelector('#native').click();
    for(const a of document.querySelectorAll('#extra a')){
      const img=new Image(); img.src=a.href; await img.decode();
      if(img.naturalWidth!==2560||img.naturalHeight!==1105)throw Error(img.src);
      links.add(img.src);
    }
    if(links.size!==27)throw Error('Missing additional captures');
    return links.size;
   },width>800))
  }
  await page.goto(pathToFileURL(path.resolve(__dirname,'整栋雪面回放.html')).href);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   console.log(width,await page.evaluate(async full=>{
    if(document.documentElement.scrollWidth>innerWidth)throw Error('overflow');
    if(!full)return 'responsive';
    const links=new Set();
    for(const phase of document.querySelectorAll('#weather button')){
     phase.click();
     if(document.querySelectorAll('#levels span').length!==4||!document.querySelector('#balance').textContent.includes('25,542'))throw Error('missing floors');
     if(document.querySelectorAll('#detail tbody tr').length!==8)throw Error('family rows');
     if(/undefined|NaN/.test(document.querySelector('#levels').textContent))throw Error('invalid floors');
     for(const camera of document.querySelectorAll('#view button')){
      camera.click();
      const f=document.querySelector('#shot');await f.decode();
      if(!f.src.includes('/firCrest/')||f.src!==document.querySelector('#raw').href||f.naturalWidth!==2560||f.naturalHeight!==1105)throw Error(f.src);
      links.add(f.src);
      const old=document.querySelector('#old');
      if(!old.hidden){
       old.click();await f.decode();
       if(document.querySelectorAll('#levels span').length!==4||!document.querySelector('#balance').textContent.includes('5,988'))throw Error('stale ledger');
       if(!f.src.includes('/firSplice/')||f.naturalWidth!==2560||f.naturalHeight!==1105)throw Error('control frame '+f.src);
       old.click();await f.decode();
       if(!links.has(f.src))throw Error('not restored');
      }
     }
    }
    document.querySelector('#native').click();
    if(links.size!==80||document.querySelector('#shot').offsetWidth!==2560)throw Error('replay check');
    document.querySelector('#native').click();
    for(const a of document.querySelectorAll('#extra a')){
      const img=new Image(); img.src=a.href; await img.decode();
      if(img.naturalWidth!==2560||img.naturalHeight!==1105)throw Error(img.src);
      links.add(img.src);
    }
    if(links.size!==84)throw Error('Missing additional captures');
    return links.size;
   },width>800))
  }
  if(require('node:fs').existsSync(path.resolve(__dirname,'藏经阁实拍对照.html'))){
  await page.goto(pathToFileURL(path.resolve(__dirname,'藏经阁实拍对照.html')).href);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   const result=await page.evaluate(async full=>{
    if(document.documentElement.scrollWidth>innerWidth)throw Error('overflow');
    if(!full){document.querySelector('#now').click();if(!document.querySelector('#line').hidden)throw Error('slider');return 'responsive'}
    const links=new Set();
    for(const phase of document.querySelectorAll('#weather button')){
     phase.click();
     for(const angle of document.querySelectorAll('#view button:enabled')){
      angle.click();
      for(const [k,v] of [['old','rawOld'],['new','rawNew']]){
       const f=document.getElementById(k);await f.decode();
       if(f.src!==document.getElementById(v).href||f.naturalWidth!==2560||f.naturalHeight!==1105)throw Error(f.src);
       links.add(f.src);
      }
     }
    }
    if(links.size!==168)throw Error('link count '+links.size);
    return links.size;
   },width>800);console.log(width,result)
  }
  }
  await page.goto(pathToFileURL(path.resolve(__dirname,'局部实拍与针叶往返.html')).href);
  await page.waitForFunction(()=>document.body.dataset.ready);
  for(const [width,height] of [[1366,840],[412,844]]){
   await page.setViewportSize({width,height});
   const pairs=await page.evaluate(async full=>{
    if(document.documentElement.scrollWidth>innerWidth)throw Error('overflow');
    if(!full)return 'responsive';
    for(const key of ['rail','tips','corner','roof','liveRail','liveRoof']){
      await focusView(key);
      if(document.querySelector('select').value!==presets[key]||document.querySelector('#msg').textContent)throw Error('preset '+key);
    }
    let located=0;for(let i=0;i<entries.length;i++){
     document.querySelector('select').selectedIndex=i;
     await draw();
     if(!document.querySelector('#point').hidden){
      showPoint=true;await draw();if(!document.querySelector('#info').textContent.includes('投影轮廓'))throw Error('wrong point');
      showPoint=false;await draw();located++;
     }
     const expected=entries[i][1]?.startsWith('run/')?'/firSplice/':'/bench/crestBase/';
     if(entries[i][1]?.startsWith('run/')&&!document.querySelectorAll('figure a')[1].href.includes('/firCrest/'))throw Error('wrong live image');
     if(!document.querySelectorAll('figure a')[0].href.includes(expected))throw Error('bad link '+expected);
    }
    document.querySelector('select').selectedIndex=0;
    for(let i=0;i<12;i++){
      document.querySelector('#frame').value=i;await draw();
      if(document.querySelector('#msg').textContent)throw Error('missing frame');
    }
    if(located!==10||entries.length!==37)throw Error('missing mesh points');return {views:entries.length,frames:12,located};
   },width>800);console.log(width,pairs)
  }
  if(errors.length)throw Error(errors.join(' '));
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exitCode=1});