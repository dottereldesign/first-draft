'use strict';
(()=>{
 const dialog=$('settingsDialog'),content=dialog.querySelector('.settingsContent');
 const navigation=[...dialog.querySelectorAll('[data-settings]')],pages=[...dialog.querySelectorAll('[data-page]')];
 const diagnosticPages=['overview','activity','flow','report'];
 const names={recordBegin:'Start recording',recordEnd:'Finish recording',takeSaved:'Prepare & save take',librarySave:'Save library',waveform:'Detailed waveform',serialize:'Prepare interface data',tapSpace:'Tap Space',project:'Update project',remoteStart:'Start First Draft Pocket',viewport:'Move timeline',take:'Edit take',writing:'Save writing','audio-input':'Microphone','audio-output':'Audio output','interface-error':'Interface','webview-failure':'Window engine',record:'Record',write:'Write',library:'Library',studioHome:'Home',recording:'During recording'};
 const codes={flag:'Flagged here',timingWarning:'Audio timing interrupted',pageError:'Interface error',rejection:'Action failed',frameGap:'Playback frame gap',longTask:'Interface stalled','0x80070490':'Device missing','0x88890004':'Device disconnected','0x80070005':'Access denied',crash:'Window failure',inputGap:'Microphone gap',outputGap:'Playback interruption',timestamp:'Unreliable device clock',recovery:'Library recovery'};
 const duration=n=>!n?'—':n>=1000?(n/1000).toFixed(2)+' s':(n>=10?Math.round(n):n.toFixed(1))+' ms';
 const onOff=value=>value?'On':'Off';
 const age=seconds=>Math.floor(seconds/3600)+'h '+Math.floor(seconds%3600/60)+'m';
 const localTime=t=>new Date(t).toLocaleTimeString([],{hour12:false,hour:'2-digit',minute:'2-digit',second:'2-digit'});
 const label=stage=>names[stage]??stage.replace(/([a-z])([A-Z])/g,'$1 $2').replace(/^./,c=>c.toUpperCase());
 let page='audio',snapshot=null,poll=null,loading=false,paused=false;
 const head=dialog.querySelector('.studioDialogHead'),lane=$('beatLane');
 let drag=null,position=null;
 function place(x,y){
  const left=Math.max(0,Math.min(x,innerWidth-dialog.offsetWidth));
  const top=Math.max(0,Math.min(y,innerHeight-dialog.offsetHeight));
  Object.assign(dialog.style,{margin:'0',left:left+'px',top:top+'px'});
 }
 head.addEventListener('pointerdown',e=>{
  if(!e.isPrimary||e.button!==0||e.target.closest('button'))return;
  const rect=dialog.getBoundingClientRect();
  drag={id:e.pointerId,x:e.clientX-rect.left,y:e.clientY-rect.top};
  head.setPointerCapture(e.pointerId);
 });
 head.addEventListener('pointermove',e=>{
  if(drag?.id!==e.pointerId)return;
  place(e.clientX-drag.x,e.clientY-drag.y);
  if(!dialog.classList.contains('liveWave'))position={x:dialog.offsetLeft,y:dialog.offsetTop};
 });
 head.addEventListener('lostpointercapture',()=>{drag=null;});
 $('wavePlay').onclick=()=>send('play');
 function layoutSettings(){
  if(!dialog.open)return;
  const rect=lane.getBoundingClientRect();
  const live=page==='waveform'&&state?.mode==='record'&&project&&rect.width>0&&rect.height>0;
  dialog.classList.toggle('liveWave',!!live);
  $('wavePlay').hidden=!live;
  $('beatPreview').hidden=!!live;
  if(live){
   for(const edge of ['left','right','top','bottom'])dialog.style.setProperty('--wave-'+edge,Math.round(rect[edge])+'px');
   const above=innerHeight-rect.bottom<315&&rect.top>innerHeight-rect.bottom;
   const room=above?rect.top:innerHeight-rect.bottom;
   dialog.style.height=Math.min(480,Math.max(215,room-22))+'px';
   place((innerWidth-dialog.offsetWidth)/2,above?rect.top-dialog.offsetHeight-14:rect.bottom+14);
   renderTransport();
  }else{
   Object.assign(dialog.style,{height:'',left:'',top:'',margin:''});
   if(position)place(position.x,position.y);
  }
 }
 const laneObserver=new ResizeObserver(layoutSettings);
 window.addEventListener('resize',layoutSettings);
 dialog.addEventListener('close',()=>{
  laneObserver.disconnect();drag=position=null;
  dialog.classList.remove('liveWave');
  $('wavePlay').hidden=true;
  Object.assign(dialog.style,{height:'',left:'',top:'',margin:''});
 });
 function status(message='',error=false){
  const box=$('diagnosticStatus');box.hidden=!message;box.textContent=message;box.classList.toggle('error',error);
 }
 function showPage(value){
  if(value!=='audio')cancelCheck();
  page=value;clearTimeout(poll);status();
  for(const button of navigation){
   if(button.dataset.settings===value)button.setAttribute('aria-current','page');
   else button.removeAttribute('aria-current');
  }
  for(const section of pages)section.hidden=section.dataset.page!==page;
  laneObserver.disconnect();
  if(value==='waveform')laneObserver.observe(lane);
  layoutSettings();
  window.BeatStyles?.settingsPage(value==='waveform');
  const active=diagnosticPages.includes(value);
  $('refreshDiagnostics').hidden=$('diagnosticFreshness').hidden=!active;
  content.scrollTop=0;
  if(active){if(snapshot)render();refresh(true);}
 }
 function schedule(){
  clearTimeout(poll);
  if(dialog.open&&diagnosticPages.includes(page)&&page!=='report'&&!(page==='activity'&&paused)){
   poll=setTimeout(()=>refresh(),2000);
  }
 }
 async function refresh(force=false,checkFiles=false){
  if(loading||!dialog.open||!diagnosticPages.includes(page))return;
  loading=true;$('refreshDiagnostics').disabled=$('checkFiles').disabled=true;
  if(checkFiles)text('checkFiles','Checking…');
  try{
   const next=await request(checkFiles?'checkFiles':'diagnostics',{refresh:force});
   if(!next?.trace)throw new Error('Diagnostics are unavailable. Reopen First Draft from the local shortcut.');
   snapshot=next;
   if(dialog.open&&diagnosticPages.includes(page)){
    if($('diagnosticStatus').classList.contains('error'))status();
    render();
   }
  }catch(error){status(error.message,true);}
  finally{loading=false;$('refreshDiagnostics').disabled=$('checkFiles').disabled=false;text('checkFiles','Check files');schedule();}
 }
 function facts(id,values){
  const rows=values.map(([key,value,bad])=>{
   const row=el('div','studioFact');
   row.append(el('span',null,key),el('strong',bad?'issueText':null,String(value??'—')));return row;
  });
  $(id).replaceChildren(...rows);
 }
 function tile(key,value,description,bad=false){
  const item=el('div','healthTile'+(bad?' attention':''));
  item.append(el('span',null,key),el('strong',null,value),el('small',null,description));return item;
 }
 function operations(trace){
  const metrics=trace.metrics.slice(0,5);
  const host=$('slowOperations');host.replaceChildren();
  if(!metrics.length){host.append(el('p',null,'Use the app to collect timings.'));return;}
  const headings=el('div','operationRow heading');
  for(const title of ['Operation','Runs','95th percentile','Peak','Queue peak'])headings.append(el('span',null,title));
  host.append(headings);
  for(const m of metrics){
   const row=el('div','operationRow');
   const name=el('span',null,label(m.stage)),bar=el('i');
   bar.style.width=Math.max(1,100*m.maxMs/Math.max(1,metrics[0].maxMs))+'%';name.append(bar);
   row.append(name,el('span',null,m.count),el('span',null,duration(m.p95Ms)),el('span',m.maxMs>=250?'issueText':null,duration(m.maxMs)),el('span',null,duration(m.maxWaitMs)));
   host.append(row);
  }
 }
 function renderHistory(data,ui){
  const target=$('timingHistory'),now=Math.floor(Date.now()/1000);
  const samples=new Map((ui.recent??[]).map(h=>[h.second,h]));
  const marked=new Set((data.flags??[]).map(f=>Math.floor(new Date(f.at).getTime()/1000)));
  let maximum=0;
  const fragment=document.createDocumentFragment();
  for(let time=now-59;time<=now;time++){
   const h=samples.get(time),ms=h?Math.max(h.frameMs,h.paintMs,h.taskMs):0;
   maximum=Math.max(maximum,ms);
   const bar=el('div','historyBar');
   bar.classList.toggle('slow',ms>=50);bar.classList.toggle('flagged',marked.has(time));
   bar.style.setProperty('--height',Math.min(100,ms)+'%');
   bar.title=localTime(time*1000)+(h?' · Frame '+duration(h.frameMs)+' · Paint '+duration(h.paintMs)+' · UI task '+duration(h.taskMs):' · No samples')+(marked.has(time)?' · Flagged':'');
   fragment.append(bar);
  }
  text('historyDetail',maximum?'Peak '+duration(maximum):'Play a track to collect timings');
  target.setAttribute('aria-label','Peak frame, paint or UI task in the last minute · '+duration(maximum));
  target.replaceChildren(fragment);
 }
 function renderOverview(data,ui){
  const {trace,machine,session,storage}=data,a=data.audio??{};
  const attention=[];
  if(!a.inputReady||!a.outputReady)attention.push('Choose available audio devices before recording.');
  if(a.lastWriteInterrupted)attention.push('The last audio write was interrupted.');
  if(a.lastDurationMismatch)attention.push('Last take length differs from the time spent recording. Check the saved audio.');
  if(storage.freeMB!=null&&storage.freeMB<512)attention.push('Your library drive has less than 512 MB free.');
  if(storage.pending>(storage.pendingWithoutWav??0)&&!session.recording&&!session.ending)attention.push('Check pending recordings in Data flow.');
  if(storage.pendingWithoutWav>0)attention.push('Recovery entries without audio · '+storage.pendingWithoutWav+'. See Data flow.');
  if(data.fileCheck?.unavailable)attention.push('Last file check · '+data.fileCheck.unavailable+' unavailable.');
  if(a.inputGaps||a.outputGaps)attention.push('Audio gaps detected. Check the activity log.');
  text('studioSummary','This session · '+age(trace.seconds)+' · '+trace.errors+(trace.errors===1?' error · ':' errors · ')+trace.slow+(trace.slow===1?' slow event · ':' slow events · ')+trace.markers+' flagged');
  text('studioAttention',attention.join(' '));
  renderHistory(data,ui);
  $('healthTiles').replaceChildren(
   tile('Microphone',a.inputReady?'Ready':'Offline',a.inputReady?a.inputRate/1000+' kHz':'Open Audio devices',!a.inputReady),
   tile('Output',a.outputReady?'Ready':'Offline',a.outputReady?a.outputRate/1000+' kHz':'Open Audio devices',!a.outputReady),
   tile('Playback',ui.fps?ui.fps+' fps':'—',ui.frames?'Last '+Math.min(240,ui.frames)+' frames':'Play to measure'),
   tile('App CPU',machine.cpuPercent==null?'—':machine.cpuPercent+'%',machine.workingMB+' MB in use'));
  facts('audioFacts',[
   ['Last take · audio / elapsed',duration(a.lastTakeAudioMs)+' / '+duration(a.lastTakeElapsedMs),a.lastDurationMismatch],
   ['Mic frames / device ticks per second',(a.deliveredHz||'—')+' / '+(a.deviceCounterHz||'—')],
   ['Playback clock corrections',a.clockCorrections??0],['Last clock shift',(a.lastClockShiftMs??0)+' ms'],
   ['Output queue',duration(a.latencyMs)],['Input / output gaps',(a.inputGaps??0)+' / '+(a.outputGaps??0),a.inputGaps||a.outputGaps],
   ['Clock resets / bad stamps',(a.clockResets??0)+' / '+(a.invalidTimestamps??0)],['Silent frames inserted',a.recoveredFrames],
   ['Write queue / peak',(a.writeQueue??0)+' / '+(a.peakQueue??0)],['Last punch buffered',duration(a.lastLeadMs)],['Takes with warnings',session.warnings,session.warnings>0]
  ]);
  facts('renderFacts',[
   ['Frame time · p95',duration(ui.frameP95)],['Gaps over 50 ms',ui.frameGaps,ui.frameGaps>0],
   ['Timeline paint · p95',duration(ui.paintP95)],['UI request · p95',duration(ui.bridgeP95)],['Longest UI task',duration(ui.longestTask),ui.longestTask>200],
   ['Hold → capture',duration(ui.holdToCapture)],['Release → saved',duration(ui.releaseToSaved)]
  ]);
  operations(trace);
 }
 function renderActivity(data){
  const filter=$('activityFilter').value;
  const list=filter==='history'?data.history:filter==='issues'?data.trace.issues.filter(x=>x.kind!=='marker'):filter==='marker'?data.trace.issues.filter(x=>x.kind==='marker'):data.trace.events;
  const target=$('studioEvents');target.replaceChildren();
  if(!list.length){target.append(el('p',null,filter==='marker'?'Press F8 when you notice a problem. You can keep recording.':'No matching events.'));return;}
  for(const item of list){
   const row=el('div','eventRow'),time=el('time',null,(filter==='history'?new Date(item.at).toLocaleDateString()+' ':'')+localTime(item.at));
   time.dateTime=item.at;time.title=new Date(item.at).toLocaleString();
   const detail=el('span');detail.append(el('strong',null,label(item.stage)));
   let note=codes[item.code]??(item.code.startsWith('0x')?item.code:'');
   if(item.count>1)note+=(note?' · ':'')+item.count+' occurrences';
   if(item.location)note+=(note?' · ':'')+item.location;
   if(Number.isFinite(item.songSeconds))note+=(note?' · ':'')+'Song '+fmt(item.songSeconds,true);
   if(item.waitMs>1)note+=(note?' · ':'')+'Queued '+duration(item.waitMs);
   if(note)detail.append(el('small',null,note));
   row.append(time,el('span','eventType '+item.kind,item.kind==='action'?'Action':item.kind==='marker'?'Flag':label(item.kind)),detail,el('span',null,duration(item.ms)));
   target.append(row);
  }
 }
 function renderFlow({audio,library,session,storage,connections,trace,machine,fileCheck,build}){
  const a=audio??{};
  const stages=[
   ['Mic',a.inputReady?(a.inputRate/1000)+' kHz':'Offline'],
   ['Capture',session.recording?'Recording':a.recentArmed?'10 s memory':'Standby'],
   ['WAV',(a.writeQueue??0)+' queued'],
   ['Library',library.takes+' takes'],
   ['Playback',session.playing?label(session.source):session.included+' in song']
  ];
  $('signalPath').replaceChildren(...stages.map(([name,value])=>{const stage=el('div');stage.append(el('strong',null,name),el('span',null,value));return stage;}));
  facts('libraryFacts',[['Projects',library.projects],['Takes / Trash',library.takes+' / '+library.trash],['Writings / versions',library.writings+' / '+library.revisions],['Inspo',library.references],['Pending journals',storage.pending],['Library format','v'+library.format]]);
  facts('storageFacts',[['Drive free',storage.freeMB==null?'—':(storage.freeMB/1024).toFixed(1)+' GB'],['Index / backup',(storage.indexKB??'—')+' / '+(storage.backupKB??'—')+' KB'],['Audio cache',machine.cacheMB+' MB'],['Managed memory',machine.managedMB+' MB'],['Largest UI message',(trace.largestPayload/1000).toFixed(1)+'k chars'],['App → UI over 2 KB',(trace.characters/1000000).toFixed(2)+'M chars'],['Pending UI requests',requests.size],['Build',build]]);
  const missing=storage.pendingWithoutWav??0;
  text('pendingStatus',missing?'Recovery entries without a matching WAV · '+missing+'. These entries only contain metadata. If you expected audio here, check your backups.':'');
  $('pendingStatus').classList.toggle('issueText',missing>0);
  const size=bytes=>bytes>=1073741824?(bytes/1073741824).toFixed(2)+' GB':(bytes/1048576).toFixed(1)+' MB';
  text('fileCheckSummary',fileCheck?'Checked '+new Date(fileCheck.at).toLocaleString()+' · '+fileCheck.count+' files · '+size(fileCheck.bytes)+' · '+fileCheck.unavailable+' unavailable':'Check for missing, empty or inaccessible media. This reads file sizes only.');
  $('fileCheckSummary').classList.toggle('issueText',!!fileCheck?.unavailable);
  facts('fileGroups',(fileCheck?.groups??[]).map(g=>[g.kind+' · '+g.count,size(g.bytes)+(g.unavailable?' · '+g.unavailable+' unavailable':''),g.unavailable>0]));
  facts('connectionFacts',[['Lyric or song share',onOff(connections.phoneShare)],['First Draft Pocket',onOff(connections.pocketStudio)],['Connected phones / uploads',connections.clients+' / '+connections.uploads],['Phone controls playback',onOff(connections.remoteTransport)],['Internet fallback setting',onOff(connections.internetFallback)]]);
 }
 function preview(){
  if($('previewReport').open&&snapshot)$('reportJson').textContent=JSON.stringify({note:$('issueNote').value.trim(),ui:window.StudioDiagnostics.snapshot(),snapshot},(k,v)=>typeof v==='number'?Math.round(v*100)/100:v,2);
 }
 function render(){
  if(!snapshot)return;
  text('diagnosticFreshness',(page==='activity'&&paused?'Paused · ':'Updated ')+localTime(snapshot.capturedAt));
  if(page==='overview')renderOverview(snapshot,window.StudioDiagnostics.snapshot());
  if(page==='activity')renderActivity(snapshot);
  if(page==='flow')renderFlow(snapshot);
  if(page==='report'){
   const flag=snapshot.flags?.[0];
   text('lastFlag',flag?'Last flag · '+localTime(flag.at)+' · '+label(flag.stage)+(Number.isFinite(flag.songSeconds)?' at '+fmt(flag.songSeconds,true):'')+' · Timing and audio readings captured.':'');
   preview();
  }
 }
 async function mark(){
  try{
   await request('diagnosticMarker',{ui:window.StudioDiagnostics.snapshot()});
   if(dialog.open){status('Flagged at '+localTime(Date.now())+' · Add a note in Share a report.');await refresh();}
   else toast('Moment flagged · Settings → Command Centre');
  }catch(error){if(dialog.open)status(error.message,true);else toast(error.message,true);}
 }
 async function deliver(action){
  $('saveReport').disabled=$('copyReport').disabled=true;
  try{
   const result=await request(action,{note:$('issueNote').value,ui:window.StudioDiagnostics.snapshot(),refresh:true});
   text('reportStatus',action==='copyReport'?'Copied. Paste the report into chat.':'Saved in Reports as '+result.filename);
  }catch(error){text('reportStatus',error.message);}
  finally{$('saveReport').disabled=$('copyReport').disabled=false;}
 }
 function openSettings(value='audio'){
  if(held||transport.recording){toast('Release to save first. F8 flags a problem while recording.');return;}
  clearProposal();beginDeviceChoice();const prefs=state?.settings??{};
  $('autoTakeDrafts').checked=!!prefs.autoTakeDrafts;
  $('replayAfterRecording').checked=prefs.replayAfterRecording!==false;
  $('recordHoldMs').value=String(prefs.recordHoldMs??200);
  text('recordPrefStatus','');text('reportStatus','');paused=false;
  $('pauseEvents').setAttribute('aria-pressed','false');text('pauseEvents','Pause feed');
  show('settingsDialog');showPage(value);
 }
 window.openStudioSettings=openSettings;
 $('settingsButton').onclick=()=>openSettings();
 for(const button of navigation)button.onclick=()=>showPage(button.dataset.settings);
 for(const link of dialog.querySelectorAll('[data-go]'))link.onclick=()=>showPage(link.dataset.go);
 $('refreshDiagnostics').onclick=()=>refresh(true);
 $('checkFiles').onclick=()=>refresh(true,true);
 $('activityFilter').onchange=render;
 $('pauseEvents').onclick=()=>{
  paused=!paused;clearTimeout(poll);$('pauseEvents').setAttribute('aria-pressed',String(paused));
  text('pauseEvents',paused?'Resume feed':'Pause feed');if(!paused)refresh();else render();
 };
 $('markProblem').onclick=mark;
 document.addEventListener('keydown',event=>{
  if(event.key==='F8'&&!event.repeat&&!event.altKey&&!event.ctrlKey&&!event.metaKey){event.preventDefault();mark();}
 });
 $('copyReport').onclick=()=>deliver('copyReport');
 $('saveReport').onclick=()=>deliver('saveReport');
 $('previewReport').ontoggle=preview;$('issueNote').oninput=preview;
 for(const [id,action] of [['openReports','openReports'],['openLogs','openLogs'],['revealData','openLibrary'],['revealHistory','openLogs']]){
  $(id).onclick=()=>request(action).catch(error=>status(error.message,true));
 }
 $('useDefaultDevices').onclick=async()=>{
  if(!await changeDevices(true))return;
  const {defaultInput,defaultOutput}=state?.devices??{};
  if(!defaultInput||!defaultOutput){status('Windows needs both a microphone and a playback device.',true);return;}
  status();deviceDraft.choose('inputId',defaultInput);deviceDraft.choose('outputId',defaultOutput);
  await connectSelectedDevices();
 };
 $('saveRecordPreferences').onclick=async()=>{
  $('saveRecordPreferences').disabled=true;
  try{
   await request('recordPreferences',{autoTakeDrafts:$('autoTakeDrafts').checked,replayAfterRecording:$('replayAfterRecording').checked,recordHoldMs:Number($('recordHoldMs').value)});
   text('recordPrefStatus','Saved');
  }catch(error){text('recordPrefStatus',error.message);}
  finally{$('saveRecordPreferences').disabled=false;}
 };
 const pair=()=>[state.settings.inputId??'default',state.settings.outputId??'default'].join('|');
 const direction=ms=>ms?Math.abs(ms)+' ms '+(ms>0?'earlier':'later'):'Original timing';
 let checking=false,cancelled=false,proposal=null,lastPair;
 function clearProposal(message=''){
  proposal=null;$('useTiming').hidden=true;text('timingStatus',message);
 }
 function cancelCheck(){
  if(!checking||cancelled)return;
  cancelled=true;send('cancelTimingCheck');clearProposal('Check cancelled.');renderTimingDevices();
 }
 let wasDirty=false;
 function renderTimingDevices(){
  if(!state)return;
  if(lastPair!==pair()||deviceDraft.dirty!==wasDirty){lastPair=pair();wasDirty=deviceDraft.dirty;clearProposal();}
  const disabled=deviceBusy||deviceDraft.dirty||transport.recording;
  $('useDefaultDevices').disabled=deviceBusy||transport.recording||held;
  $('monitor').disabled=checking;
  $('offsetMs').disabled=$('saveOffset').disabled=$('useTiming').disabled=disabled;
  $('checkTiming').disabled=checking?cancelled:disabled||!state.timingTools;
  text('checkTiming',checking?'Cancel check':'Check timing');
  if(deviceDraft.dirty)text('timingStatus',deviceBusy?'Connecting devices…':'Select available devices to adjust timing.');
  else if(!state.timingTools)text('timingStatus','Reopen First Draft to enable the timing check.');
 }
 window.renderTimingDevices=renderTimingDevices;
 $('timingPanel').ontoggle=()=>{if(!$('timingPanel').open)cancelCheck();};
 $('checkTiming').onclick=async()=>{
  if(checking){cancelCheck();return;}
  if(transport.playing){clearProposal('Stop playback before checking timing.');return;}
  if($('monitor').checked){clearProposal('Turn off live microphone monitoring first.');return;}
  cancelled=false;checking=deviceBusy=true;renderDeviceControls();
  clearProposal('Listening for four chirps…');
  try{
   const result=await request('checkTiming',{pair:pair()});
   if(cancelled||result.cancelled||result.pair!==pair()){clearProposal('Check cancelled.');return;}
   if(!result.reliable){
    clearProposal(result.matches===4?'Timing varied across the four chirps. Try again with wired headphones. No changes saved.':
     'Could not hear all four chirps clearly. Move the earcup closer to your mic and try again.');
    return;
   }
   const ms=Math.round(result.delayMs);
   proposal={pair:result.pair,ms};
   text('timingStatus','Four chirps matched within '+result.spreadMs.toFixed(1)+' ms. '+(ms?'Suggested correction for new takes is '+direction(ms)+'.':'No correction needed.'));
   text('useTiming',ms?'Use '+direction(ms):'Use 0 ms');$('useTiming').hidden=(state.settings.timingOffsets[pair()]??0)===ms;
  }catch(error){if(!cancelled)clearProposal(error.message);}
  finally{checking=deviceBusy=false;renderDeviceControls();}
 };
 async function saveCorrection(value){
  if(!value||value.pair!==pair()||deviceDraft.dirty||deviceBusy)return;
  deviceBusy=true;renderDeviceControls();
  try{
   await request('offset',value);$('offsetMs').value=value.ms;
   clearProposal(value.ms?'New takes will move '+direction(value.ms)+' on these devices.':'Timing correction cleared for these devices.');
  }catch(error){clearProposal(error.message);}
  finally{deviceBusy=false;renderDeviceControls();}
 }
 $('useTiming').onclick=()=>saveCorrection(proposal);
 $('offsetMs').oninput=()=>clearProposal();
 $('saveOffset').onclick=()=>{if($('offsetMs').reportValidity())saveCorrection({pair:pair(),ms:$('offsetMs').valueAsNumber});};
 dialog.addEventListener('close',()=>{cancelCheck();clearTimeout(poll);$('previewReport').open=false;});

 const panel=$('takeTiming'),offset=$('takeOffset'),takeDialog=$('takeDialog');
 let takeEdit=null,previewRequested=false,saving=false;
 function stopPreview(){
  if(previewRequested){previewRequested=false;send('stopTimingPreview');}
 }
 function previewing(){return transport.playing&&transport.playKind==='timingPreview';}
 window.renderTimingPlayback=()=>text('previewTiming',previewing()?'Stop preview':'Preview with beat');
 function renderTakeTiming(){
  const valid=offset.validity.valid,ms=offset.valueAsNumber;
  text('takeTimingStatus',valid?direction(ms):'Choose a whole number from −1000 to 1000 ms.');
  $('applyTiming').disabled=saving||!valid||ms===takeEdit.previousMs;
  $('previewTiming').disabled=saving||!valid;
  $('resetTiming').disabled=saving||ms===0;
  $('takeEarlier').disabled=saving||!valid||ms>=1000;
  $('takeLater').disabled=saving||!valid||ms<=-1000;
  offset.disabled=saving;
  window.renderTimingPlayback();
 }
 window.showTakeTiming=take=>{
  panel.hidden=!state.timingTools||take.deleted||state.mode!=='record'||project?.id!==take.projectId;
  panel.open=false;
  takeEdit={id:take.id,projectId:take.projectId,previousMs:take.timingCorrectionMs??0};
  offset.value=takeEdit.previousMs;renderTakeTiming();
 };
 function setTiming(ms){
  stopPreview();offset.value=Math.min(1000,Math.max(-1000,ms));renderTakeTiming();
 }
 offset.oninput=()=>{stopPreview();renderTakeTiming();};
 $('takeEarlier').onclick=()=>setTiming(offset.valueAsNumber+10);
 $('takeLater').onclick=()=>setTiming(offset.valueAsNumber-10);
 $('resetTiming').onclick=()=>setTiming(0);
 $('previewTiming').onclick=async()=>{
  if(previewing()){stopPreview();return;}
  previewRequested=true;
  try{await request('previewTakeTiming',{...takeEdit,ms:offset.valueAsNumber});}
  catch(error){previewRequested=false;text('takeTimingStatus',error.message);}
 };
 $('applyTiming').onclick=async()=>{
  const edit=takeEdit;saving=true;renderTakeTiming();
  try{
   await request('saveTakeTiming',{...edit,ms:offset.valueAsNumber});
   if(edit===takeEdit){previewRequested=false;takeDialog.close();}
   toast('Timing saved for this take. Ctrl+Z to undo.');
  }catch(error){text('takeTimingStatus',error.message);}
  finally{saving=false;renderTakeTiming();}
 };
 panel.ontoggle=()=>{if(!panel.open)stopPreview();};
 takeDialog.addEventListener('close',stopPreview);
})();
