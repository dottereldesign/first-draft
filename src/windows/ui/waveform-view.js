'use strict';
const WaveformView=(()=>{
 const spectrumCache=new Map(),paletteCache=new Map(),renderCache=new WeakMap();

 // Bucket maxima retain short transients. Cropped-out samples and effect-tail silence stay excluded.
 function envelope(peaks,from,to,count){
  count=Math.max(1,Math.min(12000,Math.floor(count)||1));const values=new Float32Array(count);
  if(!peaks?.length||!Number.isFinite(from)||!Number.isFinite(to)||to<=from)return values;
  for(let x=0;x<count;x++){
   const start=from+(to-from)*x/count,end=from+(to-from)*(x+1)/count;
   if(end<=0||start>=1)continue;
   const a=Math.max(0,Math.floor(start*peaks.length)),b=Math.min(peaks.length,Math.ceil(end*peaks.length));
   let peak=0;for(let i=a;i<b;i++)if(Number.isFinite(peaks[i]))peak=Math.max(peak,Math.abs(peaks[i]));values[x]=Math.min(1,peak);
  }
  return values;
 }
 // Combine equal-duration RMS bins in power space, weighting partial edge bins.
 function energyEnvelope(rms,from,to,count){
  const values=new Float32Array(count),n=rms.length;
  for(let x=0;x<count;x++){
   const a=Math.max(0,(from+(to-from)*x/count)*n),b=Math.min(n,(from+(to-from)*(x+1)/count)*n);
   if(b<=a)continue;
   let power=0;
   for(let i=Math.floor(a);i<b;i++)power+=rms[i]*rms[i]*(Math.min(b,i+1)-Math.max(a,i));
   values[x]=Math.sqrt(power/(b-a));
  }
  return values;
 }
 function decodeSpectrum(encoded){
  if(!encoded||typeof encoded!=='string')return null;
  if(spectrumCache.has(encoded))return spectrumCache.get(encoded);
  try{const raw=typeof atob==='function'?atob(encoded):Buffer.from(encoded,'base64').toString('binary'),bytes=new Uint8Array(raw.length);for(let i=0;i<raw.length;i++)bytes[i]=raw.charCodeAt(i);if(bytes.length%3)return null;spectrumCache.set(encoded,bytes);if(spectrumCache.size>48)spectrumCache.delete(spectrumCache.keys().next().value);return bytes;}catch{return null;}
 }
 function colourEnvelope(encoded,from,to,count){
  count=Math.max(1,Math.min(12000,Math.floor(count)||1));const result=new Uint8ClampedArray(count*3),source=decodeSpectrum(encoded),bins=(source?.length??0)/3;
  if(!bins||!Number.isFinite(from)||!Number.isFinite(to)||to<=from)return result;
  for(let x=0;x<count;x++){
   const start=from+(to-from)*x/count,end=from+(to-from)*(x+1)/count;if(end<=0||start>=1)continue;
   const a=Math.max(0,Math.floor(start*bins)),b=Math.min(bins,Math.max(a+1,Math.ceil(end*bins)));let red=0,green=0,blue=0,total=0;
   for(let i=a;i<b;i++){red+=source[i*3];green+=source[i*3+1];blue+=source[i*3+2];total++;}
   const max=Math.max(red,green,blue);if(!total||!max)continue;const scale=255*total/max;result[x*3]=red/total*scale;result[x*3+1]=green/total*scale;result[x*3+2]=blue/total*scale;
  }
  return result;
 }
 function parseHex(value){const match=/^#?([0-9a-f]{6})$/i.exec(value??'');if(!match)return null;const number=parseInt(match[1],16);return [(number>>16)&255,(number>>8)&255,number&255];}
 function paletteColours(palette=[]){
  const key=palette.join('|');if(paletteCache.has(key))return paletteCache.get(key);
  const mapped=palette.map(parseHex).filter(Boolean);paletteCache.set(key,mapped);if(paletteCache.size>24)paletteCache.delete(paletteCache.keys().next().value);return mapped;
 }
 function heatRgb(colours,index,palette=[],stops=null){
  const direct=[colours[index*3]??0,colours[index*3+1]??0,colours[index*3+2]??0];
  const mapped=Array.isArray(palette?.[0])?palette:paletteColours(palette);
  if(mapped.length<2)return direct;
  const total=direct[0]+direct[1]+direct[2];
  if(!total)return direct;
  const position=(direct[1]+direct[2]*2)/(total*2);
  let scaled=position*(mapped.length-1);
  if(stops?.length===mapped.length){
   let i=0;
   while(i<stops.length-2&&position>stops[i+1])i++;
   scaled=i+(position-stops[i])/(stops[i+1]-stops[i]);
  }
  const left=Math.floor(scaled),right=Math.min(mapped.length-1,left+1),mix=scaled-left;
  return mapped[left].map((value,i)=>Math.round(value+(mapped[right][i]-value)*mix));
 }
 function sameRender(previous,next){
  return !!previous&&previous.peaks===next.peaks&&previous.from===next.from&&previous.to===next.to&&previous.style===next.style&&previous.color===next.color&&previous.glow===next.glow&&previous.ratio===next.ratio&&previous.spectrum===next.spectrum&&previous.palette===next.palette&&previous.cssWidth===next.cssWidth&&previous.cssHeight===next.cssHeight;
 }
 function traceEnvelope(ctx,values,step,middle,height){
  const count=values.length;ctx.beginPath();ctx.moveTo(0,middle-height(values[0]));
  for(let i=0;i<count;i++)ctx.lineTo(Math.min((i+.5)*step,step*count),middle-height(values[i]));
  ctx.lineTo(step*count,middle-height(values[count-1]));ctx.lineTo(step*count,middle+height(values[count-1]));
  for(let i=count-1;i>=0;i--)ctx.lineTo(Math.min((i+.5)*step,step*count),middle+height(values[i]));
  ctx.lineTo(0,middle+height(values[0]));ctx.closePath();
 }
 function render(canvas,peaks,from,to,{style='solid',color='#a6c7b4',glow=false,ratio=1,spectrum='',spectrumPalette=[]}={}){
  const rect=canvas.getBoundingClientRect();if(rect.width<=0||rect.height<=0)return false;
  ratio=Math.max(1,Math.min(3,Number(ratio)||1));const cssWidth=Math.max(1,rect.width),cssHeight=Math.max(1,rect.height),palette=spectrumPalette.join('|');
  const signature={peaks,from,to,style,color,glow,ratio,spectrum,palette,cssWidth,cssHeight};if(sameRender(renderCache.get(canvas),signature))return false;
  const pixelWidth=Math.min(12000,Math.max(1,Math.ceil(cssWidth*ratio))),pixelHeight=Math.max(1,Math.ceil(cssHeight*ratio));
  if(canvas.width!==pixelWidth)canvas.width=pixelWidth;if(canvas.height!==pixelHeight)canvas.height=pixelHeight;
  const ctx=canvas.getContext('2d');ctx.setTransform(pixelWidth/cssWidth,0,0,pixelHeight/cssHeight,0,0);ctx.clearRect(0,0,cssWidth,cssHeight);renderCache.set(canvas,signature);if(!peaks?.length)return true;
  const bars=style==='bars',count=Math.max(1,Math.min(12000,Math.ceil(cssWidth/(bars?3.4:1)))),values=envelope(peaks,from,to,count),colours=colourEnvelope(spectrum,from,to,count),coloured=colours.some(value=>value>0),step=cssWidth/count,middle=cssHeight/2,mapped=paletteColours(spectrumPalette);
  // A fixed display curve makes quiet consonants legible without changing loudness between zoom levels.
  const height=value=>value?Math.max(.5,Math.pow(value,.78)*cssHeight*.455):0;
  ctx.save();ctx.strokeStyle=color;ctx.fillStyle=color;ctx.lineWidth=Math.max(1,1/ratio);ctx.lineJoin='round';
  ctx.globalAlpha=.14;ctx.beginPath();ctx.moveTo(0,middle);ctx.lineTo(cssWidth,middle);ctx.stroke();ctx.globalAlpha=1;
  if(bars){
   const width=Math.max(1,step-1.15);for(let i=0;i<count;i++){
    const half=height(values[i]);if(!half)continue;const x=i*step+(step-width)/2,heat=coloured?heatRgb(colours,i,mapped):null;
    ctx.fillStyle=heat?`rgb(${heat[0]} ${heat[1]} ${heat[2]} / .88)`:color;ctx.beginPath();ctx.roundRect(x,middle-half,width,half*2,Math.min(width/2,half));ctx.fill();
   }
  }else{
   traceEnvelope(ctx,values,step,middle,height);
   if(coloured){
    ctx.save();ctx.clip();for(let i=0;i<count;i++){
     const heat=heatRgb(colours,i,mapped);ctx.fillStyle=`rgb(${heat[0]} ${heat[1]} ${heat[2]} / ${style==='outline'?'.34':'.86'})`;ctx.fillRect(i*step-.25,0,step+.5,cssHeight);
    }ctx.restore();
   }else{ctx.globalAlpha=style==='outline'?.12:.78;ctx.fill();ctx.globalAlpha=1;}
   traceEnvelope(ctx,values,step,middle,height);ctx.globalAlpha=style==='outline'?.96:.72;
   if(glow){ctx.shadowColor=coloured?'rgba(105,240,255,.58)':color;ctx.shadowBlur=Math.min(4,cssHeight*.06);}ctx.stroke();ctx.shadowBlur=0;ctx.globalAlpha=1;
  }
  ctx.restore();return true;
 }
 function invalidate(canvas){if(canvas)renderCache.delete(canvas);}
 return {envelope,energyEnvelope,decodeSpectrum,colourEnvelope,heatRgb,render,invalidate};
})();
if(typeof module!=='undefined')module.exports=WaveformView;else window.WaveformView=WaveformView;
