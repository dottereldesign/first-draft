// Isolated interface fixture. Never included in the Windows app or a real music library.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../../src/windows');
const adapter=String.raw`
(()=>{
const listeners=[],flags=[];
let savedLines=[],previousStash=[],serial=0;
function receive(event){for(const fn of listeners)fn(event);}
const peaks=Array.from({length:1000},(_,i)=>.1+Math.abs(Math.sin(i*.21)*Math.sin(i*.037))*.65);
const note={id:'note1',title:'Verse ideas — interface test',text:'# Verse 1 [16 bars]\nFirst example field glow\nSecond example field flow\n\n# Hook [8 bars]\nThird example field',syllables:[null,8,8,null,null,6],lines:[],revisions:[],updated:new Date().toISOString()};
const p={analysis:{version:1,bpm:90,alternateBpm:180,tempoConfidence:.78,key:'G#',scale:'minor',alternateKey:'B',alternateScale:'major',keyConfidence:.68,integratedLufs:-12.2,truePeakDb:-.3,keyRegions:[{start:0,end:40,key:'G#',scale:'minor',confidence:.71},{start:40,end:72,key:'B',scale:'major',confidence:.52},{start:72,end:103,key:'G#',scale:'minor',confidence:.66}]},markers:[{id:'verse',name:'Verse 1',position:16},{id:'hook',name:'Hook',position:40}],newTakeEffects:{preset:'dry',amount:.65,bypassed:false},id:'project1',name:'Interface test — synthetic fixture',duration:103,bpm:90,bpmEstimated:true,anchor:16,zoom:2,viewStart:0,beatGain:.75,vocalGain:1,lyricsVisible:true,writingId:note.id,filter:'all',loop:false,loopStart:16,loopEnd:24,grid:true,gridOffset:0,peaks,takes:Array.from({length:50},(_,i)=>({id:'take'+i,recordedBpm:92.1,name:i===0?'Potential — main verse':i===1?'Amazing adlib':'Take '+(i+1),start:i<10?16:i*1.5,anchor:i<10?16:i*1.5,duration:8,trimStart:0,trimEnd:8,gain:1,favourite:i<2,included:i===0||i===10,deleted:false,writingId:note.id,words:note.text,created:new Date().toISOString(),peaks}))};
const songs=[{id:p.id,name:p.name,duration:103,takes:50,writingId:note.id},
 {id:'project2',name:'An open song',duration:121,takes:0,writingId:null},
 {id:'project3',name:'Another demo',duration:85,takes:2,writingId:'note2'}];
const state={stashRevision:'0',stashCount:0,type:'state',beatToolsReady:true,timingTools:true,project:p,currentProjectId:p.id,projects:songs,writings:[note,{...note,id:'note2',title:'Another verse',text:'Other words'}],linkedTakes:[],settings:{recordHoldMs:200,theme:'charcoal',waveform:'theme',inputId:'mic',outputId:'speaker',timingOffsets:{},writingFontSize:20,writingLineHeight:1.8,writingPageAlignment:'center',lyricFontFamily:'system',lyricPageTheme:'auto',lyricRuled:true,lyricMarginGuide:true,recordLyricsWidth:520},devices:{defaultInput:'mic',defaultOutput:'speaker',inputs:[{id:'mic',name:'Test microphone'},{id:'usb-mic',name:'USB microphone'}],outputs:[{id:'speaker',name:'Test headphones'},{id:'usb-out',name:'USB headphones'}]},currentTake:null,mode:'record',hearVocals:false,undo:false,writingTakeId:null,writingWithBeat:true,writingLoop:true};
const phoneQr='data:image/svg+xml,%3Csvg xmlns=%22http://www.w3.org/2000/svg%22 viewBox=%220 0 180 180%22%3E%3Crect width=%22180%22 height=%22180%22 fill=%22white%22/%3E%3Cg fill=%22%23111%22%3E%3Cpath d=%22M10 10h50v50H10zm10 10v30h30V20zM120 10h50v50h-50zm10 10v30h30V20zM10 120h50v50H10zm10 10v30h30v-30z%22/%3E%3Cpath d=%22M75 10h15v15H75zm20 0h10v25H95zM75 35h20v10H75zm30 15h15v15h-15zM70 70h20v15H70zm30 0h15v30h-15zm20 0h15v15h-15zm20 0h30v10h-30zM10 75h20v15H10zm30 0h20v25H40zm-30 30h15v10H10zm20 0h30v10H30zm40 0h15v35H70zm20 10h15v15H90zm20-10h20v20h-20zm25 0h15v15h-15zm20 0h15v30h-15zM90 140h25v15H90zm35-5h15v35h-15zm20 10h25v25h-25zM70 160h35v10H70z%22/%3E%3C/g%3E%3C/svg%3E';
let takeLoop=null,fileCheck=null,previous,recordAt=0,loopRecording=false,recordId,position=16,pausedAt=null,playing=false,playKind='song',lastTick=Date.now();
function takeDraft(t){let n=state.writings.find(w=>w.id===t.draftWritingId);if(!n){n={id:'draft'+t.id,title:t.name+' — lyrics',text:t.words||'',updated:new Date().toISOString()};state.writings.unshift(n);t.draftWritingId=n.id;}p.writingId=n.id;p.lyricsVisible=true;state.writingTakeId=t.id;return n;}
function push(){songs[0].writingId=p.writingId;state.effectTails=Object.fromEntries(p.takes.map(t=>[t.id,t.effects?.preset==='spacey'&&!t.effects.bypassed&&t.effects.amount>0?30/(p.bpm||90)*4+.35:0]));songs[0].lyricTakes=p.takes.filter(t=>!t.deleted).map(({id,name,assignedWritingId,recordedBpm})=>({id,name,assignedWritingId,recordedBpm}));
const reference=p.takes.find(t=>t.id===state.writingTakeId&&!t.deleted);
state.takeWritingId=reference?.assignedWritingId??reference?.draftWritingId;
state.activeWritingId=state.takeWritingId??p.writingId;state.linkedTakes=p.takes.map(t=>({projectId:p.id,projectName:p.name,take:t}));const snapshot=structuredClone(state);if(location.search==='?empty=1'){snapshot.project=null;snapshot.currentProjectId=null;snapshot.projects=[];snapshot.linkedTakes=[];}receive?.({data:snapshot});}
window.chrome=window.chrome||{};window.chrome.webview={addEventListener(_,fn){listeners.push(fn);},postMessage(m){
 if(m.command==='preparePunch'||m.command==='cancelPunch')return;
 setTimeout(()=>{const a=m.args;let result;
 if(m.command==='checkFiles')fileCheck={at:new Date(),count:92,unavailable:0,bytes:72000000,groups:[{kind:'Takes',count:91,unavailable:0,bytes:52000000},{kind:'Instrumentals',count:1,unavailable:0,bytes:20000000}]};
 if(m.command==='diagnostics'||m.command==='checkFiles'){
  result={fileCheck,flags:flags.slice(0,6),capturedAt:new Date().toISOString(),audio:{inputReady:true,outputReady:true,inputRate:48000,outputRate:48000,latencyMs:21.3,inputGaps:0,outputGaps:0,recoveredFrames:0,writeQueue:0,peakQueue:2},
   storage:{freeMB:34560,indexKB:3120,backupKB:3100,pending:0},library:{projects:2,takes:p.takes.length,trash:5,writings:12,revisions:7,references:8,format:13},
   session:{warnings:0,playing,recording:!!recordAt,source:playKind,included:2},connections:{clients:0,uploads:0},history:[],
   machine:{workingMB:174,cpuPercent:2.3,cacheMB:48,managedMB:52},trace:{errors:0,slow:1,markers:flags.length,seconds:128,largestPayload:450000,characters:1056290,
    metrics:['waveform','recordEnd','recordBegin','librarySave','tapSpace'].map((stage,i)=>({stage,count:5+i,maxMs:360/(1+2*i),p95Ms:92/(i+1),maxWaitMs:4/(i+1)})),
    events:[...flags,{kind:'slow',at:new Date(),stage:'waveform',ms:360,code:'slow'}],issues:[...flags]}};
 }
 if(m.command==='diagnosticMarker')flags.unshift({kind:'marker',at:new Date(),stage:recordAt?'recording':'record',ms:0,code:'flag'});
 if(m.command==='recordPreferences')Object.assign(state.settings,a);
 if(m.command==='checkTiming')result={pair:a.pair,reliable:true,delayMs:24.8,spreadMs:1.2,matches:4};
 if(m.command==='offset')state.settings.timingOffsets[a.pair]=a.ms;
 if(m.command==='previewTakeTiming'){playing=true;playKind='timingPreview';}
 if(m.command==='stopTimingPreview'&&playKind==='timingPreview')playing=false;
 if(m.command==='saveTakeTiming'){
  const t=p.takes.find(x=>x.id===a.id);previous=structuredClone(t);
  t.start+=((t.timingCorrectionMs??0)-a.ms)/1000;t.timingCorrectionMs=a.ms;state.undo=true;playing=false;
 }
 if(m.command==='saveReport')result={filename:'Synthetic-test.json'};
 if(m.command==='project'&&'writingId' in a)state.writingTakeId=null;
 if(m.command==='project'&&'name' in a)songs[0].name=a.name;
 if(m.command==='project'||m.command==='viewport')Object.assign(p,a);
 if(m.command==='remoteStart')result={qr:phoneQr,url:'http://localhost/synthetic',route:'local',internetEnabled:false};
 if(m.command==='trashTakes'){for(const take of p.takes)if(a.ids.includes(take.id)){take.deleted=true;take.included=false;}}
 if(m.command==='take'){const t=p.takes.find(x=>x.id===a.id);previous=structuredClone(t);Object.assign(t,a);state.undo=true;}
 if(m.command==='undo'&&previous){Object.assign(p.takes.find(t=>t.id===previous.id),previous);state.undo=false;}
 if(m.command==='mode')state.mode=a.mode;
 if(m.command==='effects'){const t=p.takes.find(t=>t.id===a.id);t.effects={preset:a.preset,amount:a.amount,bypassed:a.bypassed};}
 if(m.command==='effectsDefault')p.newTakeEffects=structuredClone(p.takes.find(t=>t.id===a.id).effects);
 if(m.command==='effectsPreview'){const t=p.takes.find(t=>t.id===a.id);if(a.toggle!==false&&playing&&playKind==='effects'&&state.currentTake===t.id)playing=false;else{state.currentTake=t.id;playing=true;playKind='effects';position=t.start+t.trimStart;}}
 if(m.command==='endEffects'&&playKind==='effects')playing=false;
 if(m.command==='compare'){const aa=p.takes.find(t=>t.id===a.a),bb=p.takes.find(t=>t.id===a.b),start=Math.min(aa.start+aa.trimStart,bb.start+bb.trimStart),end=Math.min(p.duration,Math.max(aa.start+aa.trimEnd,bb.start+bb.trimEnd));if(!playing||playKind!=='comparison')position=start;state.comparison={...a,start,end};playing=true;playKind='comparison';state.currentTake=a.side==='A'?a.a:a.b;}
 if(m.command==='endCompare'){if(playKind==='comparison')playing=false;state.comparison=null;}
 if(m.command==='markerSave'){let marker=p.markers.find(x=>x.id===a.id);if(!marker){marker={id:'section'+Date.now()};p.markers.push(marker);}Object.assign(marker,{name:a.name,position:a.position});p.markers.sort((x,y)=>x.position-y.position);}
 if(m.command==='markerDelete')p.markers=p.markers.filter(x=>x.id!==a.id);
 if(m.command==='markerJump'){p.anchor=p.markers.find(x=>x.id===a.id).position;if(playing)position=p.anchor;}
 if(m.command==='exportCheck'){result={integratedLufs:-10.8,truePeakDb:-.2};}
 if(m.command==='loopBars'){p.loop=true;p.loopStart=p.anchor;p.loopEnd=Math.min(p.duration,p.anchor+a.bars*240/p.bpm);}
 if(m.command==='reanalyze'){p.analysis.tempoConfidence=.82;p.analysis.keyConfidence=.76;}
 if(m.command==='phoneShare'){result={url:'http://studio.test:54321/private-link/',qr:phoneQr,name:p.name+' - demo.mp3',expiresMinutes:15};setTimeout(()=>receive?.({data:{type:'phoneShare',status:'connected'}}),1200);setTimeout(()=>receive?.({data:{type:'phoneShare',status:'downloaded'}}),3200);}
 if(m.command==='writingShare'){result={url:'http://studio.test:54321/private-lyrics/',qr:phoneQr,name:note.title,kind:'text',expiresMinutes:15};setTimeout(()=>receive?.({data:{type:'phoneShare',status:'connected'}}),1200);}

 if(m.command==='rhymezone'||m.command==='rhymeLookup')receive?.({data:{type:'notice',message:'Browser lookup: '+(a.provider||'rhymezone')+' / '+a.word}});
 if(m.command==='rhymes')result={query:a.word,perfect:[{word:'show',syllables:1},{word:'overflow',syllables:3}],near:[{word:'road',syllables:1},{word:'soul',syllables:1}],phrases:[{word:'ready to go',syllables:4},{word:'steal the show',syllables:3}],sounds:[{word:'flow',syllables:1},{word:'flown',syllables:1}]};
 if(m.command==='rhymesBatch')result=a.words.map(word=>({query:word,perfect:word==='glow'?[{word:'flow',syllables:1}]:word==='flow'?[{word:'glow',syllables:1}]:[],near:[],phrases:[],sounds:[]}));
 if(m.command==='writingLinks'){
  for(const change of a.changes){
   if(change.takeId){
    const t=p.takes.find(t=>t.id===change.takeId);
    t.assignedWritingId=change.linked?a.writingId:null;
    if(change.linked)state.writings.find(w=>w.id===a.writingId).originalBpm??=t.recordedBpm||p.bpm;
    continue;
   }
   const song=songs.find(item=>item.id===change.projectId);song.writingId=change.linked?a.writingId:null;
   if(song.id===p.id)p.writingId=song.writingId;
  }
 }
 if(m.command==='youtubeImport'){
  receive({data:{type:'error',id:m.id,message:'Preview only. Open First Draft on Windows to add a beat.'}});return;
 }
 if(m.command==='stashPreview')result={url:'blob:preview',start:0,end:8};
 if(m.command==='stashAudio')result={url:'blob:voice'};
 if(m.command==='stash'){
  let duplicate=false,entryId=a.entryId;
  if(a.action!=='list'){
   const before=structuredClone(savedLines);
   if(a.action==='save'){
    const existing=savedLines.find(e=>e.text===a.text);
    duplicate=!!existing;entryId=existing?.id||crypto.randomUUID();
    savedLines=[existing||{...a,id:entryId,pinned:false},...savedLines.filter(x=>x!==existing)];
    if(a.voice)savedLines[0].voices=[{...a.voice,id:crypto.randomUUID()},...(savedLines[0].voices||[])];
   }
   if(a.action==='removeVoice'){
    const row=savedLines.find(e=>e.id===entryId);
    row.voices=row.voices.filter(v=>v.id!==a.voiceId);
   }
   if(a.action==='pin')savedLines.find(e=>e.id===entryId).pinned=a.pinned;
   if(a.action==='remove')savedLines=savedLines.filter(e=>e.id!==entryId);
   if(a.action==='undo')savedLines=previousStash;
   previousStash=before;serial++;
   state.stashCount=savedLines.length;state.stashRevision=String(serial);
  }
  receive({data:{type:'result',id:m.id,result:{entries:structuredClone(savedLines),duplicate,entryId,revision:String(serial)}}});return;
 }
 if(m.command==='writingTempo')state.writings.find(w=>w.id===a.id).originalBpm=a.bpm;
 if(m.command==='writing'){
  const note=state.writings.find(w=>w.id===a.id);
  Object.assign(note,a,{originalBpm:note.originalBpm});result=structuredClone(note);
 }
 if(m.command==='writingAppearance')Object.assign(state.settings,{writingFontSize:a.fontSize,writingLineHeight:a.lineHeight,writingPageAlignment:a.pageAlignment,lyricFontFamily:a.fontFamily,lyricPageTheme:a.pageTheme,lyricRuled:a.ruled,lyricMarginGuide:a.marginGuide});
 if(m.command==='restoreWritingRevision'){const n=state.writings.find(w=>w.id===a.id),r=n.revisions.find(x=>x.id===a.revisionId);if(r){n.text=r.text;n.lines=structuredClone(r.lines||[]);}}
 if(m.command==='newWriting'){const n={id:'note'+Date.now(),title:'Untitled writing',text:'',updated:new Date().toISOString()};state.writings.unshift(n);state.writingTakeId=null;p.writingId=n.id;p.lyricsVisible=true;if(state.mode!=='record'){state.mode='write';playing=false;}result=n.id;}
 if(m.command==='hearVocals')state.hearVocals=a.enabled;
 if(m.command==='recordBegin'){loopRecording=!!a.loopTakes;const punchedIn=playing&&!a.retry;if(pausedAt!=null){p.anchor=pausedAt;p.loop=false;pausedAt=null;}recordAt=Date.now();recordId='take'+recordAt;if(punchedIn){position+=(recordAt-lastTick)/1000;p.anchor=position;p.loop=false;}else position=p.anchor;lastTick=recordAt;playing=true;playKind=state.hearVocals?'song':'beat';receive({data:{type:'capture',take:{id:recordId,anchor:p.anchor},attempt:a.attempt,punchedIn}});}
 if(['recordEnd','stop','blur'].includes(m.command)&&recordAt){const duration=(Date.now()-recordAt)/1000;p.takes.unshift({id:recordId,name:'New recorded take',anchor:p.anchor,start:p.anchor,duration,trimStart:0,trimEnd:duration,peaks,gain:1,included:true,writingId:p.writingId,words:a.words||note.text});state.currentTake=recordId;if(state.settings.autoTakeDrafts)takeDraft(p.takes[0]);recordAt=0;playing=m.command==='recordEnd'&&state.settings.replayAfterRecording!==false;playKind='song';position=p.anchor;receive({data:{type:'takeSaved'}});}
 if(m.command==='audition'){
  const t=p.takes.find(t=>t.id===a.id),repeat=!!a.loop;
  if(repeat&&playing&&playKind==='take'&&takeLoop&&state.currentTake===a.id){playing=false;takeLoop=null;}
  else{
   state.currentTake=state.writingTakeId=a.id;if(t.assignedWritingId)p.lyricsVisible=true;else if(state.settings.autoTakeDrafts)takeDraft(t);
   const start=Math.max(0,t.start+t.trimStart),end=Math.min(p.duration,t.start+t.trimEnd);
   takeLoop=repeat?{start,end}:null;
   position=!repeat&&Number.isFinite(a.position)?Math.max(start,Math.min(end-.001,a.position)):start;
   playing=true;playKind='take';lastTick=Date.now();
  }
 }
 if(m.command==='stop')playing=false;
 if(['stop','mode','seek','restart','audition'].includes(m.command)||m.command==='project'&&('anchor'in a||'loop'in a))pausedAt=null;
 if(m.command==='seek'){position=Math.max(0,Math.min(p.duration-.001,a.position));lastTick=Date.now();playing=true;playKind='timeline';p.loop=false;}
 if(m.command==='restart'){p.anchor=0;p.viewStart=0;p.loop=false;position=0;lastTick=Date.now();playing=true;playKind='timeline';}
 if(m.command==='play'||m.command==='tapSpace'){
  if(playing){pausedAt=m.command==='play'?position:null;playing=false;}
  else{if(pausedAt==null)playKind='timeline';position=pausedAt??p.anchor;pausedAt=null;playing=true;lastTick=Date.now();}
 }
 if(m.command==='appearance')Object.assign(state.settings,a);
 if(m.command==='devices'){Object.assign(state.settings,a);playing=false;pausedAt=null;}
 if(m.command==='openTakeWriting'){const t=p.takes.find(t=>t.id===a.id);let n=state.writings.find(w=>w.id===(t.assignedWritingId??t.draftWritingId));if(!n){n={id:'draft'+t.id,title:t.name+' — lyrics',text:t.words||'',updated:new Date().toISOString()};state.writings.unshift(n);t.draftWritingId=n.id;}state.writingTakeId=t.id;p.lyricsVisible=true;if(state.mode!=='record'){p.writingId=n.id;state.currentTake=t.id;state.mode='write';playing=true;playKind='writing';position=t.start+t.trimStart;}result=n.id;}
 if(m.command==='selectWriting'){p.writingId=a.id;state.writingTakeId=p.takes.find(t=>t.draftWritingId===a.id)?.id;playing=false;}
 if(m.command==='focusWritingTake'){state.writingTakeId=a.id;state.currentTake=a.id;playing=true;playKind='writing';const t=p.takes.find(t=>t.id===a.id);position=t.start+t.trimStart;}
 if(m.command==='writingPlay'){playing=!playing;playKind='writing';const t=p.takes.find(t=>t.id===state.writingTakeId);if(t)position=t.start+t.trimStart;}
 if(m.command==='writingPlayback'){if('withBeat'in a)state.writingWithBeat=a.withBeat;if('loop'in a)state.writingLoop=a.loop;}

 if(m.command==='duplicateTake'){const original=p.takes.find(t=>t.id===a.id);let number=Number(original.name.match(/^Take (\d+)/)?.[1]||p.takes.length)+1;while(p.takes.some(t=>Number(t.name.match(/^Take (\d+)/)?.[1])===number))number++;const copy={...structuredClone(original),id:'duplicate'+Date.now(),name:'Take '+String(number).padStart(2,'0'),included:false,draftWritingId:null};p.takes.splice(p.takes.indexOf(original)+1,0,copy);previous={...structuredClone(copy),deleted:true};state.undo=true;state.currentTake=copy.id;const draft=takeDraft(copy),source=state.writings.find(w=>w.id===original.draftWritingId);if(source){draft.text=source.text;draft.syllables=structuredClone(source.syllables||[]);}p.filter='all';p.search='';playing=false;result={id:copy.id,name:copy.name};}
 if(m.command==='waveform'){result={projectId:p.id,start:a.start,end:a.end,beat:peaks.slice(0,a.count),beatSpectrum:btoa(String.fromCharCode(...peaks.slice(0,a.count).flatMap((v,i)=>[200,Math.round(v*255),Math.round(70+65*Math.sin(i*.13))]))),beatRms:peaks.slice(0,a.count).map(v=>v*.5),takes:p.takes.filter(t=>a.takeIds.includes(t.id)).map(t=>({id:t.id,start:Math.max(a.start,t.start+t.trimStart),end:Math.min(a.end,t.start+t.trimEnd),peaks}))};}
 if(m.command==='reorder'){const t=p.takes.find(t=>t.id===a.id);p.takes=p.takes.filter(x=>x!==t);p.takes.splice(Math.max(0,p.takes.findIndex(x=>x.id===a.before)),0,t);}
 if(!['checkTiming','previewTakeTiming','stopTimingPreview','diagnostics','checkFiles','diagnosticMarker','clientLog','saveReport','copyReport','openReports','recordBegin','viewport','waveform','seek','tapSpace','play','monitor'].includes(m.command))push();receive?.({data:{type:'result',id:m.id,result}});
 },10);
}};
setInterval(()=>{const now=Date.now();if(playing)position+=(now-lastTick)/1000;lastTick=now;
 if((!playing&&pausedAt==null)||playKind!=='take')takeLoop=null;
 if(takeLoop&&position>=takeLoop.end)position=takeLoop.start+(position-takeLoop.start)%(takeLoop.end-takeLoop.start);
 const t=playKind==='writing'?p.takes.find(t=>t.id===state.writingTakeId):null;if(playKind==='comparison'&&state.comparison&&position>=state.comparison.end)position=state.comparison.start;if(t&&position>=t.start+t.trimEnd){if(state.writingLoop)position=t.start+t.trimStart;else playing=false;}receive?.({data:{type:'transport',playing,pausedAt,playKind,takeLoop,playingTakeId:state.currentTake,recording:!!recordAt,loopRecording:!!recordAt&&loopRecording,position:recordAt?p.anchor+(Date.now()-recordAt)/1000:position,meter:0,inputReady:true,outputReady:true}});},50);
})();`;
const server=http.createServer((req,res)=>{
 const url=new URL(req.url,'http://localhost');
 if(url.pathname==='/fixture.js'){res.setHeader('Content-Type','text/javascript');res.end(adapter);return;}
 const name=url.pathname==='/'?'index.html':url.pathname.slice(1);
 if(!/^fonts\/(?:inter\.css|inter-[a-z-]+-wght-(?:normal|italic)\.woff2)$/.test(name)&&!/^home\/logos\/(?:2[3-9]|[3-6]\d|7[0-3])-(dark|light)\.svg$/.test(name)&&!['voice-stash.js','stash-model.js','stash.js','stash.css','beat-styles.js','diagnostics.js','studio-settings.js','record-timeline.js','studio.css','writing-manager.js','home/studio-mark.svg','primary-navigation.js','project-tools.js','studio-home.js','studio-home.css','library.js','library-model.js','library-views.js','library-art.js','library.css','index.html','style.css','app.js','space-gesture.js','timeline-view.js','lyrics-model.js','lyrics-ui.js','writing-model.js','writing-editor.js','workflow-model.js','features.js','appearance.js','appearance-model.js','waveform-view.js','themes.css','icon.png','record-tools.js','creative-hubs.js'].includes(name)){res.writeHead(404);res.end();return;}
 let content=fs.readFileSync(path.join(root,'ui',name));
 if(name==='index.html')content=content.toString().replace('<script src="app.js','<script src="fixture.js"></script><script src="app.js');
 res.setHeader('Content-Type',name.endsWith('.woff2')?'font/woff2':name.endsWith('.html')?'text/html':name.endsWith('.css')?'text/css':name.endsWith('.svg')?'image/svg+xml':name.endsWith('.png')?'image/png':'text/javascript');res.end(content);
}).listen(Number(process.env.FIRST_DRAFT_PREVIEW_PORT??8767),'localhost',()=>console.log('Isolated UI fixture: http://localhost:'+server.address().port));
