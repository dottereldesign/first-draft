'use strict';
(function(root){
 const clamp=(value,min,max)=>Math.max(min,Math.min(max,value));
 const MAX_ZOOM=128;
 function timeAt(clientX,left,width,start,duration){return start+clamp((clientX-left)/Math.max(1,width),0,1)*duration;}
 function zoomAt(duration,zoom,start,nextZoom,fraction){
  zoom=clamp(zoom,1,MAX_ZOOM);nextZoom=clamp(nextZoom,1,MAX_ZOOM);fraction=clamp(fraction,0,1);
  const time=start+fraction*duration/zoom;
  return {zoom:nextZoom,viewStart:clamp(time-fraction*duration/nextZoom,0,Math.max(0,duration-duration/nextZoom))};
 }
 // Leave blank space before and after the song so even the first and
 // last samples can pass under the centre line.
 function followView(total,zoom,position){
  total=Math.max(.001,Number(total)||.001);
  const duration=total/clamp(Number(zoom)||1,1,MAX_ZOOM);
  return {start:clamp(position,0,total)-duration/2,duration,following:true};
 }
 // The device clock is authoritative. Ease out packet jitter, snap on a
 // seek/loop and stop extrapolating if the host stalls or is suspended.
 class MotionClock {
  at(ms){return this.position+clamp(ms-this.time,0,125)/1000;}
  sample(position,ms,source){
   const predicted=this.at(ms),error=position-predicted;
   const smooth=this.source===source&&position>this.last&&Math.abs(error)<.085&&ms-this.time<150;
   this.position=smooth?predicted+error*.35:position;
   this.last=position;this.time=ms;this.source=source;
  }
  reset(){this.source=null;}
 }
 function clipRange(start,end,viewStart,viewDuration,timelineDuration=Infinity){
  // Audio timing correction can put an original edge outside the song. Its playable
  // boundary is still trimmable; only an edge hidden by zoom/pan loses its handle.
  start=Math.max(0,start);end=Math.min(timelineDuration,end);
  const left=Math.max(start,viewStart),right=Math.min(end,viewStart+viewDuration);
  return {start:left,end:right,visible:right>left,left:(left-viewStart)/viewDuration*100,width:Math.max(0,(right-left)/viewDuration*100),leftHandle:start>=viewStart,rightHandle:end<=viewStart+viewDuration};
 }
 function trimValue(take,side,delta,timelineDuration){
  const left=Math.max(take.trimStart,-take.start),right=Math.min(take.trimEnd,timelineDuration-take.start);
  const minimum=Math.min(.005,Math.max(0,right-left));
  return side==='left'?clamp(left+delta,0,Math.max(0,right-minimum)):clamp(right+delta,Math.min(take.duration,left+minimum),take.duration);
 }
 function rulerTime(seconds,span){
  const precision=span<2?3:span<20?2:0,scale=10**precision,ticks=Math.round(Math.max(0,seconds)*scale);
  return Math.floor(ticks/(60*scale))+':'+((ticks%(60*scale))/scale).toFixed(precision).padStart(precision?3+precision:2,'0');
 }
 const api={MAX_ZOOM,zoomAt,followView,MotionClock,clipRange,rulerTime,timeAt,trimValue};
 if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.TimelineView=api;
})(typeof globalThis!=='undefined'?globalThis:this);
