'use strict';
// During follow, render extra audio on both sides of the viewport. Between
// buffer changes the device clock moves the existing canvases and clips.
const recordTimeline=(()=>{
 const clock=new TimelineView.MotionClock(),clips=new Map();
 let followStart=null,animation=0,width=0,live=null,beatHead=null,takeHead=null,lastFrame=0;
 let visible=[],previousRuler='',previousGrid='',source='';
 function resetRows(){
  live=null;takeHead=null;clips.clear();visible=[];
 }
 function cursorLane(){
  const overlay=el('div','gridrow takeCursors'),track=el('div','cursorTrack');
  overlay.setAttribute('aria-hidden','true');
  takeHead=el('div','playhead');takeHead.hidden=true;
  track.append(el('div','anchor'),takeHead);overlay.append(track);$('takes').append(overlay);
  live=$('liveClip');
 }
 let buffer=null,scrollNodes=[],anchors=[],ticks=null;
 function following(){return !!(project&&(transport.playing||Number.isFinite(transport.pausedAt))&&state?.mode==='record'&&$('followPlayback')?.checked);}
 function viewport(){
  if(!project)return {start:0,duration:1,following:false};
  if(following()){
   const pos=transport.playing?transport.position:transport.pausedAt;
   const v=TimelineView.followView(project.duration,project.zoom,pos);
   if(transport.playing&&followStart!=null)v.start=followStart;
   return v;
  }
  return {start:project.viewStart,duration:project.duration/project.zoom,following:false};
 }
 function resetView(){followStart=null;buffer=null;clock.reset();}
 function placeHeads(x){
  const transform='translate3d('+(x-1).toFixed(2)+'px,0,0)';
  for(const head of [beatHead,takeHead])if(head)head.style.transform=transform;
 }
 function positionLayers(v){
  const offset=(buffer.start-v.start)*width/v.duration;
  const shift='translate3d('+offset.toFixed(2)+'px,0,0)';
  for(const node of scrollNodes)node.style.transform=shift;
  const percent=time=>(time-v.start)/v.duration*100+'%';
  for(const a of anchors)a.style.left=percent(project.anchor);
  if(live)live.style.left=percent(recordingTake?.anchor??project.anchor);
  $('gridHandle').style.left=percent(project.gridOffset??0);
  $('viewRegion').style.left=(v.start/project.duration*100)+'%';
  if(project.grid){
   const origin=((project.gridOffset??0)-v.start)*width/v.duration+'px';
   $('beatLane').style.backgroundPositionX=origin;
   for(const row of visible)row.lane.style.backgroundPositionX=origin;
  }
 }
 function sample(m){
  if(!project||state?.mode!=='record'||!m.playing){clock.reset();return;}
  source=m.playKind+'|'+(m.playingTakeId??'')+'|'+project.id;
  clock.sample(m.position,performance.now(),source);
 }
 function frame(ms){
  animation=0;
  if(!project||state?.mode!=='record'||!transport.playing||document.hidden){
   lastFrame=0;return;
  }
  if(lastFrame)window.StudioDiagnostics?.frame(ms-lastFrame);
  lastFrame=ms;
  let at=Number.isFinite(clock.time)&&clock.source?clock.at(ms):transport.position;
  const loop=transport.takeLoop??(transport.playKind==='timeline'&&project.loop?{start:project.loopStart,end:project.loopEnd}:null);
  if(loop&&loop.end>loop.start&&at>=loop.end)at=loop.start+(at-loop.start)%(loop.end-loop.start);
  if(following()&&!trimDragging){
   followStart=TimelineView.followView(project.duration,project.zoom,at).start;
  }
  const v=viewport();
  if(v.following){
   if(!buffer||!buffer.moving||buffer.span!==v.duration||v.start<buffer.start||v.start+v.duration>buffer.end)paint();
   else positionLayers(v);
  }
  placeHeads((Math.min(project.duration,at)-v.start)/v.duration*width);
  if(live){
   const origin=recordingTake?.anchor??project.anchor;
   live.style.transform='scaleX('+Math.max(0,(at-origin)/v.duration)+')';
  }
  if(!animation)animation=requestAnimationFrame(frame);
 }
 function update(){
  window.BeatStyles?.syncMotion();
  if(!project||state?.mode!=='record'||!transport.playing){
   if(animation)cancelAnimationFrame(animation);animation=0;lastFrame=0;
   if(project&&state?.mode==='record'&&Number.isFinite(transport.pausedAt)){
    const v=viewport();
    if(followStart!==v.start||buffer?.moving)scheduleTimeline();
    followStart=v.start;
    for(const head of [beatHead,takeHead])if(head)head.hidden=false;
    placeHeads((transport.pausedAt-v.start)/v.duration*width);
    return;
   }
   if(beatHead)beatHead.hidden=true;if(takeHead)takeHead.hidden=true;
   if(followStart!==null){followStart=null;scheduleTimeline();}
   return;
  }
  if(beatHead)beatHead.hidden=false;if(takeHead)takeHead.hidden=false;
  if(!animation&&!document.hidden)animation=requestAnimationFrame(frame);
 }
 function markers(){
  beatHead=$('beatLane').querySelector('.playhead');
  anchors=document.querySelectorAll('#beatLane .anchor,.cursorTrack .anchor');
  update();
 }
 function measure(){
  const pane=$('takes').parentElement.getBoundingClientRect(),top=document.querySelector('.pinned').getBoundingClientRect().bottom;
  width=$('beatLane').clientWidth;
  visible=[];
  // Measure together, before any style or canvas writes. Prepaint the next
  // rows for wheel scrolling without allocating a canvas for every take.
  for(const row of clips.values()){
   const r=row.lane.parentElement.getBoundingClientRect();
   if(r.bottom>=top-120&&r.top<=pane.bottom+120)visible.push(row);
  }
  return visible;
 }
 function detailIds(){
  return visible.filter(row=>!row.clip.hidden).map(row=>row.take);
 }
 function ruler(v,labels){
  const key=[labels,buffer.start,buffer.end,v.duration,project.duration,v.following].join('|');
  if(previousRuler===key)return;previousRuler=key;
  ticks=el('div','rulerTicks');
  const interval=v.duration/labels;
  const first=Math.max(0,Math.ceil(buffer.start/interval-1e-8));
  const last=Math.floor(Math.min(buffer.end,project.duration)/interval+1e-8);
  for(let i=first;i<=last;i++){
   const time=i*interval,s=el('span',null,TimelineView.rulerTime(time,v.duration));
   s.style.left=((time-buffer.start)/v.duration*100)+'%';
   s.style.transform=!v.following&&i===first?'none':!v.following&&i===last?'translateX(-100%)':'translateX(-50%)';
   ticks.append(s);
  }
  $('ruler').replaceChildren(ticks);
 }
 function grid(v){
  const spacing=project.bpm?60/project.bpm/v.duration*100:0;
  const origin=xPercent(project.gridOffset??0),key=[spacing,origin,width,project.grid].join('|');
  if(key===previousGrid)return;previousGrid=key;
  const style=$('recordWorkspace').style;
  style.setProperty('--beat-grid',project.grid&&spacing>0?
   'repeating-linear-gradient(to right, var(--strong-line) 0px, var(--strong-line) 2px, transparent 2px, transparent '+(spacing*4)+'%), repeating-linear-gradient(to right, var(--faint-line) 0px, var(--faint-line) 1px, transparent 1px, transparent '+spacing+'%)':'none');
  // Percent background-position has no effect on a full-width gradient.
  style.setProperty('--beat-origin',(origin*width/100)+'px');
 }
 function paint(){
  if(!project||state?.mode!=='record')return;
  const start=performance.now(),v=viewport(),rows=measure(),labels=Math.max(2,Math.floor($('ruler').clientWidth/85));
  if(!width)return;
  const moving=v.following&&transport.playing;
  const pad=moving?v.duration*.5:0;
  buffer={start:v.start-pad,end:v.start+v.duration+pad,span:v.duration,moving};
  const startTime=Math.max(0,buffer.start),end=Math.min(project.duration,buffer.end);
  const detail=!moving&&waveDetail?.projectId===project.id&&waveDetail.start===startTime&&waveDetail.end===end?waveDetail:null;
  const canvas=$('beatWave');
  canvas.dataset.start=String(startTime);canvas.dataset.end=String(end);
  canvas.style.left=((startTime-buffer.start)/v.duration*100)+'%';
  canvas.style.width=((end-startTime)/v.duration*100)+'%';
  $('viewRegion').style.width=(v.duration/project.duration*100)+'%';
  ruler(v,labels);grid(v);
  scrollNodes=[canvas,ticks];
  const draws=[];
  // Keep the geometry and keyboard trim handles correct even offscreen.
  for(const row of clips.values()){
   const {take:t,clip,left,right}=row;
   const range=TimelineView.clipRange(t.start+t.trimStart,t.start+t.trimEnd,buffer.start,buffer.end-buffer.start,project.duration);
   const scale=(buffer.end-buffer.start)/v.duration;
   range.left*=scale;range.width*=scale;
   if(clip.hidden===range.visible)clip.hidden=!range.visible;
   if(!range.visible)continue;
   row.range=range;
   const key=[range.left,range.width,range.leftHandle,range.rightHandle].join('|');
   if(row.geometry===key)continue;
   row.geometry=key;clip.style.left=range.left+'%';clip.style.width=range.width+'%';
   clip.classList.toggle('continuesLeft',!range.leftHandle);clip.classList.toggle('continuesRight',!range.rightHandle);
   left.hidden=!range.leftHandle;right.hidden=!range.rightHandle;
  }
  for(const row of rows)if(!row.clip.hidden)draws.push(row);
  scrollNodes.push(...draws.map(row=>row.clip));
  markers();
  positionLayers(v);
  const full=beatOverview?.projectId===project.id&&beatOverview.beatRms.length?beatOverview:null;
  const beat=detail??full;
  drawWave($('overview'),full?.beat??project.peaks,0,1,'muted',full?.beatSpectrum??project.spectrum,full?.beatRms);
  drawWave($('beatWave'),beat?.beat??project.peaks,detail?0:startTime/project.duration,detail?1:end/project.duration,'beat',beat?.beatSpectrum??project.spectrum,beat?.beatRms);
  for(const {take:t,canvas,range} of draws){
   const fine=detail?.takes.find(x=>x.id===t.id&&x.start===range.start&&x.end===range.end);
   drawWave(canvas,fine?.peaks??t.peaks,fine?0:(range.start-t.start)/t.duration,fine?1:(range.end-t.start)/t.duration,t.deleted?'muted':t.included?'included':'take',fine?.spectrum??t.spectrum);
  }
  scheduleWaveDetail();
  window.StudioDiagnostics?.measure('Timeline paint',performance.now()-start);
 }
 return {viewport,resetView,sample,update,paint,resetRows,cursorLane,detailIds,
  track(take,lane,clip,canvas){clips.set(take.id,{take,lane,clip,canvas,left:clip.querySelector('.trim.left'),right:clip.querySelector('.trim.right')});}};
})();
