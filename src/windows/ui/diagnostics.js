'use strict';
// This recorder deliberately takes timings, never arguments, filenames,
// keyboard text, HTML, song data or samples. Cost on a frame is O(1).
window.StudioDiagnostics=(()=>{
 class Samples {
  constructor(size=120){this.values=new Float64Array(size);this.count=0;this.max=0;}
  add(n){
   if(!Number.isFinite(n)||n<0)return;
   this.values[this.count++%this.values.length]=n;this.max=Math.max(n,this.max);
  }
  read(){
   const data=this.values.slice(0,Math.min(this.values.length,this.count)).sort();
   const sum=data.reduce((a,b)=>a+b,0);
   return {p95:data[Math.ceil(data.length*.95)-1]??0,average:sum/Math.max(1,data.length)};
  }
 }
 const frames=new Samples(240),paints=new Samples(),renders=new Samples(),bridge=new Samples(),tasks=new Samples();
 let gaps=0,pressed=null,released=null,holdToCapture=0,releaseToSaved=0,lastTask=-Infinity,lastGap=-Infinity;
 // Keep a minute of worst timings to locate short freezes hidden by averages.
 const history=new Array(60);
 function bucket(){
  const second=Math.floor(Date.now()/1000),index=second%history.length;
  if(history[index]?.second!==second)history[index]={second,frames:0,frameMs:0,paintMs:0,taskMs:0};
  return history[index];
 }
 function historySnapshot(){
  const now=Math.floor(Date.now()/1000);
  return history.filter(h=>h.second>now-60&&h.second<=now).sort((a,b)=>a.second-b.second);
 }
 const excluded=new Set(['checkTiming','checkFiles','diagnostics','saveReport','copyReport','openReports','openLogs','diagnosticMarker','clientLog']);
 function reportGap(ms,frame){
  const now=performance.now(),last=frame?lastGap:lastTask;
  if(ms<100||now-last<5000)return;
  if(frame)lastGap=now;else lastTask=now;
  try{
   window.chrome?.webview?.postMessage({command:'clientLog',args:{level:'performance',frame,duration:Math.round(ms),
    message:(frame?'frameGapMs=':'longTaskMs=')+Math.round(ms)+' mode='+(state?.mode??'starting')}});
  }catch{}
 }
 if('PerformanceObserver'in window){
  try{new PerformanceObserver(list=>{
   for(const task of list.getEntries()){tasks.add(task.duration);const h=bucket();h.taskMs=Math.max(h.taskMs,task.duration);reportGap(task.duration,false);}
  }).observe({type:'longtask',buffered:true});}catch{}
 }
 function snapshot(){
  const f=frames.read();
  return {
   recent:historySnapshot(),frames:frames.count,fps:f.average?Math.round(1000/f.average):0,frameP95:f.p95,frameMax:frames.max,frameGaps:gaps,
   paints:paints.count,paintP95:paints.read().p95,paintMax:paints.max,renderP95:renders.read().p95,renderMax:renders.max,
   longTasks:tasks.count,longestTask:tasks.max,requests:bridge.count,pending:requests.size,
   bridgeP95:bridge.read().p95,bridgeMax:bridge.max,holdToCapture,releaseToSaved,
   viewportWidth:window.innerWidth,viewportHeight:window.innerHeight
  };
 }
 return {
  snapshot,
  frame(ms){if(document.hidden)return;frames.add(ms);const h=bucket();h.frames++;h.frameMs=Math.max(h.frameMs,ms);if(ms>=50){gaps++;reportGap(ms,true);}},
  measure(stage,ms){if(stage==='Timeline paint'){paints.add(ms);const h=bucket();h.paintMs=Math.max(h.paintMs,ms);}else if(stage==='Render')renders.add(ms);},
  returned(entry){if(entry&&!excluded.has(entry.command))bridge.add(performance.now()-entry.started);},
  pressed(){pressed=performance.now();},
  captured(){if(pressed!==null)holdToCapture=performance.now()-pressed;pressed=null;},
  released(){released=performance.now();},
  saved(){if(released!==null)releaseToSaved=performance.now()-released;released=null;}
 };
})();
