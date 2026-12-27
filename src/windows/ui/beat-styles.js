'use strict';
window.BeatStyles=(()=>{
 const names=['Studio','Fine cut','Capsules','Signal dots','Candlewick','Mountain','Terraces','Split levels','Circuit','Diamonds',
  'Night skyline','Contour','Flare','Wireframe','Steps','Rain','Taper','Hollow','Twin rails','Vinyl',
  'Solar storm','Double helix','Warp drive','Plasma tide','Supernova'];
 // Low to high frequency. Keep the original Spectrum mapping theme-aware.
 const colours=[
  ['Spectrum','#ff5736','#f8dd4c','#46c9ff'],
  ['Ice','#5255ff','#278aff','#14ecff','#50ffab','#ff80ec','#be98ff','#edfcff'],
  ['Ultraviolet','#742cff','#af54ff','#ff48c2','#ff9556','#ffed74','#55fadc','#87acff'],
  ['Bubblegum','#f42776','#ff6cbf','#ffad78','#fff489','#37f7d4','#589dff','#be88ff'],
  ['Ember','#ee173e','#ff582a','#ffb120','#ffed77','#fb4f9b','#895bff','#54edff'],
  ['Honey','#ff7925','#ffbd22','#faff6e','#66ef95','#22ccee','#9781ff','#ff8e95'],
  ['Acid','#52e226','#c0ff1b','#fff838','#ff693d','#fc39cd','#916bff','#29ffeb'],
  ['Sea glass','#008bb5','#0de3cb','#8dfa7b','#ffe878','#ff8772','#ec7ed6','#99bcff'],
  ['Twilight','#4149fc','#8571ff','#ec5dff','#ff6555','#ffca55','#65ffe5','#e5edff'],
  ['Silver','#7a90bc','#d8e8ff','#4be8f9','#aa6eff','#ff75a2','#ffdb8a','#ffffff']
 ];
 // Give bass-heavy mixes more separation without changing colours as the view scrolls.
 const stops=[0,.11,.17,.24,.32,.48,1];
 const key='firstdraft-beat-looks-v2',acid=colours.findIndex(([name])=>name==='Acid');
 const select=$('beatLook'),motion=$('beatMotion'),swatches=$('beatColours'),follow=$('followPlayback');
 let prefs={};
 try{
  const current=localStorage.getItem(key);
  if(current)prefs=JSON.parse(current)||{};
  else{
   // Start with a still Acid display, keeping custom colours for other presets.
   const old=JSON.parse(localStorage.getItem('firstdraft-beat-looks-v1'));
   if(Array.isArray(old?.picks))prefs.picks=old.picks.map((c,i)=>i&&c?c:acid);
  }
 }catch{}
 let look=Number.isInteger(prefs.look)&&names[prefs.look]?prefs.look:0;
 const picks=names.map((_,i)=>Number.isInteger(prefs.picks?.[i])&&colours[prefs.picks[i]]?prefs.picks[i]:acid);
 let paused=prefs.paused??matchMedia('(prefers-reduced-motion: reduce)').matches;
 const cache=new WeakMap(),palettes=[];
 let active=null,frame=0,last=0,previewing=false;
 follow.checked=prefs.follow!==false;
 function save(){
  try{localStorage.setItem(key,JSON.stringify({look,picks,paused,follow:follow.checked}));}catch{}
 }
 follow.addEventListener('change',()=>{$('settingsFollow').checked=follow.checked;save();});
 function setFollow(value){
  follow.checked=value;
  follow.dispatchEvent(new Event('change'));
 }
 function stopMotion(){
  if(frame)cancelAnimationFrame(frame);
  frame=0;active=null;
 }
 function preview(){
  if(!previewing||document.hidden)return;
  if($('beatPreview').hidden){
   // Restore the clean base frame when an animated look is paused.
   if(paused&&look>=20)cache.delete($('beatWave'));
   scheduleTimeline();return;
  }
  const canvas=$('beatPreview'),full=beatOverview?.projectId===project?.id?beatOverview:null;
  if(full?.beat?.length||project?.peaks?.length){
   drawWave(canvas,full?.beat??project.peaks,0,1,'beat',full?.beatSpectrum??project.spectrum,full?.beatRms);
  }else{
   // Settings is also available before importing a beat.
   const demo=Array.from({length:512},(_,i)=>.18+.77*Math.abs(Math.sin(i*.037)*Math.cos(i*.23)));
   const bands=demo.flatMap((v,i)=>[200,Math.round(v*235),Math.round(64+62*Math.sin(i*.09))]);
   drawWave(canvas,demo,0,1,'beat',btoa(String.fromCharCode(...bands)),demo.map(v=>v*.6));
  }
 }
 function update(persist=true){
  select.value=String(look);
  motion.textContent=look<20?'Animate':paused?'Play FX':'Pause FX';
  motion.title=look<20?'Jump to animated waveforms':paused?'Resume waveform motion':'Pause waveform motion';
  $('beatColourName').textContent=colours[picks[look]][0];
  $('settingsFollow').checked=follow.checked;
  [...swatches.children].forEach((b,i)=>b.setAttribute('aria-pressed',String(i===picks[look])));
  if(persist)save();
  stopMotion();preview();
 }
 function setupControls(){
  for(const [label,start,end] of [['Still',0,20],['Animated',20,25]]){
   const group=el('optgroup');group.label=label;
   for(let i=start;i<end;i++)group.append(option(String(i),String(i+1).padStart(2,'0')+' \u00b7 '+names[i]));
   select.append(group);
  }
  colours.forEach(([name,...shades],i)=>{
   const button=el('button');button.title=name;button.setAttribute('aria-label',name);
   button.style.setProperty('--swatch','linear-gradient(125deg,'+shades.join(',')+')');
   button.onclick=()=>{picks[look]=i;update();};swatches.append(button);
  });
  $('beatPrev').onclick=()=>{look=(look+names.length-1)%names.length;update();};
  $('beatNext').onclick=()=>{look=(look+1)%names.length;update();};
  select.onchange=()=>{look=Number(select.value);update();};
  motion.onclick=()=>{
   if(look<20){look=20;paused=false;}else paused=!paused;
   update();
  };
  $('settingsFollow').onchange=e=>setFollow(e.target.checked);
  $('resetBeatLook').onclick=()=>{
   look=0;picks.fill(acid);paused=matchMedia('(prefers-reduced-motion: reduce)').matches;
   setFollow(true);update();
  };
 }
 function settingsPage(open){
  if(open===previewing)return;
  stopMotion();previewing=open;
  if(open){
   if(!select.options.length)setupControls();
   update(false);
  }else{
   const canvas=$('beatPreview');
   if(canvas.hidden&&look>=20)cache.delete($('beatWave'));
   cache.delete(canvas);canvas.width=0;
   scheduleTimeline();
  }
 }
 $('settingsDialog').addEventListener('close',()=>settingsPage(false));

 // Keep peak and energy geometry fixed in song time. Only the decorative layer moves.
 function render(canvas,peaks,from,to,spectrum,rms,options){
  const overview=canvas.id==='overview',id=overview?1:look;
  const {width:w,height:h}=canvas.getBoundingClientRect();
  if(!w||!h)return;
  const ratio=Math.min(3,options.ratio||1),colour=picks[look];
  const signature=[w,h,ratio,from,to,id,colour,options.style,options.colors.beat,options.spectrumPalette?.join()].join('|');
  let layer=cache.get(canvas);
  if(!layer||layer.signature!==signature||layer.peaks!==peaks||layer.rms!==rms||layer.spectrum!==spectrum){
   const animated=id>=20;
   const base=animated?document.createElement('canvas'):canvas;
   canvas.width=Math.min(12000,Math.ceil(w*ratio));canvas.height=Math.ceil(h*ratio);
   if(animated){base.width=canvas.width;base.height=canvas.height;}
   const ctx=base.getContext('2d');ctx.scale(base.width/w,base.height/h);
   const kind=id===0?(options.style==='bars'?25:options.style==='outline'?26:0):id;
   const spacing=[1,1,2.6,4,4,1,1,2,5,7,5,1,3,4,5,3,5,1,2,3,2,2,2,2,2,2.15,1][kind];
   const count=Math.ceil(w/spacing),step=w/count,m=h*.5;
   const peak=WaveformView.envelope(peaks,from,to,count);
   const energy=rms?.length?WaveformView.energyEnvelope(rms,from,to,count):peak;
   const bands=WaveformView.colourEnvelope(spectrum,from,to,count);
   const palette=colour?(palettes[colour]??=colours[colour].slice(1).map(value=>
    [1,3,5].map(i=>parseInt(value.slice(i,i+2),16)))):options.spectrumPalette;
   const bins=[];
   for(let i=0;i<count;i++){
    const p=Math.pow(peak[i],.87)*m*.95;
    const r=Math.min(p,Math.pow(energy[i],.83)*m*.97);
    const rgb=WaveformView.heatRgb(bands,i,palette,colour?stops:null);
    const ink=rgb.some(Boolean)?'rgb('+rgb.join(',')+')':colour?colours[colour][1]:options.colors.beat;
    const spark=animated&&colour?'rgb('+rgb.map(v=>Math.round(v*.65+89)).join(',')+')':ink;
    bins.push({x:(i+.5)*step,p,r,ink,spark});
   }
   layer={base,signature,peaks,rms,spectrum,bins,w,h,m,step,kind,canvas};
   cache.set(canvas,layer);
   paint(ctx,layer);
   if(animated)canvas.getContext('2d').drawImage(base,0,0);
   else layer.bins=null;
  }
  if(!overview&&id>=20&&!paused&&canAnimate(canvas)){
   active=layer;
   if(!frame)frame=requestAnimationFrame(animate);
  }
 }
 function paint(ctx,{bins,w,h,m,step:s,kind:k}){
  ctx.lineCap='round';ctx.lineJoin='round';
  function rect(x,y,width,height,alpha=1){
   ctx.globalAlpha=alpha;ctx.fillRect(x,y,width,height);
  }
  function line(x,y,u,v,alpha=1,width=1){
   ctx.lineWidth=width;ctx.globalAlpha=alpha;ctx.beginPath();ctx.moveTo(x,y);ctx.lineTo(u,v);ctx.stroke();
  }
  function dot(x,y,r,alpha=1){
   ctx.globalAlpha=alpha;ctx.beginPath();ctx.arc(x,y,r,0,Math.PI*2);ctx.fill();
  }
  for(let i=0;i<bins.length;i++){
   const {x,p,r,ink}=bins[i],l=x-s/2,n=bins[i+1]?.r??r;
   if(!p)continue;
   ctx.fillStyle=ctx.strokeStyle=ink;
   const width=s+.25;
   if(k===5||k===10||k===15){
    const up=k===15,base=up?2:h-2,sign=up?1:-1,bw=k===5?width:s-1;
    rect(l,base,bw,sign*p*1.95,.21);rect(l,base,bw,sign*r*1.95,.91);
    if(k===10)rect(l,base+sign*p*1.95,bw,2);
    if(up)dot(x,base+r*1.95,1.1);
    continue;
   }
   if(k===7){
    rect(l,m-p,s-.5,p,.52);rect(l,m+1,s-.5,r,.98);rect(l,m-p,s-.5,1.3);continue;
   }
   if(k===25){
    line(x,m-p,x,m+p,.23,s*.65);
    line(x,m-r,x,m+r,.96,s*.65);
    line(x,m-r*.38,x,m+r*.38,.65,s*.85);
    continue;
   }
   if(k===26){
    rect(l,m-r,width,r*2,.4);
    for(const sign of [-1,1]){
     const next=bins[i+1]?.p??p;
     line(x,m+sign*p,x+s,m+sign*next,.76);
     line(x,m+sign*r,x+s,m+sign*n,1,1.4);
    }
    continue;
   }
   if(k===2||k===4||k===12||k===19){
    const d=k===2?s*.7:k===4?s*.6:k===19?s*.43:1;
    line(x,m-p,x,m+p,.32,k===4?.85:d);
    line(x,m-r,x,m+r,.98,d);
    if(k===12){dot(x,m-p,1.1);dot(x,m+p,1.1);}
    if(k===19)line(x,m-r*.45,x,m+r*.45,.6,2.5);
    continue;
   }
   if(k===3||k===8){
    for(let y=0;y<=p;y+=k===3?3.7:3){
     for(const sign of y?[1,-1]:[1]){
      if(k===3)dot(x,m+y*sign,y<=r?1.32:.84,y<=r?1:.4);
      else rect(l,m+y*sign-1,s-1,1.9,y<=r?.99:.22);
     }
    }
    continue;
   }
   if(k===9||k===16){
    rect(x-.45,m-p,.9,p*2,.48);ctx.beginPath();ctx.moveTo(l,m);
    ctx.lineTo(k===9?x:l+s,m-r);ctx.lineTo(l+s,m);ctx.lineTo(k===9?x:l,m+r);ctx.closePath();ctx.globalAlpha=.91;ctx.fill();continue;
   }
   if(k===13||k===14||k===11){
    rect(l,m-p,width,p*2,.1);
    for(const sign of [-1,1]){
     const y=m+r*sign,next=m+n*sign;
     if(k===14){line(l,y,l+s,y,1,1.7);line(l+s,y,l+s,next,.85);}
     if(k===13){line(x,y,x+s,next);line(x,y,x+s,m-n*sign,.42);}
     if(k===11)for(let j=1;j<=4;j++)rect(l,m+r*sign*j/4,width,1,j*.23);
    }
    continue;
   }
   rect(l,m-p,width,2*p,k===17?.07:.18);
   if(k===17||k===18){
    for(const sign of [-1,1]){
     line(x,m+r*sign,x+s,m+n*sign,1,1.45);
     rect(l,m+p*sign,width,1,.48);
    }
    if(k===18)rect(l,m-r*.45,s-.55,.9*r,.83);
   }else if(k===6){
    for(let j=4;j>0;j--)rect(l,m-r*j/4,width,r*j/2,.42);
   }else{
    rect(l,m-r,width,2*r,k>=20?.62:k===0?.78:.94);
    if(k===0){rect(l,m-r*.5,width,r,.68);rect(l,m-p,width,1,.34);rect(l,m+p-1,width,1,.34);}
    if(k===1){rect(l,m-r,width,1);rect(l,m+r-1,width,1);}
   }
  }
 }
 function canAnimate(canvas){
  if(document.hidden)return false;
  if(previewing)return canvas.id===($('beatPreview').hidden?'beatWave':'beatPreview');
  return canvas.id==='beatWave'&&state?.mode==='record'&&project&&transport.playing&&!transport.recording;
 }
 function syncMotion(){
  if(look<20||paused||previewing)return;
  const canvas=$('beatWave');
  if(!canAnimate(canvas)){stopMotion();return;}
  const layer=cache.get(canvas);
  if(layer?.kind===look&&!frame){active=layer;frame=requestAnimationFrame(animate);}
 }
 function animate(ms){
  frame=0;
  if(!active||paused||look<20||!canAnimate(active.canvas)){active=null;return;}
  frame=requestAnimationFrame(animate);
  if(ms-last<1000/45)return;
  last=ms;
  const {base,canvas,w,h,m,bins,kind:k,step:s}=active;
  const ctx=canvas.getContext('2d'),t=ms*.001,pi=Math.PI;
  ctx.save();ctx.setTransform(1,0,0,1,0,0);ctx.clearRect(0,0,canvas.width,canvas.height);
  ctx.drawImage(base,0,0);ctx.scale(canvas.width/w,canvas.height/h);
  ctx.globalCompositeOperation='lighter';ctx.lineCap='round';

  const start=Number(canvas.dataset.start),end=Number(canvas.dataset.end);
  const progress=(transport.position-start)/(end-start);
  const focus=transport.playing&&progress>=0&&progress<=1?progress*w:w*(.5+.46*Math.sin(t*1.24));
  const speed=Math.max(.9,(project?.bpm||100)/60),pulse=.5+.5*Math.cos(2*pi*(transport.playing?transport.position:t)*speed);
  function ray(x,y,u,v,alpha,width){
   ctx.globalAlpha=alpha;ctx.lineWidth=width;ctx.beginPath();ctx.moveTo(x,y);ctx.lineTo(u,v);ctx.stroke();
  }
  for(let i=0;i<bins.length;i++){
   const {x,r,p,ink,spark}=bins[i];if(!p)continue;
   const z=x-focus,bloom=Math.exp(-Math.abs(z)/80),seed=(i*.618033989)%1;
   ctx.strokeStyle=ctx.fillStyle=ink;
   if(k===20){
    // Curling showers of sparks lift off each side of the envelope.
    for(const sign of [-1,1]){
     const age=(t*(.68+seed*.95)+seed*13+(sign+1)*.23)%1;
     const lift=(m-r)*age*(.52+.48*Math.sin(x*.025+3*t+sign)**2);
     const y=m+sign*(r+lift),u=x+age*(12*Math.sin(x*.047-t*3)+z*bloom);
     ray(x,m+sign*r,u,y,(1-age)*(.27+.55*bloom),1.2);
     ctx.fillStyle=spark;ctx.globalAlpha=(1-age)*.87;ctx.fillRect(u-1,y-1,1.8,1.8);
    }
   }else if(k===21){
    // Braided ribbons rotate around the level trace.
    const phase=x*.048-t*5.5+1.3*Math.sin(x*.009+t*2);
    for(const sign of [-1,1]){
     const y=m+sign*Math.sin(phase)*(.54*p+.44*r),next=m+sign*Math.sin(phase+s*.048)*(.54*p+.44*r);
     ray(x,y,x+s,next,.21,6);ray(x,y,x+s,next,.9,1.5);
     if(i%5===0)ray(x,m,x,y,.35,1);
    }
   }else if(k===22){
    // Trails accelerate outwards from the playhead.
    const age=(t*1.26+seed*9)%1,dx=Math.sign(z)*age*age*(90+Math.abs(z)*.35);
    const y=m+(i%2?1:-1)*r*(.25+seed*.75);
    ray(x+dx*.62,y,x+dx,m+(y-m)*(1+age),(.16+bloom*.81)*(1-age*.67),1.5);
    ctx.globalAlpha=.9*bloom;ctx.fillRect(x,m-p,1.6,2*p);
   }else if(k===23){
    for(let j=0;j<4;j++){
     const a=x*.018+t*(j%2?2.7:-2.1)+j*1.7;
     const y=m+(.42*r+.5*p)*Math.sin(a+1.6*Math.cos(t*2+x*.008+j));
     ray(x,m,x,y,.105,2.2);ray(x,y,x+s,y+Math.cos(a),.43,1.7);
    }
   }else{
    // Expanding shock fronts, with a beat-synchronised centre and fading echoes.
    const ring=(Math.abs(z)-t*230)/140,crest=Math.pow(.5+.5*Math.cos(ring*2*pi),8);
    const lift=r+(m-r)*(.75*crest+.22*bloom*pulse);
    ctx.globalAlpha=.14+crest*.55;ctx.fillRect(x,m-lift,1.8,2*lift);
    ctx.fillStyle=spark;ctx.globalAlpha=.32+.65*crest;
    for(const sign of [-1,1])ctx.fillRect(x,m+sign*lift,2,1.6);
   }
  }
  ctx.restore();
 }
 document.addEventListener('visibilitychange',()=>{
  if(document.hidden)stopMotion();else if(previewing)preview();else syncMotion();
 });
 return {render,settingsPage,syncMotion};
})();
