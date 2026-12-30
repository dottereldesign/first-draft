'use strict';
const $=id=>document.getElementById(id);
let state=null,project=null,transport={playing:false,recording:false,position:0,meter:0},held=false,recordingTake=null,selectedWords='',detailTake=null,writingId=null,saveTimer=null,emptyLyricsVisible=true,toastTimer=null,requestId=0,contextTake=null;
const requests=new Map();
const seenNotices=new Set();
const writingDrafts=new Map();
let writingSave=null,recordingAttempt=0,activeCaptureAttempt=null,finishReorderEdit=null,reorderDragging=false;
const lyricHistory=new LyricLines.History();
const writingHistory=new WritingDocument.History(200,850);
let writingTitleBeforeInput=null;
let lyricEditHint=null;
let pendingViewport=null,viewportTimer=null,viewFrame=null,trimDragging=false,finishTrimEdit=null,waveDetail=null,waveTimer=null,waveRequestKey='';
let rhymeState={word:'',tab:'perfect',data:null,origin:null,loading:false},hoveredWritingLine=null,lyricUI;
const writingEditor=new MarginWritingEditor($('writingSurface'),{
 onChange:(value,update)=>queueWriting(value,{start:update.startState.selection.main.head},writingChangeGroup(update),writingSnapshot(activeWriting(),{surface:'editor',start:update.startState.selection.main.from,end:update.startState.selection.main.to})),
 onUndo:()=>undoWriting(),
 onRedo:()=>redoWriting(),
 onWord:info=>lyricUI?.openEditorWord(info),
 onGutterAction:(action,info)=>action==='syllables'?lyricUI?.openEditorPicker(info.line,info.rect):handleWritingLineAction('play',{line:info.line}),
 onHoverLine:info=>showWritingLineActions(info),
 onLineAction:(action,info)=>handleWritingLineAction(action,info)
});
lyricUI=new LyricUI({editor:writingEditor,onTargets:setLineTarget,canEdit:()=>!transport.recording,onLookup:async (word,provider,origin)=>{cancelRecordingGesture();closeTakeMenu();try{await flushWriting();if(provider==='inside')await openRhymeDrawer(word,origin);else await request('rhymeLookup',{word,provider});}catch(e){toast(e.message,true);}}});
const recordWritingEditor=new MarginWritingEditor($('recordWritingSurface'),{
 onChange:(value,update)=>queueWriting(value,{start:update.startState.selection.main.head},writingChangeGroup(update),writingSnapshot(activeWriting(),{surface:'record',start:update.startState.selection.main.from,end:update.startState.selection.main.to},'record'),'record'),
 onUndo:()=>undoWriting('record'),onRedo:()=>redoWriting('record'),
 onWord:info=>lyricUI?.openEditorWord?.(info,'record'),
 onGutterAction:(action,info)=>action==='syllables'?lyricUI?.openEditorPicker?.(info.line,info.rect,'record'):handleWritingLineAction('play',{...info,surface:'record'}),
 onHoverLine:info=>showWritingLineActions(info,'record'),
 onLineAction:(action,info)=>handleWritingLineAction(action,{...info,surface:'record'}),
 onSelection:selection=>{if(state?.mode==='record'){selectedWords=selection.text;updateRecordPassageHint();renderLineAlts();}}
});
lyricUI.registerEditor?.('record',recordWritingEditor);
const fmt=(s,precise=false)=>{const scale=precise?100:1,ticks=Math.round(Math.max(0,s||0)*scale);return Math.floor(ticks/(60*scale))+':'+((ticks%(60*scale))/scale).toFixed(precise?2:0).padStart(precise?5:2,'0')};
function el(tag,cls,text){const e=document.createElement(tag);if(cls)e.className=cls;if(text!==undefined)e.textContent=text;return e}
const recordSplitHandle=el('div','recordSplitHandle');recordSplitHandle.id='recordSplitHandle';recordSplitHandle.tabIndex=0;recordSplitHandle.setAttribute('role','separator');recordSplitHandle.setAttribute('aria-orientation','vertical');recordSplitHandle.setAttribute('aria-label','Resize recording timeline and lyrics');$('recordWorkspace').insertBefore(recordSplitHandle,$('lyricsPanel'));
$('settingsButton').setAttribute('aria-label','Settings');$('settingsButton').classList.add('profileButton');$('settingsButton').innerHTML='<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="3"/><path d="m9 3 .7-1h4.6L15 3l.5 2 1.6.9 2-.5 2.3 4-.9 1.5v2.2l.9 1.5-2.3 4-2-.5-1.6.9-.5 2-.7 1H9.7L9 21l-.5-2-1.6-.9-2 .5-2.3-4 .9-1.5v-2.2l-.9-1.5 2.3-4 2 .5L8.5 5Z"/></svg><span>Settings</span>';
function text(id,value){if($(id).textContent!==value)$(id).textContent=value}
function pointerTime(e,lane,overview=false){const r=lane.getBoundingClientRect(),v=view();return Math.max(0,Math.min(project.duration,TimelineView.timeAt(e.clientX,r.left,r.width,overview?0:v.start,overview?project.duration:v.duration)));}
function seekPlayback(position){
 if(!project||transport.recording||held||trimDragging)return;
 closeTakeMenu();spaceGesture.cancel();send('seek',{projectId:project.id,position});
}
const isSpace=e=>e.code==='Space'||e.key===' '||e.key==='Spacebar';
function toast(text,error=false){$('toast').textContent=text;$('toast').style.borderColor=error?'#986464':'';$('toast').hidden=false;clearTimeout(toastTimer);toastTimer=setTimeout(()=>$('toast').hidden=true,error?9000:5000)}
document.addEventListener('copy',event=>{if(event.target.closest?.('#writingSurface,#recordWritingSurface'))toast('Lyrics copied.');},true);
function clientLog(level,message,source='',line=0){try{window.chrome?.webview?.postMessage({command:'clientLog',args:{level,message:String(message).slice(0,4000),source,line}});}catch{}}
function expandPeaks(value){if(typeof value!=='string')return value??[];try{const bytes=Uint8Array.from(atob(value),c=>c.charCodeAt(0)),peaks=new Float32Array(bytes.length);for(let i=0;i<bytes.length;i++)peaks[i]=bytes[i]/255;return peaks;}catch{return [];}}
function hydrateProjectWaveforms(value){
 if(!value)return value;
 const existing=project?.id===value.id?new Map(project.takes.map(t=>[t.id,t])):new Map();
 value.peaks=expandPeaks(value.peaks);
 value.takes=(value.takes??[]).map(t=>{
  // Stable take references let existing buttons, trim handles and canvases
  // survive a save or an edit to a different take.
  const previous=existing.get(t.id);
  if(t.peaks==null&&previous){t.peaks=previous.peaks;t.spectrum=previous.spectrum;}
  else t.peaks=expandPeaks(t.peaks);
  return previous?Object.assign(previous,t):t;
 });
 return value;
}
let lastFault='',nextFaultAt=0;
window.addEventListener('error',e=>{
 const source=(e.filename??'').split(/[?#]/)[0].split('/').pop();
 const key=source+':'+e.lineno+':'+e.message,now=performance.now();
 if(key===lastFault&&now<nextFaultAt)return;
 lastFault=key;nextFaultAt=now+5000;
 const message=e.message+' · '+source+':'+(e.lineno??'?')+':'+(e.colno??'?');
 clientLog('error',message+' · '+(e.error?.stack??''),source,e.lineno??0);
 toast('Interface error: '+message,true);
});
window.addEventListener('unhandledrejection',e=>{clientLog('promise',e.reason?.stack??e.reason?.message??String(e.reason));toast(e.reason?.message??'The action could not finish. Please try again.',true);});
function request(command,args={}){
 if(!window.chrome?.webview)return Promise.reject(new Error('Open First Draft from its Windows desktop shortcut.'));
 const id=String(++requestId);return new Promise((resolve,reject)=>{requests.set(id,{resolve,reject,command,started:performance.now()});
  try{window.chrome.webview.postMessage({id,command,args});}catch(error){requests.delete(id);reject(error);}});
}
function send(command,args={}){return request(command,args).catch(e=>toast(e.message,true));}
function patch(values,projectId=project?.id){
 if(project&&project.id===projectId){
  Object.assign(project,values);
  if('grid' in values||'gridOffset' in values||'anchor' in values){scheduleTimeline();renderTransport();}
 }
 return send('project',{...values,projectId});
}
function editable(target){
 // Mixer sliders keep arrow-key focus, while Space still controls the studio.
 if(target?.id==='beatGain'||target?.id==='vocalGain')return false;
 return target?.closest('input,textarea,select,[contenteditable=true],dialog,[popover],#libraryButton,#youtubeButton,#themesButton,#devicesButton,.lyricPopup,.wordMenu');
}
function cancelRecordingGesture(){spaceGesture.cancel();recordingAttempt++;if(held||transport.recording){held=false;send('stop');}}
function show(id){if(typeof closeQuickPopovers==='function')closeQuickPopovers();lyricUI.close();flushWriting();cancelRecordingGesture();closeTakeMenu();$(id).showModal()}
document.querySelectorAll('[data-close]').forEach(b=>b.onclick=()=>b.closest('dialog').close());
document.querySelectorAll('dialog').forEach(d=>d.addEventListener('click',e=>{if(e.target===d){const r=d.getBoundingClientRect();if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)d.close();}}));
if(window.chrome?.webview)window.chrome.webview.addEventListener('message',event=>{
 const m=event.data;
 if(m.type==='stashChanged'){window.lyricStash?.changed(m);return;}
 if(m.type==='state'){const start=performance.now(),old=project?.id;state=m;project=hydrateProjectWaveforms(m.project);state.project=project;waveDetail=null;writingId=m.activeWritingId??null;if(old!==project?.id){recordTimeline.resetView();selectedWords='';recordingTake=null;pendingViewport=null;waveDetail=null;clearTimeout(viewportTimer);$('takes').parentElement.scrollTop=0;}if(pendingViewport&&pendingViewport.projectId===project?.id)Object.assign(project,pendingViewport.values);render();window.StudioDiagnostics?.measure('Render',performance.now()-start);
  const fresh=(m.notices??[]).filter(n=>!seenNotices.has(n));
  // A development reload can update the interface before a native restart.
  const restart='Reopen First Draft from its desktop shortcut to load the new recording controls and diagnostics.';
  if(m.settings?.timingOffsets&&m.settings.recordHoldMs==null&&!seenNotices.has(restart))fresh.unshift(restart);
  if(fresh.length){fresh.forEach(n=>seenNotices.add(n));toast(fresh.slice(0,2).join(' '),true);}
 }
 if(m.type==='transport'){
  // A development reload can receive a tick from the previous page.
  if(!state)return;
  const previous=transport,ended=previous.recording&&!m.recording;transport=m;recordTimeline.sample(m);
  if(previous.recording!==m.recording)window.lyricStash?.refresh();
  if(previous.playing!==m.playing||previous.playKind!==m.playKind)window.renderTimingPlayback?.();
  if($("rememberAudio"))$("rememberAudio").checked=!!m.recentArmed;
  if(typeof syncRecordRemoteTransport==='function')syncRecordRemoteTransport(m);
  if(ended){
   // The previous take can finish saving while the next keypress is
   // pending. Only a native end for the current hold may disarm it.
   if(held&&activeCaptureAttempt===recordingAttempt){held=false;spaceGesture.cancel();}
   recordingTake=null;activeCaptureAttempt=null;renderTakes();
  }
  const statusChanged=ended||previous.playing!==m.playing||previous.pausedAt!==m.pausedAt||previous.recording!==m.recording||previous.error!==m.error||previous.inputReady!==m.inputReady||previous.outputReady!==m.outputReady||previous.monitor!==m.monitor;
  const moving=m.playing||m.recording||previous.playing||previous.recording;
  if(previous.playing&&!m.playing&&state?.mode==='record'&&project?.zoom>=2)scheduleTimeline();
  if(statusChanged||state?.mode==='record'&&moving||state?.mode==='write'&&moving)renderTransport();
  else if(state?.mode==='record')renderMeter();
 }
 if(m.type==='takeSaved')window.StudioDiagnostics?.saved();
 if(m.type==='capture'){window.StudioDiagnostics?.captured();activeCaptureAttempt=m.attempt??recordingAttempt;recordingTake=m.take;transport.recording=true;if(project&&Number.isFinite(m.take.anchor)){project.anchor=m.take.anchor;if(m.punchedIn||m.fromPause)project.loop=false;transport.pausedAt=null;}$('takes').parentElement.scrollTop=0;renderTakes();renderTransport();}
 if(m.type==='busy'){$('status').textContent=m.message;toast(m.message);}
 if(m.type==='stemProgress'){$('status').textContent=m.message;if($('stemStatus'))$('stemStatus').textContent=m.message;}
 if(m.type==='beatImportProgress')window.updateBeatProgress?.(m.message);
 if(m.type==='notice'){toast(m.message);$('status').textContent=m.message;}
 if(m.type==='phoneShare'&&typeof updatePhoneShare==='function')updatePhoneShare(m.status);
 if(m.type==='remoteSignalAnswer'&&typeof acceptRemoteAnswer==='function')acceptRemoteAnswer(m.answer);
 if(m.type==='phoneSong'&&state?.mode==='record'&&project?.id===m.from){
  flushWriting().then(()=>request('selectProject',{id:m.id,from:m.from})).catch(error=>toast(error.message,true));
 }
 if(m.type==='remoteStatus'&&typeof updateRemoteStudioStatus==='function')updateRemoteStudioStatus(m);
 if(m.type==='remoteShare'&&typeof updateRemoteStudioShare==='function')updateRemoteStudioShare(m);
 if(m.id&&(m.type==='error'||m.type==='result'))window.StudioDiagnostics?.returned(requests.get(m.id));
 if(m.type==='error'){toast(m.message,true);$('status').textContent=m.message;if(m.id){requests.get(m.id)?.reject(new Error(m.message));requests.delete(m.id);}}
 if(m.type==='result'){requests.get(m.id)?.resolve(m.result);requests.delete(m.id);}
});
function option(value,text){const o=el('option',null,text);o.value=value;return o}
function closeTakeMenu(){$('takeMenu').hidden=true;contextTake=null;}
function showTakeMenu(e,t){
 if(transport.recording)return;contextTake=t;lyricUI.close();const menu=$('takeMenu');menu.hidden=false;
 $('menuAddLyrics').textContent=(t.assignedWritingId||t.draftWritingId)?'Edit lyrics':'Add lyrics';$('menuAddLyrics').disabled=t.deleted;
 $('menuAssignLyrics').disabled=t.deleted||!state.writings.length;
 $('menuVoiceStash').disabled=t.deleted;
 $('menuDuplicateTake').disabled=t.deleted;
 $('menuEffects').disabled=t.deleted;$('menuCompare').disabled=t.deleted||(project?.takes.filter(x=>!x.deleted).length??0)<2;
 $('menuTrashLabel').textContent=t.deleted?'Restore from trash':'Move to trash';$('menuTrashTake').classList.toggle('restore',!!t.deleted);$('menuTrashIcon').toggleAttribute('hidden',!!t.deleted);$('menuRestoreIcon').toggleAttribute('hidden',!t.deleted);
 menu.style.left=Math.max(8,Math.min(e.clientX||e.target.getBoundingClientRect().left,innerWidth-menu.offsetWidth-8))+'px';
 menu.style.top=Math.max(8,Math.min(e.clientY||e.target.getBoundingClientRect().bottom,innerHeight-menu.offsetHeight-8))+'px';
 (t.deleted?$('menuTakeDetails'):$('menuAddLyrics')).focus();
}
async function addTakeLyrics(t){if(!t||t.deleted)return;cancelRecordingGesture();closeTakeMenu();$('takeDialog').close();await flushWriting();await request('openTakeWriting',{id:t.id});editorForSurface(state.mode==='record'?'record':'editor').focus();}
document.addEventListener('pointerdown',e=>{if(!e.target.closest('#takeMenu'))closeTakeMenu();});
document.addEventListener('scroll',closeTakeMenu,true);
$('menuAddLyrics').onclick=()=>addTakeLyrics(contextTake);
$('menuVoiceStash').onclick=()=>{const t=contextTake;closeTakeMenu();if(t&&!t.deleted)window.lyricStash.stashTake(t);};
$('menuTakeDetails').onclick=()=>{const t=contextTake;closeTakeMenu();if(t)openTake(t,project.id);};
$('menuDuplicateTake').onclick=async()=>{
 const t=contextTake;closeTakeMenu();if(!t||t.deleted||transport.recording)return;
 try{await flushWriting();await flushViewport();const copy=await request('duplicateTake',{id:t.id});
  const row=document.querySelector(`.takeRow[data-id="${copy.id}"]`);if(row){const pane=$('takes').parentElement;const top=row.getBoundingClientRect().top,bottom=row.getBoundingClientRect().bottom,visibleTop=document.querySelector('.pinned').getBoundingClientRect().bottom,visibleBottom=pane.getBoundingClientRect().bottom;if(bottom>visibleBottom)pane.scrollTop+=bottom-visibleBottom+8;else if(top<visibleTop)pane.scrollTop-=visibleTop-top+8;row.querySelector('.clip')?.focus({preventScroll:true});}
  toast(copy.name+' created below '+t.name+' · unticked until you add it to the song');
 }catch(e){toast(e.message,true);}
};
$('menuTrashTake').onclick=async()=>{
 const t=contextTake;closeTakeMenu();if(!t||transport.recording)return;
 const restore=!!t.deleted;
 try{await flushWriting();await request('take',{id:t.id,deleted:!restore});toast(restore?'Take restored.':'Moved to Trash · Ctrl+Z to undo.');}
 catch(e){toast(e.message,true);}
};
$('takeMenu').onkeydown=e=>{if(e.key==='ArrowDown'||e.key==='ArrowUp'){e.preventDefault();const buttons=[...$('takeMenu').querySelectorAll('button:not(:disabled)')],direction=e.key==='ArrowDown'?1:-1;buttons[(buttons.indexOf(document.activeElement)+direction+buttons.length)%buttons.length]?.focus();}};
$('takeAddLyrics').onclick=()=>addTakeLyrics(detailTake);
$('writingPlay').onclick=()=>send('writingPlay');
$('writingBeat').onchange=()=>send('writingPlayback',{withBeat:$('writingBeat').checked});
$('writingLoop').onclick=()=>send('writingPlayback',{loop:!state.writingLoop});
function setValue(id,value){const input=$(id),next=String(value??'');if(document.activeElement!==input&&input.value!==next)input.value=next}
function render(){
 window.lyricStash?.refresh();
 if(!state)return;document.body.classList.toggle('recordView',state.mode==='record');
 document.body.classList.toggle('writeView',state.mode==='write');
 document.body.classList.toggle('writingReference',state.mode==='write'&&!!state.writingTakeId);
 if(state.mode!=='write')document.body.classList.remove('writingFocusMode');
 $('lineActions').hidden=true;window.updatePrimaryNavigation?.(state.mode);if(typeof renderAppearance==='function')renderAppearance();
 $('projectName').textContent=project?.name??'Your next idea starts here.';
 for(const heading of [$('projectName'),$('beatLabel')]){
  const canRename=project&&state.mode==='record';
  heading.tabIndex=canRename?0:-1;
  heading.title=canRename?project.name+'\nRight-click to rename instrumental':'';
 }
 $('projectMeta').textContent=project?`${fmt(project.duration)} instrumental · ${project.takes.filter(t=>!t.deleted).length} takes · ${project.takes.filter(t=>t.included&&!t.deleted).length} in song`:'Import an instrumental to get started';
 $('beatLabel').textContent=project?.name??'No instrumental';
 $('bpmButton').textContent=project?.bpm?`${project.bpmEstimated?'≈ ':''}${project.bpm} BPM`:'Set BPM';
 const estimate=project?.bpmEstimated&&project.bpm>0&&project.bpm===project.analysis?.bpm;
 const tempoRating=estimate?confidence(project.analysis.tempoConfidence):null;
 $('bpmButton').classList.toggle('confident',!!tempoRating&&tempoRating.className!=='low');
 $('bpmButton').classList.toggle('uncertain',tempoRating?.className==='low');
 $('bpmButton').title=tempoRating?tempoRating.word+' · Click to check tempo and grid':project?.bpmEstimated?'Review tempo and grid':'Saved tempo · Click to edit the grid';
 const showLyrics=project?project.lyricsVisible!==false:emptyLyricsVisible;
 $('lyricsToggle').setAttribute('aria-pressed',String(showLyrics));
 $('lyricsToggle').setAttribute('aria-expanded',String(showLyrics));
 $('lyricsPanel').hidden=!showLyrics;$('recordWorkspace').classList.toggle('no-lyrics',!showLyrics);
 for(const name of ['library','record','write','inspo'])$(name+'Workspace').hidden=state.mode!==name;
 $('libraryMode').setAttribute('aria-pressed',String(state.mode==='library'));
 $('recordMode').setAttribute('aria-pressed',String(state.mode==='record'||state.mode==='write'));
 $('inspoMode').setAttribute('aria-pressed',String(state.mode==='inspo'));
 $('loopButton').hidden=state.mode==='write'&&!!state.writingTakeId;
 $('loopTakes').hidden=state.mode!=='record';
 $('recordButton').disabled=!project||state.mode!=='record';$('hearVocals').checked=state.hearVocals;
 $('recordRemoteDock').hidden=state.mode!=='record';['exportButton','playButton','stopButton','bpmButton','keyButton','recordRemoteButton'].forEach(id=>$(id).disabled=!project);
 updateZoomControl();$('grid').checked=project?.grid??false;
 $('undoButton').disabled=!state.undo;
 document.querySelectorAll('[data-filter]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.filter===(project?.filter??'all'))));
 $('emptyTrash').hidden=project?.filter!=='trash';
 for(const level of mixerLevels)level.render();
 if(!writingId)writingId=project?.writingId??state.writings[0]?.id;
 window.renderProjectTools?.();
 renderProjects();renderDevices();if(state.mode==='record'){renderLyrics();renderPerformerFilter();renderTakes();}else if(state.mode==='write'){renderLyrics();renderWriting();}else if(state.mode==='library'&&typeof renderMusicLibrary==='function')renderMusicLibrary();renderTransport();if(typeof renderFeatures==='function')renderFeatures();if(typeof renderCreativeHubs==='function')renderCreativeHubs();
}
function renderProjects(){
 $('projectList').replaceChildren();
 for(const p of state.projects){const b=el('button','projectItem'),d=el('div');d.append(el('strong',null,p.name),el('small',null,`${fmt(p.duration)} · ${p.takes} takes`));b.append(d,el('span','spacer'));if(p.id===project?.id)b.append(el('span',null,'✓'));b.onclick=async()=>{$('libraryDialog').hidePopover();await flushWriting();await send('selectProject',{id:p.id});};$('projectList').append(b);}
}
function renderDevices(){
 if(typeof renderDeviceControls==='function')renderDeviceControls();
 const pair=(state.settings.inputId??'default')+'|'+(state.settings.outputId??'default');setValue('offsetMs',state.settings.timingOffsets[pair]??0);
}
function writingLabel(note){
 const bpm=note.originalBpm||state.writings.find(w=>w.id===note.id)?.originalBpm;
 return note.title+(bpm>0?' · '+Number(bpm.toFixed(1))+' BPM':'');
}
function selectedWriting(){const id=state?.takeWritingId??(project?project.writingId:writingId);return writingDrafts.get(id)??state?.writings.find(w=>w.id===id)}
function linkedForWriting(id){return (state?.linkedTakes??[]).filter(l=>(l.take.assignedWritingId===id||l.take.writingId===id||l.take.draftWritingId===id)&&!l.take.deleted);}
function writingWithContext(note){
 if(!note)return null;const linked=linkedForWriting(note.id),words=new Map();for(const link of linked)for(const line of LyricLines.lines(link.take.words))if(line.trim()){const list=words.get(line.trim())??[];list.push(link);words.set(line.trim(),list);}
 const lines=LyricLines.lineData(note.text,note.syllables,note.lines).map((meta,index)=>{const matches=words.get(LyricLines.lines(note.text)[index].trim())??[];return {...meta,attached:matches.length>0,favourite:matches.some(x=>x.take.favourite)};});return {...note,lines};
}
function renderLyrics(){
 const placeholder=option('',project?'No writing linked':'Choose a writing');placeholder.disabled=!project;
 $('lyricSelect').replaceChildren(placeholder);$('lyricSelect').disabled=!project&&!state.writings.length;
 for(const w of state.writings)$('lyricSelect').append(option(w.id,writingLabel(w)));
 $('lyricSelect').value=selectedWriting()?.id??'';
 const note=selectedWriting();
 $('recordLyricsBpm').disabled=$('recordRenameLyrics').disabled=!note||transport.recording;
 const take=project?.takes.find(t=>t.id===state.writingTakeId&&note&&(t.assignedWritingId??t.draftWritingId)===note.id&&!t.deleted);
 $('lyricsTake').hidden=!take;$('lyricsTake').textContent=take?'Lyrics for '+take.name:'';
 const changed=recordWritingEditor.noteId!==(note?.id??null);lyricUI.renderEditor(writingWithContext(note),'record');if(changed)selectedWords='';renderLineAlts();
 $('recordLyricsEmpty').hidden=!!note;$('recordWritingSurface').hidden=!note;$('recordLyricsSave').disabled=!note||transport.recording;
 for(const id of ['recordInsertSection','recordRhymeColours','recordWritingUndo','recordWritingRedo'])$(id).disabled=!note||transport.recording;
 updateRecordPassageHint();renderWritingAppearance();renderWritingHistory();
 if(typeof renderLyricsShare==='function')renderLyricsShare(note);
}
function updateRecordPassageHint(){$('passageHint').textContent=selectedWords?'Selected passage will be linked to your next take.':'Select words to link only that passage to your next take.';$('clearPassage').hidden=!selectedWords;}
function renderWriting(){
 const w=writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId);
 setValue('writingTitle',w?.title??'');$('writingTitle').disabled=!w;$('editorLyricsBpm').disabled=$('editorRenameLyrics').disabled=!w;lyricUI.renderEditor(writingWithContext(w));
 const rows=LyricLines.lines(w?.text??''),sections=rows.filter(WritingDocument.parseSection).length,lyricLines=rows.filter(x=>x.trim()&&!WritingDocument.parseSection(x)).length,words=w?.text.replace(/^#.*$/gm,'').trim().split(/\s+/).filter(Boolean).length??0;
 $('wordCount').textContent=words+' words';$('writingStats').textContent=(w?.originalBpm>0?Number(w.originalBpm.toFixed(1))+' BPM · ':'')+`${sections?sections+' sections · ':''}${lyricLines} lines · ${words} words`;
 $('manageWritings').textContent='Select writings ('+state.writings.length+')';
 $('manageWritings').disabled=!state.writings.length;
 $('undoWritingDelete').hidden=!state.canUndoWritingDelete;
 $('writingList').replaceChildren();const search=$('writingSearch').value.toLowerCase();
 for(const n of state.writings.filter(n=>(writingLabel(n)+' '+n.text).toLowerCase().includes(search))){const b=el('button','noteButton'+(n.id===writingId?' active':''));b.append(el('strong',null,writingLabel(n)),el('span',null,n.text.split('\n').find(Boolean)||'A blank page, ready when you are.'));b.onclick=async()=>{await flushWriting();selectedWords='';await send('selectWriting',{id:n.id});};$('writingList').append(b);}
 $('linkedTakes').replaceChildren();const linked=linkedForWriting(writingId);
 if(!linked.length)$('linkedTakes').append(el('p','muted small','Record with these words, or right-click a take and choose Add lyrics. Linked recordings will appear here.'));
 for(const link of linked){const t=link.take,row=el('div','linkedTake'),play=el('button','iconButton'),info=el('div'),words=el('button',null,'Words');setPlayIcon(play,false,'Loop '+t.name);play.onclick=async()=>{await flushWriting();await send('focusWritingTake',{id:t.id,writingId});};info.append(el('strong',null,t.name),el('small',null,`${link.projectName}${t.recordedBpm>0?' · '+Number(t.recordedBpm.toFixed(1))+' BPM':''} · ${fmt(t.start+t.trimStart)}–${fmt(t.start+t.trimEnd)}`));words.onclick=()=>openTake(t,link.projectId);row.append(play,info,words);$('linkedTakes').append(row);}
 renderWritingPlayer();
 renderWritingAppearance();
 renderWritingHistory();
}
function editorForSurface(surface='editor'){return surface==='record'?recordWritingEditor:writingEditor;}
function showWritingLineActions(info,surface='editor'){
 const actions=$('lineActions');if(!info||!['write','record'].includes(state?.mode)||(state.mode==='write'&&surface!=='editor')||(state.mode==='record'&&surface!=='record')){actions.hidden=true;hoveredWritingLine=null;return;}hoveredWritingLine={...info,surface};actions.dataset.line=info.line;actions.dataset.section=String(info.section);actions.dataset.surface=surface;
 for(const button of actions.querySelectorAll('button')){const action=button.dataset.lineAction,isSection=info.section;button.hidden=isSection?!['collapse','duplicate','up','down','delete'].includes(action):action==='collapse';if(action==='duplicate')button.title=isSection?'Duplicate section':'Duplicate line';if(action==='delete')button.title=isSection?'Delete section':'Delete line';}
 const paper=$(surface==='record'?'recordWritingPaper':'writingPaper').getBoundingClientRect();actions.hidden=false;actions.style.visibility='hidden';const width=actions.offsetWidth,height=actions.offsetHeight,left=Math.max(paper.left+38,Math.min(info.left??paper.left+48,paper.right-width-8,innerWidth-width-16));let top=(info.top??paper.top)-height-6;if(top<Math.max(8,paper.top+4))top=Math.min((info.bottom??info.top)+6,innerHeight-height-8);top=Math.max(paper.top+2,Math.min(top,paper.bottom-height-2));actions.style.left=left+'px';actions.style.top=top+'px';actions.style.visibility='';
}
function writingLineTake(line){const text=LyricLines.lines((writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId))?.text??'')[line]?.trim();if(!text)return null;return linkedForWriting(writingId).find(x=>LyricLines.lines(x.take.words).some(row=>row.trim()===text))??null;}
async function handleWritingLineAction(action,info={}){
 const surface=info.surface??$('lineActions').dataset.surface??'editor',editor=editorForSurface(surface),note=writingDrafts.get(writingId)??state?.writings.find(w=>w.id===writingId);if(!note||transport.recording)return;const line=Number.isInteger(info.line)?info.line:Number($('lineActions').dataset.line),rows=LyricLines.lines(note.text),section=WritingDocument.parseSection(rows[line]??'');
 if(action==='play'){const link=writingLineTake(line);if(!link){toast('Record this line first, then its play button will appear.');return;}await flushWriting();await send('focusWritingTake',{id:link.take.id,writingId});return;}
 if(action==='record'){const words=rows[line]?.trim();if(!project||!words)return;selectedWords=words;await flushWriting();await patch({writingId,lyricsVisible:true});await switchMode('record');toast('This line is ready · hold Space when you want to record it.');return;}
 if(action==='collapse'&&section){editor.toggleFold(line);return;}
 if(action==='alternative'&&surface==='record'){
  editor.setCursorLine(line);renderLineAlts();
  if($('altBody').hidden)$('altHeader').click();
  $('altInput').focus();return;
 }
 if(action==='alternative'){const form=$('alternativeQuick'),r=$('lineActions').getBoundingClientRect();form.dataset.line=line;form.dataset.surface=surface;form.style.left=Math.max(8,Math.min(r.left,innerWidth-form.offsetWidth-8))+'px';form.style.top=Math.min(innerHeight-form.offsetHeight-8,r.bottom+6)+'px';form.hidden=false;$('alternativeText').value='';$('alternativeText').focus();return;}
 const lines=LyricLines.lineData(note.text,note.syllables,note.lines);
 if(action==='finished'){lines[line].finished=!lines[line].finished;applyWritingDraft(note.text,lines,line,surface);return;}
 if(action==='alternative-add'){lines[line].alternatives=[...(lines[line].alternatives??[]),info.text].slice(-20);applyWritingDraft(note.text,lines,line,surface);editor.toggleAlternatives(lines[line].id);return;}
 if(action==='alternative-delete'){lines[line].alternatives.splice(info.alternative,1);applyWritingDraft(note.text,lines,line,surface);return;}
 if(action==='alternative-promote'){const alternative=lines[line].alternatives[info.alternative];if(!alternative)return;const old=rows[line];rows[line]=alternative;lines[line].alternatives.splice(info.alternative,1,old);applyWritingDraft(rows.join('\n'),lines,line,surface);return;}
 const mapped=section&&['duplicate','up','down','delete'].includes(action)?'section-'+action:action,result=WritingDocument.edit(note.text,lines,line,mapped);applyWritingDraft(result.text,result.lines,result.index,surface);
}
const lyricFonts={system:"Inter,sans-serif",georgia:"Georgia,serif",arial:"Arial,sans-serif",calibri:"Calibri,sans-serif",cambria:"Cambria,serif",consolas:"Consolas,monospace",courier:"'Courier New',monospace",times:"'Times New Roman',serif",trebuchet:"'Trebuchet MS',sans-serif",verdana:"Verdana,sans-serif"};
const recordFontReduction=4;
(()=>{
 const styles=['Bold','Lime','Sky','Circle','Outline','Sunrise','Violet','Underline','Neon','Contrast'];
 const key='firstdraft-syllable-style';
 let index=0;
 try{index=Math.max(0,styles.indexOf(localStorage.getItem(key)));}catch{}
 function update(step){
  index=(index+step+styles.length)%styles.length;
  $('recordWritingPaper').dataset.countStyle=styles[index].toLowerCase();
  text('countStyleName',(index+1)+' / '+styles.length+' · '+styles[index]);
  if(step)try{localStorage.setItem(key,styles[index]);}catch{}
 }
 $('countPrev').onclick=()=>update(-1);
 $('countNext').onclick=()=>update(1);
 update(0);
})();
function renderWritingAppearance(){if(!state?.settings)return;const settings=state.settings,font=lyricFonts[settings.lyricFontFamily]??lyricFonts.system,theme=['auto','paper','midnight','studio','sage','plum'].includes(settings.lyricPageTheme)?settings.lyricPageTheme:'auto';
 for(const paper of [$('writingPaper'),$('recordWritingPaper')]){
  const sidebar=paper.id==='recordWritingPaper';
  const size=settings.writingFontSize-(sidebar?recordFontReduction:0);
  const row=size*settings.writingLineHeight;
  const contentTop=sidebar?18:24,ruleOffset=contentTop-row/2+size*.32;
  paper.style.setProperty('--writer-size',size+'px');paper.style.setProperty('--writer-leading',settings.writingLineHeight);paper.style.setProperty('--lyric-row',row+'px');paper.style.setProperty('--lyric-rule-offset',ruleOffset+'px');paper.style.setProperty('--lyric-font',font);paper.classList.toggle('align-left',settings.writingPageAlignment==='left');paper.classList.toggle('ruled',!!settings.lyricRuled);paper.classList.toggle('margin-guide',!!settings.lyricMarginGuide);for(const name of ['auto','paper','midnight','studio','sage','plum'])paper.classList.toggle('lyric-theme-'+name,name===theme);}$('recordWorkspace').style.setProperty('--record-lyrics-width',Math.max(320,Math.min(800,settings.recordLyricsWidth??480))+'px');$('pageAlign').setAttribute('aria-pressed',String(settings.writingPageAlignment==='left'));setValue('recordLyricsFont',settings.lyricFontFamily??'system');setValue('recordLyricsFontSize',String(settings.writingFontSize-recordFontReduction));setValue('recordLyricsLineHeight',String(settings.writingLineHeight));setValue('recordLyricsTheme',theme);$('recordLyricsRuled').checked=!!settings.lyricRuled;$('recordLyricsMargin').checked=!!settings.lyricMarginGuide;}
function updateWritingAppearance(values){Object.assign(state.settings,values);renderWritingAppearance();send('writingAppearance',{fontSize:state.settings.writingFontSize,lineHeight:state.settings.writingLineHeight,pageAlignment:state.settings.writingPageAlignment,fontFamily:state.settings.lyricFontFamily,pageTheme:state.settings.lyricPageTheme,ruled:!!state.settings.lyricRuled,marginGuide:!!state.settings.lyricMarginGuide});}
function savedRhymes(){try{return JSON.parse(localStorage.getItem('margin-and-mic-saved-rhymes')||'[]');}catch{return [];}}
function storeSavedRhymes(words){localStorage.setItem('margin-and-mic-saved-rhymes',JSON.stringify([...new Set(words)].slice(0,200)));}
async function openRhymeDrawer(word,origin){
 const surface=origin?.surface==='record'?'record':'editor';if(surface==='editor'&&state.mode!=='write')await switchMode('write');const note=writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId);const line=Number.isInteger(origin?.line)?origin.line:LyricLines.lines(note?.text?.slice(0,origin?.start??0)??'').length-1;
 rhymeState={word,tab:'perfect',data:null,origin:{...origin,surface,line},loading:true};if(surface==='record'){$('recordDrawerWord').textContent=word;$('recordRhymeLoading').hidden=false;$('recordRhymeDialog').showModal();}else{$('drawerWord').textContent=word;$('rhymeDrawer').hidden=false;$('writeWorkspace').classList.add('rhyme-open');$('rhymeLoading').hidden=false;}renderRhymeDrawer();
 try{rhymeState.data=await request('rhymes',{word});}catch(e){toast(e.message,true);}finally{rhymeState.loading=false;$(surface==='record'?'recordRhymeLoading':'rhymeLoading').hidden=true;renderRhymeDrawer();}
}
function renderRhymeDrawer(){
 const record=rhymeState.origin?.surface==='record',container=$(record?'recordRhymeDialog':'rhymeDrawer');if(record?!container.open:container.hidden)return;document.querySelectorAll(record?'#recordRhymeTabs [data-record-rhyme-tab]':'#rhymeTabs [data-rhyme-tab]').forEach(b=>b.setAttribute('aria-pressed',String((b.dataset.recordRhymeTab??b.dataset.rhymeTab)===rhymeState.tab)));const list=$(record?'recordRhymeResults':'rhymeResults');list.replaceChildren();let values=rhymeState.tab==='saved'?savedRhymes().map(word=>({word,syllables:null})):WritingDocument.sortRhymes(rhymeState.data?.[rhymeState.tab]??[]),lastSyllables=Symbol('first');
 if(!values.length&&!rhymeState.loading)list.append(el('p','muted','No results in this group.'));
 for(const item of values){if(rhymeState.tab!=='saved'&&item.syllables!==lastSyllables){lastSyllables=item.syllables;list.append(el('div','rhymeSyllableHeading',item.syllables?`${item.syllables} ${item.syllables===1?'syllable':'syllables'}`:'Other'));}const row=el('div','rhymeResult'),insert=el('button','rhymeInsert'),word=el('strong',null,item.word),meta=el('span','muted small',item.syllables?item.syllables+(item.syllables===1?' syllable':' syllables'):'');insert.append(word,meta);insert.title='Replace the selected word with '+item.word;insert.onclick=()=>{const editor=editorForSurface(rhymeState.origin?.surface);if(rhymeState.origin?.id===writingId&&Number.isInteger(rhymeState.origin.start)&&Number.isInteger(rhymeState.origin.end)){editor.setSelection(rhymeState.origin.start,rhymeState.origin.end);editor.replaceSelection(item.word);rhymeState.origin={...rhymeState.origin,end:rhymeState.origin.start+item.word.length};}else{editor.focus();editor.replaceSelection(item.word);}};const star=el('button','rhymeSave',savedRhymes().includes(item.word)?'★':'☆');star.title='Save rhyme';star.onclick=()=>{const saved=savedRhymes(),index=saved.indexOf(item.word);if(index>=0)saved.splice(index,1);else saved.unshift(item.word);storeSavedRhymes(saved);renderRhymeDrawer();};row.append(insert,star);list.append(row);}
 const groups=$(record?'recordRhymeGroupChoices':'rhymeGroupChoices');groups.replaceChildren();for(const letter of ['A','B','C','D','E','F','G','H']){const b=el('button','rhymeGroup rhymeGroup'+letter,letter);b.onclick=()=>setRhymeGroup(rhymeState.origin?.line,letter,rhymeState.origin?.surface);groups.append(b);}const clear=el('button','rhymeGroup', '×');clear.title='Clear rhyme group';clear.onclick=()=>setRhymeGroup(rhymeState.origin?.line,null,rhymeState.origin?.surface);groups.append(clear);
}
function setRhymeGroup(index,group,surface='editor'){const note=writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId);if(!note||!Number.isInteger(index))return;const lines=LyricLines.lineData(note.text,note.syllables,note.lines);if(!lines[index])return;lines[index].rhymeGroup=group;applyWritingDraft(note.text,lines,index,surface);}
async function autoRhymeColours(surface='editor'){
 const note=writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId);if(!note)return;const lines=LyricLines.lineData(note.text,note.syllables,note.lines);if(lines.some(x=>x.rhymeGroup)){for(const line of lines)line.rhymeGroup=null;applyWritingDraft(note.text,lines,null,surface);for(const id of ['rhymeColours','recordRhymeColours'])$(id).setAttribute('aria-pressed','false');toast('Rhyme colours cleared.');return;}
 const candidates=LyricLines.lines(note.text).map((text,index)=>({index,word:WritingDocument.parseSection(text)?'':WritingDocument.endWord(text).toLowerCase()})).filter(x=>x.word),unique=[...new Set(candidates.map(x=>x.word))].slice(0,16);if(unique.length<2){toast('Write at least two lyric lines to map their rhymes.');return;}
 const button=$(surface==='record'?'recordRhymeColours':'rhymeColours');button.disabled=true;toast('Listening for rhyme families…');try{const found=await request('rhymesBatch',{words:unique}),families=WritingDocument.rhymeFamilies(unique,found,8);let letter=0;for(const words of families){const group=String.fromCharCode(65+letter++);for(const item of candidates)if(words.includes(item.word))lines[item.index].rhymeGroup=group;}applyWritingDraft(note.text,lines,null,surface);for(const id of ['rhymeColours','recordRhymeColours'])$(id).setAttribute('aria-pressed',String(letter>0));toast(letter?`${letter} rhyme ${letter===1?'family':'families'} highlighted.`:'No confident rhyme pairs found. You can mark groups manually in the rhyme browser.');}catch(e){toast(e.message,true);}finally{button.disabled=false;}
}
function writingTake(){return project?.takes.find(t=>t.id===state?.writingTakeId&&!t.deleted)}
function writingRange(t){return {start:Math.max(0,t.start+t.trimStart),end:Math.min(project.duration,t.start+t.trimEnd+(state?.effectTails?.[t.id]??0))};}
function renderWritingPlayer(){
 const t=writingTake();$('writingPlayer').hidden=!t;if(!t)return;
 const range=writingRange(t);
 text('writingTakeName',t.name);text('writingTakeRange',`${fmt(range.start,true)} — ${fmt(range.end,true)} · ${project.name}`);
 $('writingBeat').checked=state.writingWithBeat;$('writingLoop').setAttribute('aria-pressed',String(state.writingLoop));
 requestAnimationFrame(()=>drawWave($('writingWave'),t.peaks,t.duration?(range.start-t.start)/t.duration:0,t.duration?(range.end-t.start)/t.duration:1,'included',t.spectrum));
 renderWritingProgress();
}
function renderWritingProgress(){
 const t=writingTake();if(!t)return;
 const active=transport.playing&&transport.playKind==='writing'&&transport.playingTakeId===t.id;
 setPlayIcon($('writingPlay'),active,active?'Pause recording loop':'Play recording loop');
 const range=writingRange(t),duration=Math.max(0,range.end-range.start),position=active?Math.max(0,Math.min(duration,transport.position-range.start)):0;
 $('writingProgress').style.width=(duration?position/duration*100:0)+'%';text('writingTime',`${fmt(position,true)} / ${fmt(duration,true)}`);
}
function setPlayIcon(button,playing,label){
 const icon=playing?'pause':'play';
 if(button.dataset.icon!==icon){button.dataset.icon=icon;button.replaceChildren();const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');svg.setAttribute('focusable','false');
  const path=document.createElementNS(svg.namespaceURI,'path');path.setAttribute('d',playing?'M5 4h5v16H5zM14 4h5v16h-5z':'M7 4v16l13-8z');svg.append(path);button.append(svg);
 }
 button.setAttribute('aria-label',label);button.title=label;
}
function takePerformer(t){return t?.performer?.trim()||'Desktop / unnamed'}
function renderPerformerFilter(){
 const select=$('takePerformerFilter'),performers=[...new Set((project?.takes??[]).filter(t=>!t.deleted).map(takePerformer))].sort((a,b)=>a.localeCompare(b)),key=performers.join('|');
 if(select.dataset.key!==key){select.dataset.key=key;select.replaceChildren(option('','All performers'));for(const name of performers)select.append(option(name,name));}
 if(project?.performerFilter&&!performers.includes(project.performerFilter))project.performerFilter='';
 select.value=project?.performerFilter??'';select.disabled=!project||performers.length===0;select.parentElement.hidden=performers.length<2&&!select.value;
}
function visibleTakes(){return (project?.takes??[]).filter(t=>{
 if(project.filter==='trash')return t.deleted;
 if(t.deleted)return false;
 return (project.filter!=='favourites'||t.favourite)&&(project.filter!=='song'||t.included)&&(!project.performerFilter||takePerformer(t)===project.performerFilter);
});}
const pickedTakes=new Set();
let pickingTakes=false, selectionProject=null;
const takeActions=el('div','bulkActions');
const selectTakes=el('button',null,'Select takes');
const allTakes=el('button',null,'Select all');
const trashTakes=el('button',null,'Trash');
takeActions.append(selectTakes,allTakes,trashTakes);
$('compareButton').before(takeActions);
selectTakes.onclick=()=>{
 pickingTakes=!pickingTakes;
 pickedTakes.clear();
 renderTakes();
};
allTakes.onclick=()=>{
 const shown=visibleTakes();
 const clear=shown.every(t=>pickedTakes.has(t.id));
 pickedTakes.clear();
 if(!clear)for(const t of shown)pickedTakes.add(t.id);
 renderTakes();
};
trashTakes.onclick=async()=>{
 if(!pickedTakes.size || !confirm('Move '+pickedTakes.size+' takes to Trash?'))return;
 const args={projectId:project.id,ids:[...pickedTakes]};
 try{
  await flushWriting();
  await request('trashTakes',args);
  pickingTakes=false;
  renderTakes();
  toast('Takes moved to Trash. Ctrl+Z to undo.');
 }catch(error){toast(error.message,true);}
};
let takeRows=new Map(),loopClip=null;
function syncTakeLoop(){
 const row=transport.playing&&transport.takeLoop&&!transport.recording?takeRows.get(transport.playingTakeId):null;
 const active=row?.clip??null;
 if(active!==loopClip){
  loopClip?.setAttribute('aria-pressed','false');
  active?.setAttribute('aria-pressed','true');
  loopClip=active;
 }
 return row?.take.name;
}
function renderTakes(){
 recordTimeline.resetRows();
 const container=$('takes'),nextRows=new Map(),takes=visibleTakes();
 let cursor=container.firstChild;
 function place(row){
  if(row!==cursor)container.insertBefore(row,cursor);
  cursor=row.nextSibling;
 }
 $('count').textContent=project?.takes.filter(t=>!t.deleted).length??0;
 takeActions.hidden=!project || project.filter==='trash' || !!transport.recording;
 if(selectionProject!==project?.id || takeActions.hidden)pickingTakes=false;
 selectionProject=project?.id;
 const shownIds=new Set(takes.map(t=>t.id));
 for(const id of pickedTakes)if(!pickingTakes || !shownIds.has(id))pickedTakes.delete(id);
 selectTakes.textContent=pickingTakes?'Cancel':'Select takes';
 allTakes.hidden=trashTakes.hidden=!pickingTakes;
 allTakes.textContent=takes.length && pickedTakes.size===takes.length?'Clear':'Select all';
 trashTakes.disabled=!pickedTakes.size;
 trashTakes.textContent='Trash ('+pickedTakes.size+')';
 if(recordingTake && !project?.takes.some(t=>t.id===recordingTake.id)){
  const row=el('div','gridrow takeRow recordingRow'),label=el('div','tracklabel'),lane=el('div','lane takeLane');label.append(el('strong',null,'Recording…'),el('span','small muted',state.settings?.replayAfterRecording===false?'Release to save':'Release to save & listen'));const clip=el('div','recordingClip');clip.id='liveClip';lane.append(clip);row.append(label,lane);place(row);
 }else recordingTake=null;
 for(const t of takes){
  const key=JSON.stringify([t.name,t.favourite,t.included,t.deleted,t.effects,t.useClean,t.cleanAvailable,t.echoQuality,t.start,t.trimStart,t.trimEnd,t.timingWarning,pickingTakes,pickedTakes.has(t.id)]);
  const existing=takeRows.get(t.id);
  if(existing?.take===t&&existing.key===key){
   existing.row.classList.toggle('current',t.id===state.currentTake);
   nextRows.set(t.id,existing);recordTimeline.track(t,existing.lane,existing.clip,existing.canvas);place(existing.row);continue;
  }
  const row=el('div','gridrow takeRow'+(t.id===state.currentTake?' current':''));row.dataset.id=t.id;
  const label=el('div','takeLabel'),grip=el('button','grip','⠿');grip.title='Drag to reorder; arrow keys move this take';grip.setAttribute('aria-label','Reorder '+t.name);
  const name=el('input','takeName');name.value=t.name;name.setAttribute('aria-label','Rename '+t.name);name.onchange=()=>send('take',{id:t.id,name:name.value.trim()||t.name});name.onkeydown=e=>{if(e.key==='Enter')name.blur();};
  const meta=el('div','takeMeta'),fav=el('button','fav'+(t.favourite?' active':''),'★'),included=t.included&&!t.deleted,include=el('button','takeInclude '+(included?'included':'excluded'),included?'✓':'×'),more=el('button',null,'···');
  fav.title=t.favourite?'Remove favourite':'Favourite';fav.setAttribute('aria-pressed',String(t.favourite));fav.onclick=()=>send('take',{id:t.id,favourite:!t.favourite});include.title=t.deleted?'Restore from Trash before including':included?'Included in song · click to exclude':'Excluded from song · click to include';include.disabled=t.deleted;include.setAttribute('aria-label',include.title);include.setAttribute('aria-pressed',String(included));include.onclick=()=>send('take',{id:t.id,included:!t.included});more.title='Take options and lyrics';more.setAttribute('aria-label','Options for '+t.name);more.onclick=event=>showTakeMenu(event,t);
  row.oncontextmenu=e=>{if(e.target.closest('input,textarea'))return;e.preventDefault();showTakeMenu(e,t);};
  const fx=el('button','takeFx'+(t.effects?.preset&&t.effects.preset!=='dry'&&!t.effects.bypassed?' active':''),'FX');fx.title='Voice preset';fx.setAttribute('aria-label','Voice preset for '+t.name);fx.disabled=t.deleted;fx.onclick=()=>openEffects(t);
  const clean=t.cleanAvailable?el('button','takeClean '+(t.useClean?'active':''),t.useClean?`CLEAN ${t.echoQuality}`:'ORIGINAL'):null;if(clean){clean.title=t.useClean?'Speaker Clean is playing · tap for untouched Original':'Untouched Original is playing · tap for Speaker Clean';clean.setAttribute('aria-pressed',String(t.useClean));clean.onclick=()=>send('take',{id:t.id,useClean:!t.useClean});}
  meta.append(fav,include,fx,...(clean?[clean]:[]),el('span',null,fmt(t.trimEnd-t.trimStart,true)+(t.timingWarning?' !':'')),more);label.append(grip,name,meta);
  if(pickingTakes){
   const check=el('input','trackCheck');
   row.classList.toggle('selected',pickedTakes.has(t.id));
   check.type='checkbox';
   check.checked=pickedTakes.has(t.id);
   check.setAttribute('aria-label','Select '+t.name);
   check.onchange=()=>{
    if(check.checked)pickedTakes.add(t.id);else pickedTakes.delete(t.id);
    renderTakes();
   };
   grip.replaceWith(check);
  }
  const lane=el('div','lane takeLane'),clip=el('div','clip'+(t.included&&!t.deleted?' included':''));
  clip.tabIndex=0;clip.setAttribute('role','button');clip.dataset.take=t.id;
  clip.setAttribute('aria-label','Loop '+t.name+' with the beat');clip.setAttribute('aria-pressed','false');
  clip.title='Click to loop this take with the beat · Click again to stop · Drag either edge to trim';
  const audition=async(loop=false)=>{
   if(transport.recording||held||trimDragging||reorderDragging)return;
   if(t.deleted){toast('Restore this take from its menu to use it.');return;}
   await flushWriting();
   if(!transport.recording&&!held&&state.mode==='record'&&project?.takes.some(x=>x.id===t.id&&!x.deleted))await send('audition',{id:t.id,loop});
  };
  const listen=el('button','takeListen','▶');listen.title='Play this take once with the beat';listen.setAttribute('aria-label','Play '+t.name+' once');
  listen.disabled=t.deleted;listen.onclick=()=>audition();meta.prepend(listen);
  fav.setAttribute('aria-label',fav.title+' · '+t.name);
  clip.onpointerdown=e=>{
   if(e.button!==0||e.target.closest('.trim')||transport.recording||held||trimDragging)return;
   e.preventDefault();e.stopPropagation();clip.focus({preventScroll:true});
  };
  clip.onclick=e=>{e.stopPropagation();if(!e.target.closest('.trim'))audition(true);};
  clip.onkeydown=e=>{if(e.key==='Enter'&&!e.repeat&&e.target===clip){e.preventDefault();audition(true);}};
  lane.onpointerdown=e=>{if(!e.target.closest('.clip,.trim'))chooseAnchor(e,false,lane);};
  row.onclick=e=>{if(!e.target.closest('button,input,.clip,.trim,.takeLane'))audition();};
  const canvas=el('canvas');clip.append(canvas);
  for(const side of ['left','right']){const handle=el('div','trim '+side);handle.tabIndex=0;handle.title=`Drag ${side} edge to trim. Arrow keys adjust by 10 ms.`;handle.setAttribute('role','slider');handle.setAttribute('aria-label',`${side} trim of ${t.name}`);handle.onpointerdown=e=>beginTrim(e,t,side,clip,lane);handle.onkeydown=e=>{if(e.key==='ArrowLeft'||e.key==='ArrowRight'){e.preventDefault();const value=TimelineView.trimValue(t,side,e.key==='ArrowLeft'?-.01:.01,project.duration);send('take',{id:t.id,...(side==='left'?{trimStart:value}:{trimEnd:value})});}};clip.append(handle);}
  lane.append(clip);recordTimeline.track(t,lane,clip,canvas);row.append(label,lane);place(row);wireReorder(grip,row,t);
  nextRows.set(t.id,{key,take:t,row,lane,clip,canvas});
 }
 while(cursor){const next=cursor.nextSibling;cursor.remove();cursor=next;}
 takeRows=nextRows;syncTakeLoop();
 $('empty').hidden=!!(takes.length||recordingTake);$('firstImport').hidden=!!project;
 $('empty').querySelector('h2').textContent=project?(project.takes.length?'Nothing in this view yet.':'Find your spot. Try your first line.'):'A space for unfinished ideas.';
 $('empty').querySelector('p').textContent=project?'Click the instrumental to set your position. Hold Space to record.':'Choose an instrumental. Find your spot.\nHold Space, try a line, let go and listen.';
 recordTimeline.cursorLane();scheduleTimeline();
}
let wavePaintKey='',wavePaintOptions=null;
function drawWave(canvas,peaks,from=0,to=1,role='take',spectrum='',rms=null){
 const settings=AppearanceModel.resolve(state?.settings),theme=typeof activeAppearance==='function'?activeAppearance():settings,key=theme.theme.id+'|'+theme.style+'|'+(window.devicePixelRatio||1);
 if(key!==wavePaintKey){
  const css=getComputedStyle(document.documentElement);wavePaintKey=key;wavePaintOptions={style:theme.style,glow:theme.theme.id==='neon'||theme.theme.glow,ratio:window.devicePixelRatio||1,spectrumPalette:theme.theme.spectrum,colors:{beat:css.getPropertyValue('--wave-beat').trim()||'#a6c7b4',take:css.getPropertyValue('--wave-take').trim()||'#a6c7b4',included:css.getPropertyValue('--wave-included').trim()||'#a6c7b4',muted:css.getPropertyValue('--wave-muted').trim()||'#7b8086'}};
 }
 if(window.BeatStyles&&(canvas.id==='overview'||canvas.id==='beatWave'||canvas.id==='beatPreview')){
  window.BeatStyles.render(canvas,peaks,from,to,spectrum,rms,wavePaintOptions);return;
 }
 WaveformView.render(canvas,peaks,from,to,{...wavePaintOptions,color:wavePaintOptions.colors[role]??wavePaintOptions.colors.take,spectrum,rms});
}
function view(){return recordTimeline.viewport();}
function scheduleTimeline(){
 if(viewFrame==null)viewFrame=requestAnimationFrame(()=>{viewFrame=null;drawTimeline();});
}
function xPercent(time){const v=view();return (time-v.start)/v.duration*100}
function updateZoomControl(){const zoom=project?.zoom??1,v=view(),shown=v.following&&project?project.duration/v.duration:zoom;$('zoom').value=Math.log2(zoom);text('zoomValue',(shown<10?shown.toFixed(1).replace(/\.0$/,''):shown.toFixed(0))+'×');$('zoom').setAttribute('aria-valuetext',shown.toFixed(1)+' times'+(v.following?', following playback':''));}
function setViewport(values){
 if(!project)return;Object.assign(project,values);pendingViewport={projectId:project.id,values:{zoom:project.zoom,viewStart:project.viewStart}};
 recordTimeline.resetView();updateZoomControl();scheduleTimeline();
 clearTimeout(viewportTimer);viewportTimer=setTimeout(()=>flushViewport().catch(e=>toast(e.message,true)),240);
}
async function flushViewport(){
 clearTimeout(viewportTimer);const change=pendingViewport;if(!change)return;
 await request('viewport',{projectId:change.projectId,...change.values});if(pendingViewport===change)pendingViewport=null;
}
// Keep just the open beat's display data, including during playback and lyric saves.
let beatOverview=null;
function waveSpec(){
 if(!project||state.mode!=='record'||transport.recording)return null;
 if(beatOverview?.projectId!==project.id)return {projectId:project.id,start:0,end:project.duration,fullBeat:true,count:4096,takeIds:[]};
 if(project.zoom<2)return null;
 if(transport.playing||transport.recording||trimDragging)return null;
 const v=view(),takes=recordTimeline.detailIds();
 return {projectId:project.id,start:Math.max(0,v.start),end:Math.min(project.duration,v.start+v.duration),count:Math.max(32,Math.min(4096,Math.round($('beatLane').clientWidth*(devicePixelRatio||1)))),takeIds:takes.map(t=>t.id),trims:takes.map(t=>[t.start,t.trimStart,t.trimEnd,!!t.useClean])};
}
function scheduleWaveDetail(){
 const spec=waveSpec();if(!spec){clearTimeout(waveTimer);return;}const key=JSON.stringify(spec);
 if(waveRequestKey===key||waveDetail?.key===key)return;
 clearTimeout(waveTimer);waveTimer=setTimeout(async()=>{
  if(JSON.stringify(waveSpec())!==key)return;
  waveRequestKey=key;
  try{const data=await request('waveform',spec);if(data&&JSON.stringify(waveSpec())===key){
    data.beat=expandPeaks(data.beat);
    data.beatRms=expandPeaks(data.beatRms);
    if(spec.fullBeat){beatOverview=data;scheduleTimeline();return;}
    for(const take of data.takes)take.peaks=expandPeaks(take.peaks);
    waveDetail={...data,key};scheduleTimeline();
   }}
  catch{/* The cached overview remains usable if detailed audio cannot be loaded. */}
  finally{if(waveRequestKey===key)waveRequestKey='';}
 },120);
}
function drawTimeline(){if(project&&state?.mode==='record')recordTimeline.paint();}
function timelinePlaybackLabel(){return project?.filter==='favourites'?'favourites + instrumental':project?.filter==='trash'?'instrumental only':'song selection + instrumental';}
function renderMeter(){
 $('meter').firstElementChild.style.width=Math.min(100,transport.meter*160)+'%';$('meter').firstElementChild.style.background=transport.meter>.97?'var(--red)':'var(--sage)';
 text('micStatus',transport.error??(transport.inputReady?'Mic ready · live input':'Microphone unavailable'));$('micStatus').title=transport.error??'Microphone is ready. Audio is saved only while you record.';
 const offline=transport.inputReady===false||transport.outputReady===false;
 $('devicesButton').classList.toggle('deviceOffline',offline);$('micStatus').classList.toggle('deviceOffline',offline);
 if(offline)text('micStatus',transport.inputReady?'Output offline':'Mic offline');
 if($('keepRecent'))$('keepRecent').hidden=!transport.recentArmed;$('monitor').checked=transport.monitor??false;
}
function renderTransport(){
 const recordMode=state?.mode==='record',writeMode=state?.mode==='write';
 const loopingName=recordMode?syncTakeLoop():null;
 if(recordMode){
  $('restartButton').disabled=!project||transport.recording||held;
  $('restartButton').title='Restart '+timelinePlaybackLabel()+' from the beginning';
  text('anchorReadout',fmt(project?.anchor,true));
  const loopingTake=!!(transport.takeLoop&&!transport.recording);
  const loopButton=$('loopButton'),loopActive=loopingTake||!!project?.loop;
  loopButton.setAttribute('aria-pressed',String(loopActive));
  loopButton.title=loopingTake?'Stop looping this take':'Toggle the song loop · Right-click for loop settings';
  const paused=Number.isFinite(transport.pausedAt);
  text('recordOrigin',paused?'Paused · hold here':transport.playing&&!transport.recording?'Hold to punch in':transport.recording?'Recording from ':'Record from ');$('anchorReadout').hidden=paused||transport.playing&&!transport.recording;
  $('recordButton').title=paused?'Hold to record from the paused position':transport.playing?'Hold to record from the current playback position':'Hold to record from your selected marker';
  text('clock',fmt(transport.playing?transport.position:transport.pausedAt??project?.anchor,true));
  const playTitle=transport.playing?'Pause playback':paused?'Resume playback':project?.loop?'Play the loop':'Play '+timelinePlaybackLabel()+' from selected point';
  $('playButton').disabled=!project||transport.recording||held;
  setPlayIcon($('playButton'),transport.playing,playTitle);
  if(!$('wavePlay').hidden){$('wavePlay').disabled=$('playButton').disabled;setPlayIcon($('wavePlay'),transport.playing,playTitle);}
  $('stopButton').title=transport.recording?'Finish and save without replay':'Stop and return to the start marker';
  $('stopButton').setAttribute('aria-label',$('stopButton').title);
  document.body.classList.toggle('recording',transport.recording);$('recordButton').setAttribute('aria-pressed',String(transport.recording));recordHint();
  recordTimeline.update();if(typeof renderFeatureTransport==='function')renderFeatureTransport();
 }else if(writeMode){
  renderWritingProgress();
  setPlayIcon($('playButton'),transport.playing,transport.playing?'Pause playback':Number.isFinite(transport.pausedAt)?'Resume playback':'Play the song while writing');
  text('clock',fmt(transport.playing?transport.position:transport.pausedAt??project?.anchor,true));
  text('recordOrigin',transport.playing?'Playing along':'Play along');$('anchorReadout').hidden=true;
 }
 for(const level of mixerLevels)level.setDisabled(!project||transport.recording);
 renderMeter();
 if(transport.recording)text('status',transport.loopRecording?'Loop takes · click Save passes or Stop when you’re done':'Recording · release to save · F8 flags a problem');else if(recordMode&&Number.isFinite(transport.pausedAt))text('status','Paused · Space resumes · Hold Space to record here · Stop returns to your marker');else if(recordMode&&transport.playing&&transport.takeLoop)text('status','Looping '+(loopingName||'take')+' with the beat · click again to stop');else if(transport.playing)text('status',(transport.playKind==='timeline'?'Playing '+timelinePlaybackLabel():transport.playKind==='remote-song'?'Playing First Draft Pocket session · Windows includes ticked takes':transport.playKind==='writing'?'Playing writing reference':transport.playKind==='song'?'Playing song · includes ticked takes':transport.playKind==='beat'?'Playing instrumental only':transport.playKind==='comparison'?'Comparing takes · shared song position':transport.playKind==='effects'?'Previewing voice preset':'Auditioning one take')+' · anchor '+fmt(project?.anchor,true));else if(!document.querySelector('dialog[open], [popover]:popover-open'))text('status',transport.error??(writeMode?'Writing stays saved on this computer':state?.mode==='library'?'Double-click a track to open it · Ctrl + A selects visible tracks · Delete removes the selection':state?.mode==='inspo'?'Inspo is ready when the idea is.':'Tap Space to play / stop · hold Space to record'));
 if(typeof renderQuickControls==='function')renderQuickControls();
}
function beginTrim(e,t,side,clip,lane){
 if(e.button!==0||transport.recording)return;e.preventDefault();e.stopPropagation();const startX=e.clientX,original={...t},duration=project.duration,scale=view().duration/lane.clientWidth;const target=e.currentTarget;target.setPointerCapture(e.pointerId);
 trimDragging=true;
 const move=event=>{const value=TimelineView.trimValue(original,side,(event.clientX-startX)*scale,duration);if(side==='left')t.trimStart=value;else t.trimEnd=value;clip.dragged=true;scheduleTimeline();};
 let finished=false;
 const up=()=>{if(finished)return;finished=true;trimDragging=false;finishTrimEdit=null;target.removeEventListener('pointermove',move);target.removeEventListener('pointerup',up);target.removeEventListener('pointercancel',up);target.removeEventListener('lostpointercapture',up);if(target.hasPointerCapture(e.pointerId))target.releasePointerCapture(e.pointerId);return send('take',{id:t.id,trimStart:t.trimStart,trimEnd:t.trimEnd});};
 finishTrimEdit=up;target.addEventListener('pointermove',move);target.addEventListener('pointerup',up);target.addEventListener('pointercancel',up);target.addEventListener('lostpointercapture',up);
}
function wireReorder(grip,row,t){
 grip.onpointerdown=e=>{if(e.button!==0||transport.recording||held||trimDragging||t.deleted)return;e.preventDefault();finishReorderEdit?.(false);grip.setPointerCapture(e.pointerId);reorderDragging=true;let destination=null,finished=false;
 const move=ev=>{document.querySelectorAll('.dragOver').forEach(x=>x.classList.remove('dragOver'));const target=document.elementFromPoint(ev.clientX,ev.clientY)?.closest('.takeRow');if(target&&target!==row){destination=target;target.classList.add('dragOver');}};
 const finish=commit=>{if(finished)return;finished=true;reorderDragging=false;finishReorderEdit=null;grip.removeEventListener('pointermove',move);grip.removeEventListener('pointerup',up);grip.removeEventListener('pointercancel',cancel);grip.removeEventListener('lostpointercapture',cancel);if(grip.hasPointerCapture(e.pointerId))grip.releasePointerCapture(e.pointerId);document.querySelectorAll('.dragOver').forEach(x=>x.classList.remove('dragOver'));if(commit&&destination)send('reorder',{id:t.id,before:destination.dataset.id});};
 const up=()=>finish(true),cancel=()=>finish(false);finishReorderEdit=finish;grip.addEventListener('pointermove',move);grip.addEventListener('pointerup',up);grip.addEventListener('pointercancel',cancel);grip.addEventListener('lostpointercapture',cancel);};
 grip.onkeydown=e=>{if(e.key!=='ArrowUp'&&e.key!=='ArrowDown')return;e.preventDefault();const items=project.takes.filter(x=>!x.deleted),i=items.indexOf(t);const before=e.key==='ArrowUp'?items[Math.max(0,i-1)]:items[i+2];send('reorder',{id:t.id,before:before?.id??''});};
}
function openTake(t,projectId){detailTake={...t,projectId};$('takeDialogTitle').textContent=t.name;$('takeGain').value=t.gain;$('takeSpeakerVersion').hidden=false;$('takeSpeakerVersion').textContent=t.cleanAvailable?(t.useClean?'Speaker Clean selected · use Original':'Original selected · use Speaker Clean'):'Create Speaker Clean version…';$('takeSpeakerVersion').setAttribute('aria-pressed',String(!!t.useClean));$('takeCleanInfo').hidden=!t.cleanAvailable;$('takeCleanInfo').textContent=t.cleanAvailable?`Speaker Clean ${t.echoQuality}/100 · ${Number(t.echoReductionDb).toFixed(1)} dB measured change · ${Number(t.echoDelayMs).toFixed(0)} ms speaker path${t.hardwareAec?' · Android AEC active':''}`:'';$('takeDetails').textContent=`${fmt(t.start+t.trimStart,true)}–${fmt(t.start+t.trimEnd,true)} · recorded ${new Date(t.created).toLocaleString()}${t.timingWarning?' · interrupted audio or uncertain timing: listen before including':''}`;$('takeWords').textContent=t.words||'No writing linked to this take.';$('deleteTake').textContent=t.deleted?'Restore from trash':'Move to trash';$('takeAddLyrics').disabled=t.deleted;$('takeAddLyrics').textContent=(t.assignedWritingId||t.draftWritingId)?'Edit lyrics':'Add lyrics';$('takeGain').disabled=projectId!==project?.id;$('restoreTrim').disabled=projectId!==project?.id;$('deleteTake').disabled=projectId!==project?.id;$('takeEffects').disabled=t.deleted||projectId!==project?.id;$('takeSpeakerVersion').disabled=t.deleted||projectId!==project?.id;window.showTakeTiming?.(detailTake);show('takeDialog');}
let immediateSpace=false,savingTake=false,punchSequence=0,punchToken=0;
// The host only buffers while this single gesture is pending. These two
// messages are deliberately independent of the asynchronous command queue.
function preparePunch(){
 if(!project||trimDragging||reorderDragging||!transport.inputReady||!transport.outputReady||state?.settings?.timingOffsets&&state.settings.recordHoldMs==null)return;
 punchToken=++punchSequence;
 window.chrome?.webview?.postMessage({command:'preparePunch',args:{token:punchToken,projectId:project.id}});
}
function cancelPunch(token=punchToken){
 if(!token||token!==punchToken)return;
 punchToken=0;window.chrome?.webview?.postMessage({command:'cancelPunch',args:{token}});
}
let loopCapture=false;
function recordHint(){
 const button=$('recordButton'),title=button.querySelector('span');
 const phase=savingTake?'saving':transport.recording?'recording':held?'starting':spaceGesture.phase==='pending'?'pending':'ready';
 const loopButton=$('loopTakes'),continuous=loopCapture&&(held||transport.loopRecording);
 loopButton.textContent=continuous?'■ Save passes':'Loop takes';
 loopButton.setAttribute('aria-pressed',String(!!continuous));
 loopButton.disabled=!project||!!savingTake||(!continuous&&(held||transport.recording||spaceGesture.phase!=='idle'));
 loopButton.title=continuous?'Stop and save each pass separately':transport.takeLoop||project?.loop?'Record the current loop until you stop':'Repeat the whole instrumental and record every pass';
 button.disabled=!project||state?.mode!=='record'||!!continuous;
 const typing=!!document.activeElement?.closest?.('#lyricsPanel [contenteditable=true],.takeName');
 const label=phase==='saving'?'Saving…':phase==='recording'?(continuous?'Recording passes':'Release to save'):phase==='starting'?'Starting…':phase==='pending'?'Keep holding…':typing?'Hold Ctrl + Space':'Hold Space to record';
 if(title&&title.textContent!==label)title.textContent=label;
 if(button.dataset.phase!==phase)button.dataset.phase=phase;
}
async function startRecording(fromPlayback=transport.playing&&!transport.recording,explicit=false,loopTakes=false){
 if(held||trimDragging||reorderDragging||(!explicit&&editable(document.activeElement))||document.querySelector('dialog[open], [popover]:popover-open')||state?.mode!=='record')return;
 if(!project){toast('Add an instrumental to start recording.');return;}
 if(transport.inputReady===false||transport.outputReady===false){
  cancelPunch();toast(transport.error||'Choose your microphone and playback device in Audio devices.',true);return;
 }
 window.voiceStash?.stop();loopCapture=loopTakes;held=true;recordHint();
 if(explicit&&fromPlayback)preparePunch();
 const attempt=++recordingAttempt,projectId=project.id,retry=!!savingTake||transport.recording,pressToken=punchToken;
 try{
  if(explicit)window.StudioDiagnostics?.pressed();
  // Send the last wheel movement before the native recording lock takes effect.
  for(const level of mixerLevels)level.flush();
  await flushWriting();
  if(held&&attempt===recordingAttempt&&state.mode==='record'&&project?.id===projectId){
   await request('recordBegin',{projectId,attempt,retry,pressToken,loopTakes,words:selectedWords||selectedWriting()?.text||'',fromPlayback});
  }
 }catch(e){
  if(recordingAttempt===attempt){held=false;spaceGesture.cancel();recordHint();}
  toast(e.message,true);
 }finally{cancelPunch(pressToken);}
}
async function endRecording(){
 cancelPunch();
 if(!held)return;
 held=false;const attempt=++recordingAttempt;savingTake=attempt;recordHint();window.StudioDiagnostics?.released();
 try{await send('recordEnd');}
 finally{if(savingTake===attempt)savingTake=false;recordHint();}
}
let spaceFromPlayback=false;
const spaceGesture=new SpaceGesture({
 cancelled:cancelPunch,
 tap:()=>{cancelPunch();if(project)send('tapSpace');else toast('Choose an instrumental to play.');recordHint();},
 hold:()=>startRecording(spaceFromPlayback),release:endRecording
});
document.addEventListener('focusin',e=>{
 if(editable(e.target)&&spaceGesture.phase==='pending')spaceGesture.cancel();
 if(state?.mode==='record')recordHint();
});
document.addEventListener('focusout',()=>{if(state?.mode==='record')recordHint();});
document.addEventListener('keydown',e=>{
 const commandKey=e.ctrlKey||e.metaKey,key=e.key.toLowerCase(),writingShortcut=state?.mode==='write'&&commandKey&&!e.altKey&&!document.querySelector('dialog[open], [popover]:popover-open');
 if(writingShortcut&&(key==='z'||key==='y')){const redo=key==='y'||e.shiftKey;if(key==='y'&&e.shiftKey)return;e.preventDefault();e.stopPropagation();redo?redoWriting():undoWriting();return;}
 if(isSpace(e)&&!e.isComposing&&!e.altKey&&state?.mode==='record'&&!document.querySelector('dialog[open], [popover]:popover-open')){
  if(commandKey||immediateSpace){
   e.preventDefault();e.stopPropagation();
   if(!e.repeat&&!held&&!immediateSpace&&spaceGesture.phase==='idle'){
    immediateSpace=true;closeTakeMenu();startRecording(transport.playing&&!transport.recording&&!savingTake,true);
   }
   return;
  }
  if(!editable(e.target)){
   e.preventDefault();
   if(!e.repeat&&!held&&spaceGesture.phase==='idle'){
    closeTakeMenu();spaceFromPlayback=transport.playing&&!transport.recording&&!savingTake;
    if(spaceFromPlayback)preparePunch();
    spaceGesture.delay=Math.min(500,Math.max(120,state.settings?.recordHoldMs??200));
    window.StudioDiagnostics?.pressed();spaceGesture.press();recordHint();
   }
  }
 }
 if(e.key==='Escape'&&!held&&!transport.recording&&state?.mode==='record'&&e.target?.closest?.('#recordWritingSurface,.takeName')&&!document.querySelector('dialog[open], [popover]:popover-open')){
  e.preventDefault();e.stopPropagation();$('recordButton').focus({preventScroll:true});recordHint();return;
 }
 if(e.key==='Escape'&&state?.mode!=='library'){if(document.body.classList.contains('writingFocusMode')){document.body.classList.remove('writingFocusMode');$('writingFocus').setAttribute('aria-pressed','false');return;}if(!$('takeMenu').hidden){closeTakeMenu();return;}if(!document.querySelector('dialog[open], [popover]:popover-open')){spaceGesture.cancel();held=false;recordingAttempt++;send('stop');}}
 if(state?.mode==='record'&&e.ctrlKey&&!e.shiftKey&&e.key.toLowerCase()==='z'&&!editable(e.target)){e.preventDefault();send('undo');}
},true);
document.addEventListener('keyup',e=>{
 if(!isSpace(e))return;
 if(immediateSpace){immediateSpace=false;e.preventDefault();endRecording();return;}
 if(spaceGesture.phase!=='idle'){e.preventDefault();spaceGesture.lift();recordHint();}
},true);
function leaveWindow(){immediateSpace=false;savingTake=false;finishTrimEdit?.();finishReorderEdit?.(false);spaceGesture.cancel();held=false;recordingAttempt++;closeTakeMenu();recordHint();flushWriting().catch(()=>{});flushViewport().catch(()=>{});send('blur');}
window.addEventListener('blur',leaveWindow);document.addEventListener('visibilitychange',()=>{if(document.hidden)leaveWindow();});
function scheduleWritingSafetySave(){setTimeout(()=>{if(writingDrafts.size)flushWriting().catch(()=>{});scheduleWritingSafetySave();},30000);}
scheduleWritingSafetySave();
$('loopTakes').onclick=()=>{
 if(loopCapture&&held){endRecording();return;}
 if(!held&&!transport.recording&&!savingTake&&spaceGesture.phase==='idle')startRecording(false,true,true);
};
const rb=$('recordButton');rb.onpointerdown=e=>{if(e.button===0&&!held&&spaceGesture.phase==='idle'){e.preventDefault();rb.focus();rb.setPointerCapture(e.pointerId);startRecording(transport.playing&&!transport.recording&&!savingTake,true);}};rb.onpointerup=rb.onpointercancel=e=>{if(rb.hasPointerCapture(e.pointerId))endRecording();};
rb.onlostpointercapture=()=>{if(!immediateSpace&&spaceGesture.phase==='idle')endRecording();};
async function switchMode(mode){await finishTrimEdit?.();finishReorderEdit?.(false);lyricUI.close();cancelRecordingGesture();await flushWriting();await send('mode',{mode});}
function chooseAnchor(e,overview=false,lane=e.currentTarget){
 if(!project||transport.recording||held||trimDragging||e.button!==0)return;
 const position=pointerTime(e,lane,overview),v=view();
 if(overview)setViewport({zoom:project.zoom,viewStart:Math.max(0,Math.min(project.duration-v.duration,position-v.duration/2))});
 if(transport.playing)seekPlayback(position);else patch({anchor:position});
}
$('beatLane').onpointerdown=e=>chooseAnchor(e);$('ruler').onpointerdown=e=>chooseAnchor(e);$('overview').onpointerdown=e=>chooseAnchor(e,true);
$('zoom').oninput=()=>{if(!project||transport.recording||trimDragging)return;const v=view();setViewport(TimelineView.zoomAt(project.duration,project.zoom,v.start,2**Number($('zoom').value),.5));};
$('zoom').onchange=()=>flushViewport().catch(e=>toast(e.message,true));
$('fit').onclick=()=>setViewport({zoom:1,viewStart:0});$('grid').onchange=()=>patch({grid:$('grid').checked});
document.addEventListener('wheel',e=>{
 if(!e.ctrlKey)return;e.preventDefault();
 const lane=e.target.closest('.takeLane,.beatlane,.ruler');
 if(!lane||!project||transport.recording||held||trimDragging||state.mode!=='record'||!e.deltaY)return;
 closeTakeMenu();lyricUI.close();const r=lane.getBoundingClientRect(),fraction=Math.max(0,Math.min(1,(e.clientX-r.left)/r.width));
 const delta=e.deltaY*(e.deltaMode===1?16:e.deltaMode===2?r.height:1),next=project.zoom*2**(-Math.max(-600,Math.min(600,delta))/360);
 setViewport(TimelineView.zoomAt(project.duration,project.zoom,view().start,next,fraction));
},{passive:false});
$('takes').parentElement.addEventListener('scroll',scheduleTimeline,{passive:true});
$('followPlayback').onchange=()=>{recordTimeline.resetView();recordTimeline.update();updateZoomControl();scheduleTimeline();};
document.addEventListener('visibilitychange',()=>{if(!document.hidden)recordTimeline.update();});
['firstImport','importButton'].forEach(id=>$(id).onclick=()=>{$('libraryDialog').hidePopover();send('import');});
$('micStatus').onclick=()=>{if(!held&&!transport.recording)$('devicesButton').click();};
$('micStatus').title='Choose a microphone and playback device';
document.addEventListener('pointerup',event=>{
 if(state?.mode!=='record')return;
 const target=event.target?.closest?.('label')?.control??event.target;
 const field=target?.closest?.('#recordWorkspace input[type=range],#recordWorkspace input[type=checkbox],.transport input[type=checkbox]');
 if(field)requestAnimationFrame(()=>{if(document.activeElement===field)field.blur();});
});

$('libraryMode').onclick=()=>{if(state?.mode!=='library')switchMode('library');};$('recordMode').onclick=()=>switchMode('record');$('brandHome').onclick=()=>switchMode('studioHome');$('inspoMode').onclick=()=>state?.mode==='inspo'?resetInspoHub():switchMode('inspo');
$('editLyrics').onclick=()=>{writingId=selectedWriting()?.id??writingId;switchMode('write');};
$('lyricsToggle').onclick=()=>{
 if(project)return patch({lyricsVisible:!project.lyricsVisible});
 emptyLyricsVisible=!emptyLyricsVisible;render();
};
$('lyricSelect').onchange=async()=>{
 const id=$('lyricSelect').value;$('lyricSelect').blur();await flushWriting();selectedWords='';
 if(project)await patch({writingId:id||null});
 else if(id)await send('selectWriting',{id});
};
$('lyricsText').onpointerup=()=>{const selection=window.getSelection();if(selectedWriting()?.text&&selection&&$('lyricsText').contains(selection.anchorNode)&&$('lyricsText').contains(selection.focusNode)){selectedWords=selection.toString();$('clearPassage').hidden=!selectedWords;$('passageHint').textContent=selectedWords?'Selected passage will be linked to your next take.':'Select a passage to link just those words.';}};
$('clearPassage').onclick=()=>{selectedWords='';recordWritingEditor.setSelection(recordWritingEditor.getSelection().end);window.getSelection()?.removeAllRanges();updateRecordPassageHint();};
async function createWriting(){
 await flushWriting();
 selectedWords='';
 await request('newWriting');
 // The host sends the selected document before acknowledging creation.
 if(state.mode==='record')recordWritingEditor.focus();
 else writingEditor.focus();
}
$('newLyrics').onclick=$('newWriting').onclick=createWriting;
$('recordLyricsSave').onclick=async()=>{try{setWritingSaveStatus('Saving…','saving');await flushWriting();toast('Lyrics saved.');}catch{}}
$('backRecord').onclick=async()=>{
 await flushWriting();
 if(!project)emptyLyricsVisible=true;
 else if(!project.lyricsVisible)await patch({lyricsVisible:true});
 await switchMode('record');
};
function scheduleWritingSave(){
 setWritingSaveStatus('Unsaved changes','dirty');clearTimeout(saveTimer);saveTimer=setTimeout(()=>flushWriting().catch(()=>{}),1200);
}
function setWritingSaveStatus(message,status='saved'){text('saveStatus',message);text('recordLyricsSaveStatus',message);$('recordLyricsSave').dataset.status=status;$('recordLyricsSave').textContent=status==='saving'?'Saving…':status==='saved'?'Saved':'Save lyrics';}
function activeWriting(){return writingDrafts.get(writingId)??state?.writings.find(w=>w.id===writingId)??null;}
// Local English estimate only. Never overwrite a writer's syllable target.
function altSyllables(value){
 const words=value.toLowerCase().match(/[a-z]+(?:['’][a-z]+)*/g)??[];
 return words.reduce((total,word)=>{
  let w=word.replace(/['’]/g,'');
  if(w.length>3&&!/[^aeiouy]le$/.test(w))w=w.replace(/e$/,'');
  if(!/[td]ed$/.test(w))w=w.replace(/([^aeiouy])ed$/,'$1');
  return total+Math.max(1,(w.match(/[aeiouy]+/g)??[]).length);
 },0);
}
const altDrafts=new Map();
let altKey='',altSignature='',editingAlt=null;
function updateAltInput(){
 const input=$('altInput'),value=input.value.trim();
 text('altCount',value?String(altSyllables(value)||'–'):'');
 text('altAdd',editingAlt===null?'+ Add':'Save');
 $('altCancel').hidden=editingAlt===null;
 $('altAdd').disabled=input.disabled||!value;
 input.setCustomValidity('');
}
function renderLineAlts(){
 const note=activeWriting(),line=recordWritingEditor.currentLine();
 const source=recordWritingEditor.view.state.doc.line(line+1).text.trim();
 const meta=note?.lines?.[line],alts=meta?.alternatives??[];
 const key=note?note.id+':'+(meta?.id||line):'';
 const disabled=!note||!source||!!WritingDocument.parseSection(source)||transport.recording;
 const target=meta?.syllables??note?.syllables?.[line];
 const signature=JSON.stringify([key,line,source,alts,target,disabled]);
 if(signature===altSignature)return;
 const input=$('altInput'),list=$('altList');
 if(key!==altKey){
  if(altKey&&input.value)altDrafts.set(altKey,{value:input.value,editingAlt});
  const draft=altDrafts.get(key);
  input.value=draft?.value??'';editingAlt=draft?.editingAlt??null;
  altDrafts.delete(key);altKey=key;
 }
 altSignature=signature;
 text('altLine',note?'Line '+(line+1)+(source?' · '+source:''):'Choose a lyric line');
 text('altTarget',target?target+' syllables':'');
 input.disabled=disabled;
 input.placeholder=disabled?'Select a lyric line above':'Write an alternative…';
 updateAltInput();
 list.replaceChildren();
 alts.forEach((value,i)=>{
  const row=el('div','altRow'),count=el('span','altNumber',String(altSyllables(value)||'–'));
  row.title='Right-click to save this alternative to Stash';
  row.oncontextmenu=event=>recordWritingEditor.alternativeMenu(event,value);
  count.title='Estimated syllables';
  const button=(label,title,action)=>{
   const b=el('button',null,label);b.title=title;b.setAttribute('aria-label',title);
   b.disabled=disabled;b.onclick=action;return b;
  };
  row.append(count,el('span','altValue',value),
   button('Use','Swap with selected lyric',()=>handleWritingLineAction('alternative-promote',{surface:'record',line,alternative:i})),
   button('Edit','Edit alternative',()=>{editingAlt=value;input.value=value;updateAltInput();input.select();}),
   button('×','Remove alternative',()=>{
    if(editingAlt===value)$('altCancel').click();
    handleWritingLineAction('alternative-delete',{surface:'record',line,alternative:i});
   }));
  list.append(row);
 });
}
$('altInput').oninput=updateAltInput;
$('altCancel').onclick=()=>{editingAlt=null;$('altInput').value='';updateAltInput();};
$('altHeader').onclick=()=>{
 const body=$('altBody');body.hidden=!body.hidden;
 $('altHeader').setAttribute('aria-expanded',String(!body.hidden));
 text('altArrow',body.hidden?'⌃':'⌄');
};
$('altForm').onsubmit=e=>{
 e.preventDefault();
 const note=activeWriting(),line=recordWritingEditor.currentLine(),input=$('altInput'),value=input.value.trim();
 if(!note||!value||input.disabled||transport.recording)return;
 const lines=LyricLines.lineData(note.text,note.syllables,note.lines),alts=lines[line].alternatives;
 const index=editingAlt===null?alts.length:alts.indexOf(editingAlt);
 if(index<0||index>=20||alts.some((v,i)=>i!==index&&v===value)){
  input.setCustomValidity(index<0?'Choose the alternative again.':index>=20?'This line has 20 alternatives. Edit or remove one first.':'Already listed for this line.');
  input.reportValidity();return;
 }
 alts[index]=value;
 $('altCancel').click();
 applyWritingDraft(note.text,lines,null,'record');
 $('altList').scrollTop=$('altList').scrollHeight;
 input.focus();
};
function writingSnapshot(note=activeWriting(),focus=null,surface='editor'){
 if(!note)return null;const text=String(note.text??''),lines=WritingDocument.normalizeMeta(text,note.lines??[]);
 if(!focus){if(surface==='editor'&&document.activeElement===$('writingTitle'))focus={surface:'title',start:$('writingTitle').selectionStart??0,end:$('writingTitle').selectionEnd??0};else{const selection=editorForSurface(surface).getSelection();focus={surface,start:selection.start,end:selection.end};}}
 return {title:String(note.title??''),text,lines,syllables:lines.map(x=>x.syllables),focus:{surface:focus.surface==='title'?'title':surface,start:Math.max(0,Number(focus.start)||0),end:Math.max(0,Number(focus.end)||0)}};
}
function writingChangeGroup(update){
 const has=name=>update?.transactions?.some(transaction=>transaction.isUserEvent?.(name));
 if(has('input.type'))return 'editor-type';if(has('delete.backward'))return 'editor-backspace';if(has('delete.forward'))return 'editor-delete';return null;
}
function renderWritingHistory(){const undo=writingHistory.canUndo(writingId),redo=writingHistory.canRedo(writingId),locked=transport.recording;for(const prefix of ['writing','recordWriting']){const undoButton=$(prefix+'Undo'),redoButton=$(prefix+'Redo');undoButton.disabled=locked||!undo||!activeWriting();redoButton.disabled=locked||!redo||!activeWriting();undoButton.title=undo?'Undo (Ctrl+Z)':'Nothing to undo';redoButton.title=redo?'Redo (Ctrl+Shift+Z or Ctrl+Y)':'Nothing to redo';}}
function restoreWritingSnapshot(snapshot,surface=snapshot?.focus?.surface==='record'?'record':'editor'){
 const previous=activeWriting();if(!previous||!snapshot)return false;const lines=WritingDocument.normalizeMeta(snapshot.text,snapshot.lines),draft={...previous,title:snapshot.title,text:snapshot.text,lines,syllables:lines.map(x=>x.syllables)};
 writingDrafts.set(writingId,draft);$('writingTitle').value=draft.title;lyricUI.renderEditor(writingWithContext(draft));lyricUI.renderEditor(writingWithContext(draft),'record');renderLyrics();renderWriting();scheduleWritingSave();
 requestAnimationFrame(()=>{const focus=snapshot.focus??{surface,start:0,end:0};if(focus.surface==='title'){$('writingTitle').focus();$('writingTitle').setSelectionRange(Math.min(draft.title.length,focus.start),Math.min(draft.title.length,focus.end));}else{const editor=editorForSurface(surface);editor.setSelection(Math.min(draft.text.length,focus.start),Math.min(draft.text.length,focus.end));editor.focus();}});return true;
}
function undoWriting(surface='editor'){const current=writingSnapshot(activeWriting(),null,surface),snapshot=writingHistory.undo(writingId,current);if(snapshot)restoreWritingSnapshot(snapshot,surface);else renderWritingHistory();return true;}
function redoWriting(surface='editor'){const current=writingSnapshot(activeWriting(),null,surface),snapshot=writingHistory.redo(writingId,current);if(snapshot)restoreWritingSnapshot(snapshot,surface);else renderWritingHistory();return true;}
function lineOffset(value,index){const rows=LyricLines.lines(value);let offset=0;for(let i=0;i<Math.max(0,Math.min(index,rows.length-1));i++)offset+=rows[i].length+1;return offset;}
function queueWriting(value=writingEditor.getValue(),hint=null,historyGroup=null,beforeSnapshot=null,surface='editor'){
 if(!writingId)return;
 const previous=activeWriting()??lyricUI.editing,text=String(value),lines=LyricLines.reconcileLines(previous?.text??'',text,previous?.lines??[],previous?.syllables??[],hint??lyricEditHint);lyricEditHint=null;
 const draft={originalBpm:previous?.originalBpm,id:writingId,title:surface==='record'?previous?.title??'Untitled writing':$('writingTitle').value,text,lines,syllables:lines.map(x=>x.syllables),revisions:previous?.revisions??[]};
 writingHistory.record(writingId,beforeSnapshot??writingSnapshot(previous,null,surface),writingSnapshot(draft,null,surface),{group:historyGroup});writingDrafts.set(writingId,draft);lyricUI.renderEditor(writingWithContext(draft));lyricUI.renderEditor(writingWithContext(draft),'record');renderLyrics();renderWritingHistory();
 const words=text.replace(/^#.*$/gm,'').trim().split(/\s+/).filter(Boolean).length;$('wordCount').textContent=words+' words';scheduleWritingSave();
}
function applyWritingDraft(text,lines,cursorLine=null,surface='editor',cursorEnd=false){
 const previous=activeWriting();if(!previous)return;
 const normalized=WritingDocument.normalizeMeta(text,lines),draft={...previous,title:surface==='record'?previous.title:$('writingTitle').value,text,lines:normalized,syllables:normalized.map(x=>x.syllables)},editor=editorForSurface(surface);
 const cursor=cursorLine==null?editor.getSelection().end:lineOffset(text,cursorLine)+(cursorEnd?LyricLines.lines(text)[cursorLine].length:0);writingHistory.record(writingId,writingSnapshot(previous,null,surface),writingSnapshot(draft,{surface,start:cursor,end:cursor},surface));
 writingDrafts.set(writingId,draft);lyricUI.renderEditor(writingWithContext(draft));lyricUI.renderEditor(writingWithContext(draft),'record');renderLyrics();renderWriting();scheduleWritingSave();if(cursorLine!=null&&cursorEnd){editor.setSelection(cursor);editor.focus();}else if(cursorLine!=null)requestAnimationFrame(()=>editor.setCursorLine(cursorLine));
}
function setLineTarget(target,count){
 const note=writingDrafts.get(target.id)??state.writings.find(w=>w.id===target.id);if(!note)return;
 if(LyricLines.lines(note.text).join('\n')!==target.text){toast('That line changed. Click its syllable marker again.');return;}
 const lines=LyricLines.lineData(note.text,note.syllables,note.lines);lines[target.line].syllables=count;const syllables=lines.map(x=>x.syllables);
 const surface=target.surface==='record'?'record':'editor',draft={...note,syllables,lines};writingHistory.record(note.id,writingSnapshot(note,null,surface),writingSnapshot(draft,null,surface));writingDrafts.set(note.id,draft);lyricHistory.remember(note.id,note.text,syllables);
 if(note.id===writingId){lyricUI.renderEditor(draft);lyricUI.renderEditor(draft,'record');renderWritingHistory();}renderLyrics();scheduleWritingSave();
}
function flushWriting(){
 clearTimeout(saveTimer);if(!state)return Promise.resolve();if(writingSave)return writingSave;
 writingSave=(async()=>{
  try{
   while(writingDrafts.size){const draft=writingDrafts.values().next().value;const saved=await request('writing',draft);
     const current=state.writings.find(w=>w.id===draft.id);
     if(current)Object.assign(current,saved??draft);
     if(writingDrafts.get(draft.id)===draft)writingDrafts.delete(draft.id);}
   setWritingSaveStatus('Saved just now','saved');
  }catch(e){setWritingSaveStatus('Not saved — tap Save to retry','error');toast(e.message,true);throw e;}
 })().finally(()=>{writingSave=null;});return writingSave;
}
window.musicLabDraft=()=>{const surface=state?.mode==='record'?'record':'editor',editor=editorForSurface(surface),note=activeWriting()??lyricUI.editings?.[surface]??lyricUI.editing,text=editor.getValue(),lines=LyricLines.lineData(text,note?.syllables,note?.lines);return {id:writingId,title:surface==='record'?note?.title??'Untitled writing':$('writingTitle').value,text,syllables:lines.map(x=>x.syllables),lines};};
window.musicLabDrafts=()=>{
 const drafts=new Map(writingDrafts);
 // Home and Library know the selected ID, but their editors can be empty
 // or still contain the previous document. Never pair that text with this ID.
 const record=state?.mode==='record',visible=record||state?.mode==='write';
 if(visible&&writingId&&!drafts.has(writingId)){
  const editor=record?recordWritingEditor:writingEditor,note=activeWriting();
  if(note&&editor.noteId===writingId&&(!record||!project||selectedWriting()?.id===writingId)&&
     (editor.getValue()!==note.text||!record&&$('writingTitle').value!==note.title))
   drafts.set(writingId,window.musicLabDraft());
 }
 return [...drafts.values()];
};
$('writingTitle').onbeforeinput=e=>{const type=String(e.inputType??''),group=/^insert(?:Text|CompositionText)$/.test(type)?'title-type':type==='deleteContentBackward'?'title-backspace':type==='deleteContentForward'?'title-delete':null;writingTitleBeforeInput={snapshot:writingSnapshot(),group};};
$('writingTitle').oninput=()=>{const before=writingTitleBeforeInput;writingTitleBeforeInput=null;queueWriting(writingEditor.getValue(),null,before?.group??null,before?.snapshot??null);};$('writingSearch').oninput=renderWriting;
$('lineActions').onclick=e=>{const action=e.target.closest('[data-line-action]')?.dataset.lineAction;if(action)handleWritingLineAction(action,{line:Number($('lineActions').dataset.line),surface:$('lineActions').dataset.surface});};
$('alternativeQuick').onsubmit=e=>{e.preventDefault();const text=$('alternativeText').value.trim(),line=Number($('alternativeQuick').dataset.line),surface=$('alternativeQuick').dataset.surface;if(text)handleWritingLineAction('alternative-add',{line,text,surface});$('alternativeQuick').hidden=true;};
$('cancelAlternative').onclick=()=>$('alternativeQuick').hidden=true;
let writingSectionSurface='editor';
function toggleWritingSectionMenu(anchor,surface){const menu=$('writingSectionMenu'),r=anchor.getBoundingClientRect();writingSectionSurface=surface;menu.hidden=!menu.hidden;if(!menu.hidden){menu.style.left=Math.max(8,Math.min(r.left,innerWidth-menu.offsetWidth-8))+'px';menu.style.top=Math.min(innerHeight-menu.offsetHeight-8,r.bottom+6)+'px';}}
$('insertSection').onclick=e=>{e.stopPropagation();toggleWritingSectionMenu($('insertSection'),'editor');};$('recordInsertSection').onclick=e=>{e.stopPropagation();toggleWritingSectionMenu($('recordInsertSection'),'record');};
document.querySelectorAll('[data-writing-section]').forEach(button=>button.onclick=()=>{const note=writingDrafts.get(writingId)??state.writings.find(w=>w.id===writingId);if(!note)return;const editor=editorForSurface(writingSectionSurface),result=WritingDocument.insertSection(note.text,LyricLines.lineData(note.text,note.syllables,note.lines),editor.currentLine(),button.dataset.writingSection);$('writingSectionMenu').hidden=true;applyWritingDraft(result.text,result.lines,result.index,writingSectionSurface);});
document.addEventListener('pointerdown',e=>{if(!e.target.closest('#writingSectionMenu,#insertSection'))$('writingSectionMenu').hidden=true;if(!e.target.closest('#alternativeQuick,[data-line-action="alternative"]'))$('alternativeQuick').hidden=true;});
$('rhymeColours').onclick=()=>autoRhymeColours('editor');$('recordRhymeColours').onclick=()=>autoRhymeColours('record');
$('writingFocus').onclick=()=>{const active=!document.body.classList.contains('writingFocusMode');document.body.classList.toggle('writingFocusMode',active);$('writingFocus').setAttribute('aria-pressed',String(active));$('writingFocus').title=active?'Exit focus mode (Esc)':'Distraction-free focus mode';requestAnimationFrame(()=>writingEditor.focus());};
$('fontDown').onclick=()=>updateWritingAppearance({writingFontSize:Math.max(16,state.settings.writingFontSize-1)});$('fontUp').onclick=()=>updateWritingAppearance({writingFontSize:Math.min(30,state.settings.writingFontSize+1)});
$('lineSpacing').onclick=()=>{const choices=[1.55,1.8,2.05],current=choices.findIndex(x=>Math.abs(x-state.settings.writingLineHeight)<.05);updateWritingAppearance({writingLineHeight:choices[(current+1)%choices.length]});};
$('pageAlign').onclick=()=>updateWritingAppearance({writingPageAlignment:state.settings.writingPageAlignment==='left'?'center':'left'});
$('writingUndo').onclick=()=>undoWriting('editor');$('writingRedo').onclick=()=>redoWriting('editor');$('recordWritingUndo').onclick=()=>undoWriting('record');$('recordWritingRedo').onclick=()=>redoWriting('record');
$('recordLyricsFont').onchange=()=>updateWritingAppearance({lyricFontFamily:$('recordLyricsFont').value});$('recordLyricsFontSize').onchange=()=>updateWritingAppearance({writingFontSize:Number($('recordLyricsFontSize').value)+recordFontReduction});$('recordLyricsLineHeight').onchange=()=>updateWritingAppearance({writingLineHeight:Number($('recordLyricsLineHeight').value)});$('recordLyricsTheme').onchange=()=>updateWritingAppearance({lyricPageTheme:$('recordLyricsTheme').value});$('recordLyricsRuled').onchange=()=>updateWritingAppearance({lyricRuled:$('recordLyricsRuled').checked});$('recordLyricsMargin').onchange=()=>updateWritingAppearance({lyricMarginGuide:$('recordLyricsMargin').checked});
$('writingVersions').onclick=async()=>{await flushWriting();const note=state.writings.find(w=>w.id===writingId),list=$('writingVersionsList');list.replaceChildren();if(!note?.revisions?.length)list.append(el('p','muted','Your first previous version will appear after you edit and autosave this writing.'));for(const revision of note?.revisions??[]){const row=el('div','writingVersion'),info=el('div');info.append(el('strong',null,new Date(revision.created).toLocaleString()),el('span',null,revision.text.split('\n').find(x=>x.trim()&&!WritingDocument.parseSection(x))||'Blank writing'));const restore=el('button',null,'Restore');restore.onclick=async()=>{await send('restoreWritingRevision',{id:note.id,revisionId:revision.id});$('writingVersionsDialog').close();toast('Previous version restored. Your current draft was kept in history.');};row.append(info,restore);list.append(row);}show('writingVersionsDialog');};
$('closeRhymes').onclick=()=>{$('rhymeDrawer').hidden=true;$('writeWorkspace').classList.remove('rhyme-open');writingEditor.focus();};
$('closeRecordRhymes').onclick=()=>{$('recordRhymeDialog').close();recordWritingEditor.focus();};
document.querySelectorAll('#rhymeTabs [data-rhyme-tab]').forEach(button=>button.onclick=()=>{rhymeState.tab=button.dataset.rhymeTab;renderRhymeDrawer();});
document.querySelectorAll('#recordRhymeTabs [data-record-rhyme-tab]').forEach(button=>button.onclick=()=>{rhymeState.tab=button.dataset.recordRhymeTab;renderRhymeDrawer();});
document.querySelectorAll('#rhymeDrawer [data-rhyme-provider],#recordRhymeDialog [data-rhyme-provider]').forEach(button=>button.onclick=()=>send('rhymeLookup',{word:rhymeState.word,provider:button.dataset.rhymeProvider}));
document.querySelectorAll('[data-filter]').forEach(b=>b.onclick=async()=>{await patch({filter:b.dataset.filter});});$('takePerformerFilter').onchange=()=>{$('takePerformerFilter').blur();patch({performerFilter:$('takePerformerFilter').value});};
$('undoButton').onclick=()=>send('undo');$('emptyTrash').onclick=()=>send('emptyTrash');
$('restartButton').onclick=async()=>{if(!project||transport.recording||held)return;spaceGesture.cancel();await flushViewport();send('restart');};
$('playButton').onclick=()=>send('play');$('stopButton').onclick=()=>{spaceGesture.cancel();held=false;recordingAttempt++;send('stop');};
$('loopButton').onclick=()=>transport.takeLoop?send('stop'):patch({loop:!project?.loop});$('loopButton').oncontextmenu=e=>{e.preventDefault();openTempo();};
$('hearVocals').onchange=()=>send('hearVocals',{enabled:$('hearVocals').checked});
function mixerLevel(id,readoutId,label,initial){
 const slider=$(id),readout=$(readoutId),container=slider.closest('.level');
 const max=Number(slider.max),unity=1/max;
 slider.style.setProperty('--unity','calc('+unity*100+'% + '+(1-2*unity)*6+'px)');
 slider.title='Scroll to adjust · Shift + scroll for 5% steps · Double-click for 100%';
 let dragging=false,owner=null,pending=null,writing=false,timer=0;
 function display(value){
  slider.value=String(value);
  const percent=Math.round(Number(slider.value)*100)+'%';
  slider.setAttribute('aria-valuetext',percent);
  slider.style.setProperty('--gain',Number(slider.value)/max*100+'%');
  readout.textContent=percent;
  readout.setAttribute('aria-label',label+' '+percent+' · Reset to 100%');
  readout.classList.toggle('unity',Number(slider.value)===1);
 }
 // Keep the latest wheel movement visible through the native state replies.
 async function flush(){
  clearTimeout(timer);timer=0;
  if(!pending||writing)return;
  const change=pending;pending=null;writing=true;
  try{await patch({[id]:change.value},change.project);}
  finally{
   writing=false;
   if(pending&&!timer)flush();
   else if(!pending&&!dragging&&owner===project?.id)display(project[id]??initial);
  }
 }
 function commit(value,scroll=false){
  if(!project||held||transport.recording)return;
  display(value);owner=project.id;
  pending={project:owner,value:Number(slider.value)};
  if(!scroll)flush();else if(!timer)timer=setTimeout(flush,55);
 }
 slider.addEventListener('pointerdown',()=>{dragging=true;owner=project?.id;});
 for(const event of ['pointerup','pointercancel','lostpointercapture'])slider.addEventListener(event,()=>{dragging=false;});
 slider.oninput=()=>{
  const value=Number(slider.value);
  display(dragging&&Math.abs(value-1)<.025?1:value);
 };
 slider.onchange=()=>{dragging=false;commit(Number(slider.value));};
 slider.ondblclick=readout.onclick=()=>commit(1);
 container.addEventListener('wheel',event=>{
  const delta=event.deltaY||(event.shiftKey&&event.deltaX);
  if(!project||held||transport.recording||!delta||event.ctrlKey||event.metaKey)return;
  event.preventDefault();
  const current=Math.round(Number(slider.value)*100);
  const next=Math.max(0,Math.min(max*100,current-Math.sign(delta)*(event.shiftKey?5:1)));
  if(next!==current)commit(next/100,true);
 },{passive:false});
 return {
  flush,
  setDisabled(disabled){
   if(slider.disabled!==disabled)slider.disabled=readout.disabled=disabled;
  },
  render(){
   if(owner!==project?.id){dragging=false;if(pending)flush();}
   if(owner!==project?.id||(!pending&&!writing&&!dragging))display(project?.[id]??initial);
  }
 };
}
const mixerLevels=[mixerLevel('beatGain','beatValue','Beat',.75),mixerLevel('vocalGain','vocalValue','Vocals',1)];
$('takeGain').onchange=()=>send('take',{id:detailTake.id,gain:Number($('takeGain').value)});$('restoreTrim').onclick=()=>{send('take',{id:detailTake.id,trimStart:0,trimEnd:detailTake.duration});$('takeDialog').close();};$('deleteTake').onclick=()=>{send('take',{id:detailTake.id,deleted:!detailTake.deleted});$('takeDialog').close();};
$('takeSpeakerVersion').onclick=()=>{if(detailTake.cleanAvailable)send('take',{id:detailTake.id,useClean:!detailTake.useClean});else send('speakerClean',{projectId:detailTake.projectId,id:detailTake.id});$('takeDialog').close();};
$('monitor').onchange=()=>send('monitor',{enabled:$('monitor').checked});
function renderTempoEstimate(){
 const analysis=project.analysis,detected=analysis?.bpm,offset=analysis?.downbeats?.[0]??0;
 const c=confidence(analysis?.tempoConfidence??0);
 const estimate=$('tempoConfidence');
 estimate.className='analysisConfidence '+(detected?c.className:'');
 const alternate=analysis?.alternateBpm;
 estimate.textContent=detected
  ?`Detected ${detected} BPM · ${c.word}${alternate?' · '+(alternate>detected?'Double':'Half')+' time '+alternate+' BPM':''}`
  :analysis?'No steady pulse found. Tap along or enter a BPM.':'Reanalyse to check the tempo of this instrumental.';
 $('useTempo').hidden=!detected;
 $('useTempo').disabled=Number($('bpm').value)===detected&&Math.abs(Number($('gridOffset').value)-offset)<.0005;
}
function useTempoEstimate(){
 const a=project.analysis;
 if(!a?.bpm)return;
 $('bpm').value=a.bpm;
 $('gridOffset').value=(a.downbeats?.[0]??0).toFixed(3);
 renderTempoEstimate();
}
function openTempo(){
 if(!project)return;
 taps=[];
 for(const id of ['bpm','gridOffset','loopStart','loopEnd'])$(id).value=project[id];
 renderTempoEstimate();
 if(!$('reanalyze').disabled)text('tempoStatus',project.bpmEstimated?'':`Saved grid · ${project.bpm} BPM`);
 show('bpmDialog');
}
$('useTempo').onclick=useTempoEstimate;
$('reanalyze').onclick=async()=>{
 const id=project.id,prior=project.analysis?.bpm;
 const controls=$('bpmDialog').querySelectorAll('input,button:not([data-close])');
 for(const control of controls)control.disabled=true;
 text('reanalyze','Analysing…');
 text('tempoStatus','Checking the pulse across multiple bars…');
 try{
  await request('reanalyze',featureArgs());
  if(id!==project?.id||!$('bpmDialog').open)return;
  const bpm=project.analysis?.bpm;
  if(!bpm){renderTempoEstimate();text('tempoStatus','Analysis complete. Your grid is unchanged.');return;}
  useTempoEstimate();
  const result=prior===bpm?`Same tempo found · ${bpm} BPM.`:prior?`Estimate changed from ${prior} to ${bpm} BPM.`:`Found ${bpm} BPM.`;
  text('tempoStatus',result+' Save grid to apply this tempo and downbeat.');
 }catch(error){text('tempoStatus',error.message);}
 finally{
  for(const control of controls)control.disabled=false;
  text('reanalyze','Reanalyse instrumental');
  if($('bpmDialog').open&&project)renderTempoEstimate();
 }
};
$('bpmButton').onclick=openTempo;
let taps=[];
$('tapTempo').onclick=()=>{
 const now=performance.now();
 if(taps.length&&now-taps[taps.length-1]>2500)taps=[];
 taps.push(now);taps=taps.slice(-9);
 if(taps.length>1){
  $('bpm').value=(60000*(taps.length-1)/(now-taps[0])).toFixed(1);
  renderTempoEstimate();
 }
};
$('bpm').oninput=$('gridOffset').oninput=renderTempoEstimate;
$('saveTempo').onclick=()=>{
 patch({bpm:Number($('bpm').value),bpmEstimated:false,gridOffset:Number($('gridOffset').value),loopStart:Number($('loopStart').value),loopEnd:Number($('loopEnd').value)});
 $('bpmDialog').close();
};
$('exportButton').onclick=()=>openExport();$('backupButton').onclick=()=>{$('libraryDialog').hidePopover();send('backup');};$('restoreButton').onclick=()=>{$('libraryDialog').hidePopover();send('restore');};$('openLibrary').onclick=()=>send('openLibrary');
function setRecordLyricsWidth(value,save=false){const workspace=$('recordWorkspace'),bounds=workspace.getBoundingClientRect(),width=Math.round(Math.max(320,Math.min(800,bounds.width-520,value)));workspace.style.setProperty('--record-lyrics-width',width+'px');recordSplitHandle.setAttribute('aria-valuemin','320');recordSplitHandle.setAttribute('aria-valuemax',String(Math.max(320,Math.min(800,Math.round(bounds.width-520)))));recordSplitHandle.setAttribute('aria-valuenow',String(width));recordSplitHandle.setAttribute('aria-valuetext',width+' pixels wide');if(state?.settings)state.settings.recordLyricsWidth=width;if(save)send('recordLayout',{lyricsWidth:width});return width;}
recordSplitHandle.onpointerdown=event=>{if(event.button!==0)return;event.preventDefault();recordSplitHandle.setPointerCapture(event.pointerId);document.body.classList.add('resizingRecordSplit');};
recordSplitHandle.onpointermove=event=>{if(!recordSplitHandle.hasPointerCapture(event.pointerId))return;const bounds=$('recordWorkspace').getBoundingClientRect();setRecordLyricsWidth(bounds.right-event.clientX);};
const finishRecordResize=event=>{if(!recordSplitHandle.hasPointerCapture(event.pointerId))return;recordSplitHandle.releasePointerCapture(event.pointerId);document.body.classList.remove('resizingRecordSplit');setRecordLyricsWidth(state?.settings?.recordLyricsWidth??480,true);};recordSplitHandle.onpointerup=finishRecordResize;recordSplitHandle.onpointercancel=finishRecordResize;
recordSplitHandle.onkeydown=event=>{if(!['ArrowLeft','ArrowRight','Home','End'].includes(event.key))return;event.preventDefault();const current=state?.settings?.recordLyricsWidth??480,next=event.key==='Home'?320:event.key==='End'?800:current+(event.key==='ArrowLeft'?16:-16);setRecordLyricsWidth(next,true);};
const timelineResize=new ResizeObserver(scheduleTimeline);
timelineResize.observe($('recordWorkspace'));timelineResize.observe($('beatLane'));
new ResizeObserver(()=>{if(state)renderWritingPlayer();}).observe($('writingPlayer'));
if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',()=>send('hello'),{once:true});
else send('hello');
