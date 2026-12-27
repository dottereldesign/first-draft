'use strict';
const LibraryArt=(()=>{
 const paths={
  search:'M18 11a7 7 0 1 1-14 0 7 7 0 1 1 14 0m-2 5 5 5',
  left:'M15 5l-7 7 7 7',right:'M9 5l7 7-7 7',down:'M5 9l7 7 7-7',
  previous:'M4 4h3v16H4zM20 4 8 12l12 8z',next:'M17 4h3v16h-3zM4 4l12 8-12 8z',
  play:'M6 3.7v16.6L20 12z',pause:'M5 4h5v16H5zM14 4h5v16h-5z',stop:'M5 5h14v14H5z',
  add:'M5 12h14M12 5v14',minus:'M5 12h14',open:'M6 18 18 6M7 6h11v11',
  pin:'M9 3h10l-2 2v6l3 4H8l3-4V5zM14 15v6',lines:'M5 5h14M5 10h10M5 15h14M5 20h7',
  filter:'M3 7h5m4 0h9M3 17h11m4 0h3M8 5h4v4H8zM14 15h4v4h-4z',
  ascending:'M6 4v16m-3-3 3 3 3-3m2-12h10m-10 5h7m-7 5h4',descending:'M6 20V4M3 7l3-3 3 3m2 12h10m-10-5h7m-7-5h4',
  folder:'M3 6v13h18V7H11L9 4H3z',edit:'M4 16 16 4l4 4L8 20H4zM14 6l4 4',copy:'M9 9h11v12H9zM15 5V3H4v12h2',
  trash:'M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',undo:'M8 5 3 10l5 5M3 10h11a6 6 0 0 1 6 6v2',
  repeat:'M3 11V9a3 3 0 0 1 3-3h14m-3-3 3 3-3 3M21 13v2a3 3 0 0 1-3 3H4m3 3-3-3 3-3',
  shuffle:'M3 6h2c6 0 7 12 13 12h3m-3-3 3 3-3 3M3 18h2c2 0 3-2 5-4m4-5c1-2 2-3 4-3h3m-3-3 3 3-3 3',
  more:'M4 12h.05m7.95 0h.05m7.95 0h.05',music:'M8 17V6l12-3v12M8 17a3 3 0 1 1-6 0 3 3 0 0 1 6 0m12-2a3 3 0 1 1-6 0 3 3 0 0 1 6 0',
  tempo:'M4 19a10 10 0 1 1 16 0zM12 15l4-7',check:'M4 12l5 5L20 6',
  mic:'M9 6a3 3 0 0 1 6 0v6a3 3 0 0 1-6 0zM5 10v2a7 7 0 0 0 14 0v-2M12 19v3',
  desk:'M3 4h18v16H3zM14 4v16M6 8h5m-5 4h5m-5 4h5',sleeves:'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  crates:'M3 5h18v14H3zM8 5v14m3-10h7m-7 3h7m-7 3h7',waves:'M3 11v2m3-6v10m3-14v18m3-12v6m3-10v14m3-12v10m3-6v2',
  board:'M3 4h4v16H3zM10 4h4v10h-4zM17 4h4v13h-4z',book:'M12 6Q7 3 2 5v14q5-2 10 0 5-2 10 0V5q-5-2-10 1v13',
  columns:'M3 4h18v16H3zM3 14h18M9 4v10m6-10v10',flow:'M7 4h10v16H7zM4 6 2 7v10l2 1M20 6l2 1v10l-2 1',
  shelves:'M3 4h18v9H3zM3 16h5v4H3zM11 16h4v4h-4zM18 16h3v4h-3z'
 };
 function icon(name){
  const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
  svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
  const solid=['play','pause','stop','next','previous'].includes(name);
  svg.innerHTML='<path d="'+paths[name]+'" fill="'+(solid?'currentColor':'none')+'" stroke="'+(solid?'none':'currentColor')+'" stroke-width="'+(name==='more'?4:1.75)+'" stroke-linecap="round" stroke-linejoin="round"/>';
  if(name==='pin')svg.firstChild.setAttribute('transform','rotate(32 12 12)');
  return svg;
 }
 function setIcon(button,name,label){
  if(button.dataset.icon!==name){button.dataset.icon=name;button.replaceChildren(icon(name));}
  if(label){button.title=label;button.setAttribute('aria-label',label);}
 }

 // Stable, local sleeve designs distinguish different projects with the same title.
 // These are display placeholders only. Never write them to an audio file.
 const palettes=[
  ['#230c32','#fe4265','#ffcc65'],['#171538','#533cf8','#5afff7'],['#162511','#219d63','#ddff54'],
  ['#240522','#b61784','#ffabcd'],['#130d32','#8851ef','#ffd4a8'],['#1b1615','#f04c1d','#ffdb7b'],
  ['#151936','#1d89cd','#bef6fa'],['#150f19','#912d58','#ffd3af']
 ];
 function identity(uid){
  let h=2166136261;
  for(const ch of uid)h=Math.imul(h^ch.charCodeAt(0),16777619);
  return h>>>0;
 }
 function art(item,extra=''){
  const wrap=el('div','libArt '+extra);
  wrap.setAttribute('aria-hidden','true');
  const seed=identity(item.uid),[a,b,c]=palettes[seed%palettes.length];
  wrap.style.setProperty('--sleeve-a',a);wrap.style.setProperty('--sleeve-b',b);wrap.style.setProperty('--sleeve-c',c);
  function artwork(){
   if(wrap.firstChild)return;
   const design=(seed>>>8)%6;
   wrap.dataset.art=String(design);
   const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
   svg.setAttribute('viewBox','0 0 120 120');svg.setAttribute('preserveAspectRatio','xMidYMid slice');
   const repeat=(n,fn)=>Array.from({length:n},(_,i)=>fn(i)).join('');
   let shapes='';
   if(design===0){
    shapes='<circle cx="71" cy="48" r="36" fill="'+c+'"/>'+repeat(10,i=>'<path fill="'+(i%3?b:a)+'" d="M0 '+(90-i*4)+' Q35 '+(25+i*6)+' 60 '+(59+i*3)+' T120 '+(32+i*6)+' V120H0z"/>');
   }else if(design===1){
    shapes='<circle cx="72" cy="59" r="55" fill="'+a+'"/>'+repeat(17,i=>'<circle cx="72" cy="59" r="'+(14+i*2.4)+'" stroke="'+c+'" opacity="'+(.12+i*.026)+'" stroke-width=".6" fill="none"/>')+'<circle cx="72" cy="59" r="17" fill="'+c+'"/><circle cx="72" cy="59" r="3" fill="'+a+'"/>';
   }else if(design===2){
    shapes='<g fill="none" transform="rotate(-31 60 60)">'+repeat(16,i=>'<rect x="'+(12+i*1.7)+'" y="'+(8+i*2)+'" width="'+(90-i*3)+'" height="'+(102-i*4)+'" rx="'+(21-i)+'" stroke="'+(i%3?c:a)+'" transform="rotate('+(i*3)+' 60 60)" stroke-width="1.4"/>')+'</g>';
   }else if(design===3){
    shapes='<circle cx="63" cy="61" r="44" fill="'+a+'"/>'+repeat(19,i=>'<ellipse cx="60" cy="60" rx="68" ry="22" stroke="'+(i%4===0?b:c)+'" opacity=".81" stroke-width=".95" fill="none" transform="rotate('+(i*10)+' 60 60)"/>');
   }else if(design===4){
    shapes=repeat(22,i=>'<path d="M-10 '+(i*5+23)+'C22 '+(i*2+35)+' 39 '+(i*5-33)+' 62 '+(i*4+20)+'S95 '+(i*8+42)+' 130 '+(i*2+3)+'" fill="none" stroke="'+(i%5===0?a:c)+'" stroke-width="2.4" opacity="'+(1-i*.029)+'"/>');
   }else{
    shapes='<g transform="rotate(34 60 60)">'+repeat(11,i=>'<path fill="'+(i%2===0?c:a)+'" d="M'+(i*14-14)+' -20v'+(i*6+30)+'l10 8v104h-5V'+(i*6+30)+'l-9-6v-70z"/>')+'</g>';
   }
   svg.innerHTML=shapes;wrap.append(svg);
  }
  if(item.coverUrl){
   const img=el('img');img.alt='';img.loading='lazy';img.decoding='async';img.onerror=()=>{img.remove();artwork();};img.src=item.coverUrl;wrap.append(img);
  }else artwork();
  return wrap;
 }
 return {icon,setIcon,art,identity};
})();

// Draw only the visible, static strips. Playback moves a CSS cursor above them.
function libraryWaveforms(play) {
 const palette=['#52e226','#c0ff1b','#fff838','#ff693d','#fc39cd','#916bff','#29ffeb'];
 const stops=[0,.11,.17,.24,.32,.48,1];
 const cache=new Map(),visible=new Set(),pending=new Map(),loading=new Set();
 let frame=0,epoch=0;
 // A few SVG paths grouped by colour keep the Library strip crisp at any
 // display scale without starting a canvas renderer for the first preview.
 function paint(strip,sample){
  const w=strip.clientWidth,h=strip.clientHeight;
  if(!w||!h)return;
  const paper=document.documentElement.dataset.theme==='paper',signature=[w,h,paper].join('/');
  if(strip.dataset.size===signature)return;
  strip.dataset.size=signature;
  strip.setAttribute('viewBox','0 0 '+w+' '+h);
  if(!sample.peaks?.length){
   strip.innerHTML='<path d="M0 '+h/2+'h'+w+'" stroke="currentColor"/>';return;
  }
  const count=Math.max(1,Math.min(640,Math.floor(w/3))),step=w/count;
  const bands=WaveformView.colourEnvelope(sample.spectrum,0,1,count);
  const energy=WaveformView.energyEnvelope(sample.peaks,0,1,count);
  const max=Math.max(.01,...energy),floor=Math.min(...energy)*.8;
  const groups=new Map(),ink=paper ? .59 : 1;
  for(let i=0;i<count;i++){
   const rgb=WaveformView.heatRgb(bands,i,palette,stops);
   const level=Math.max(1,Math.pow(Math.max(0,(energy[i]-floor)/(max-floor)),1.28)*h*.94);
   // Round similar colours together. Every command draws one vertical bar.
   const color=rgb.some(Boolean)?'rgb('+rgb.map(n=>Math.min(255,Math.round(n*ink/16)*16)).join(',')+')':'currentColor';
   const segment='M'+((i+.5)*step).toFixed(1)+' '+((h-level)/2).toFixed(1)+'v'+level.toFixed(1);
   groups.set(color,(groups.get(color)||'')+segment);
  }
  strip.setAttribute('stroke-width',Math.max(1,step-1));
  strip.innerHTML=Array.from(groups,([color,path])=>'<path stroke="'+color+'" d="'+path+'"/>').join('');
 }
 function schedule(){if(!frame&&pending.size)frame=requestAnimationFrame(load);}
 async function load(){
  frame=0;
  const batch=Array.from(pending.values()).slice(0,16),revision=epoch;
  if(!batch.length||state?.mode!=='library')return;
  for(const item of batch){pending.delete(item.uid);loading.add(item.uid);}
  let data=[];
  try{data=await request('libraryWaves',{tracks:batch.map(({kind,id})=>({kind,id}))})??[];}
  catch{ /* The time slider stays usable if a preview is unavailable. */ }
  if(epoch!==revision)return;
  for(const item of batch){
   const raw=data.find(x=>LibraryModel.key(x)===item.uid);
   const sample={peaks:expandPeaks(raw?.peaks),spectrum:raw?.spectrum};
   cache.set(item.uid,sample);loading.delete(item.uid);
   if(cache.size>120)cache.delete(cache.keys().next().value);
   for(const c of visible)if(c.track.uid===item.uid)paint(c,sample);
  }
  schedule();
 }
 function show(c){
  if(!visible.has(c)||!c.isConnected)return;
  const item=c.track,sample=cache.get(item.uid);
  if(sample)paint(c,sample);
  else if(!loading.has(item.uid)){pending.set(item.uid,item);schedule();}
 }
 const resize=new ResizeObserver(entries=>entries.forEach(({target})=>show(target)));
 const observe=new IntersectionObserver(entries=>{
  for(const {target,isIntersecting} of entries){
   if(isIntersecting&&target.isConnected){visible.add(target);resize.observe(target);show(target);}
   else{visible.delete(target);resize.unobserve(target);}
  }
 },{rootMargin:'100px'});
 // The theme picker previews Paper immediately, without rebuilding the song list.
 let light=document.documentElement.dataset.theme==='paper';
 const theme=new MutationObserver(()=>{
  const next=document.documentElement.dataset.theme==='paper';
  if(next!==light){light=next;for(const view of visible)show(view);}
 });
 function strip(item){
  const rail=el('button','libWave'),graphic=document.createElementNS('http://www.w3.org/2000/svg','svg'),tip=el('small');
  graphic.track=item;graphic.setAttribute('role','presentation');graphic.setAttribute('preserveAspectRatio','none');rail.dataset.wave=item.uid;rail.type='button';
  rail.setAttribute('aria-label','Seek in '+item.title);rail.append(graphic,tip);
  const fraction=e=>Math.min(1,Math.max(0,(e.clientX-rail.getBoundingClientRect().left)/rail.clientWidth));
  rail.onpointermove=e=>{const part=fraction(e);rail.style.setProperty('--hover-x',part*100+'%');tip.textContent=fmt(part*item.duration);};
  rail.onclick=e=>{e.stopPropagation();play(item,e.detail?fraction(e)*item.duration:0);};
  rail.ondblclick=e=>e.stopPropagation();
  return rail;
 }
 function reset(){
  resize.disconnect();observe.disconnect();visible.clear();pending.clear();
  if(frame)cancelAnimationFrame(frame);frame=0;
 }
 function sync(){
  reset();light=document.documentElement.dataset.theme==='paper';theme.observe(document.documentElement,{attributes:true,attributeFilter:['data-theme']});
  for(const graphic of $('libraryWorkspace').querySelectorAll('.libWave svg'))observe.observe(graphic);
 }
 function clear(){theme.disconnect();reset();epoch++;loading.clear();cache.clear();}
 return {strip,sync,clear};
}
