'use strict';
let effectsTarget=null,effectsDraft=null,effectsPending=0,effectsWrites=new Set(),effectsRevision=0,effectsError=false,effectsDirty=false,sectionTarget=null,sectionSaving=false,phoneShareActive=false,phoneShareKind='audio',lyricShareActive=false,lyricShareWritingId=null,lyricShareData=null;
const pitchNames=['C','C#','D','D#','E','F','F#','G','G#','A','A#','B'];
function confidence(value){return value>=.62?{word:'High confidence',className:'high'}:value<.34?{word:'Low confidence — check it by ear',className:'low'}:{word:'Moderate confidence',className:''};}
function pitchIndex(key){return pitchNames.indexOf((key??'').replace('Db','C#').replace('Eb','D#').replace('Gb','F#').replace('Ab','G#').replace('Bb','A#'));}
function keyName(key,scale){return key?`${key} ${scale==='minor'?'minor':'major'}`:'Unknown key';}
function camelot(key,scale){const pc=pitchIndex(key),minor=['5A','12A','7A','2A','9A','4A','11A','6A','1A','8A','3A','10A'],major=['8B','3B','10B','5B','12B','7B','2B','9B','4B','11B','6B','1B'];return pc<0?'':(scale==='minor'?minor:major)[pc];}
function scaleNotes(key,scale){const pc=pitchIndex(key);if(pc<0)return '—';const intervals=scale==='minor'?[0,2,3,5,7,8,10]:[0,2,4,5,7,9,11];return intervals.map(x=>pitchNames[(pc+x)%12]).join(' · ');}
function regionAt(time){return project?.analysis?.keyRegions?.find(r=>time>=r.start&&time<r.end);}
const descriptions={slap:'Warm saturation with a short slapback echo.',disco:'A shimmery, delayed double.',hard_tune:'Fast pitch correction to the chosen key and scale. Applied to saved audio.',robot:'Metallic ring modulation.',helium:'Five semitones higher, with the same timing.',dry:'The original recording, without vocal processing.',clean:'Rumble cleanup, gentle EQ, compression and softer harsh consonants.',punchy:'A firmer, more forward voice with parallel compression and light saturation.',spacey:'A clear voice with filtered, tempo-synced echo and a short room sound.'};
function featureArgs(values={}){return {projectId:project?.id,...values};}
function openEffects(t){
 if(!t||t.deleted||!project)return;
 $('takeDialog').close();effectsRevision++;effectsError=false;effectsDirty=false;effectsTarget={id:t.id,projectId:project.id};effectsDraft={preset:'dry',amount:.65,bypassed:false,...t.effects};
 $('effectsTitle').textContent=t.name;$('effectBeat').checked=true;show('effectsDialog');renderEffectControls();
 send('effectsPreview',{...effectsTarget,withBeat:true,toggle:false});
}
function renderEffectControls(){
 if(!effectsDraft)return;const f=effectsDraft;
 setValue('effectPreset',f.preset);setValue('effectKey',f.key??0);setValue('effectScale',f.scale??'major');$('effectTuning').hidden=f.preset!=='hard_tune';setValue('effectAmount',Math.round(f.amount*100));
 setValue('effectAmountValue',Math.round(f.amount*100));$('effectAmountValue').disabled=f.preset==='dry';text('effectDescription',descriptions[f.preset]??descriptions.dry);
 $('effectAmount').disabled=f.preset==='dry';$('effectOriginal').disabled=$('effectProcessed').disabled=f.preset==='dry';
 $('effectOriginal').setAttribute('aria-pressed',String(f.bypassed||f.preset==='dry'));$('effectProcessed').setAttribute('aria-pressed',String(!f.bypassed&&f.preset!=='dry'));
 text('effectSaveStatus',effectsPending?'Saving…':effectsDirty?'Adjusting…':effectsError?'Could not save — change the control to retry':'Saved');
}
function saveEffects(values){
 if(!effectsTarget)return Promise.resolve();Object.assign(effectsDraft,values);effectsDirty=false;const args={...effectsTarget,...effectsDraft},revision=++effectsRevision;effectsPending++;renderEffectControls();
 const pending=request('effects',args).then(()=>{if(revision===effectsRevision)effectsError=false;}).catch(e=>{if(revision===effectsRevision)effectsError=true;toast(e.message,true);throw e;}).finally(()=>{effectsPending--;effectsWrites.delete(pending);if(!effectsPending)renderEffectControls();});
 effectsWrites.add(pending);return pending;
}
$('effectKey').onchange=()=>saveEffects({key:Number($('effectKey').value)}).catch(()=>{});
$('effectScale').onchange=()=>saveEffects({scale:$('effectScale').value}).catch(()=>{});
$('effectPreset').onchange=()=>saveEffects({preset:$('effectPreset').value,bypassed:false}).catch(()=>{});
function editAmount(id){const amount=Math.round(Math.max(0,Math.min(100,Number($(id).value)||0)));effectsDraft.amount=amount/100;effectsDirty=true;setValue(id==='effectAmount'?'effectAmountValue':'effectAmount',amount);text('effectSaveStatus','Adjusting…');}
$('effectAmount').oninput=()=>editAmount('effectAmount');
$('effectAmountValue').oninput=()=>editAmount('effectAmountValue');
$('effectAmount').onchange=()=>saveEffects({amount:Number($('effectAmount').value)/100}).catch(()=>{});
$('effectAmountValue').onchange=()=>{const amount=Math.round(Math.max(0,Math.min(100,Number($('effectAmountValue').value)||0)));$('effectAmountValue').value=amount;setValue('effectAmount',amount);saveEffects({amount:amount/100}).catch(()=>{});};
$('effectOriginal').onclick=()=>saveEffects({bypassed:true}).catch(()=>{});
$('effectProcessed').onclick=()=>saveEffects({bypassed:false}).catch(()=>{});
$('effectPreview').onclick=async()=>{try{if(effectsDirty)await saveEffects({});await request('effectsPreview',{...effectsTarget,withBeat:$('effectBeat').checked});}catch(e){toast(e.message,true);}};
$('effectBeat').onchange=()=>send('effectsPlayback',{...effectsTarget,withBeat:$('effectBeat').checked});
$('effectDefault').onclick=async()=>{try{if(effectsDirty)await saveEffects({});await Promise.all(effectsWrites);await request('effectsDefault',effectsTarget);}catch(e){toast(e.message,true);}};
$('effectsDialog').addEventListener('close',()=>{if(effectsDirty)saveEffects({}).catch(()=>{});send('endEffects');});
$('menuEffects').onclick=()=>openEffects(contextTake);
$('takeEffects').onclick=()=>openEffects(project?.takes.find(t=>t.id===detailTake?.id));
function comparisonOptions(a,b){
 const takes=(project?.takes??[]).filter(t=>!t.deleted),choice=WorkflowChoices.pair(takes,a,b);
 for(const [id,chosen] of [['compareSelectA',choice.a],['compareSelectB',choice.b]]){
  $(id).replaceChildren();for(const t of takes){const item=option(t.id,`${t.name} · ${fmt(t.start+t.trimStart)}`);item.disabled=id==='compareSelectB'&&t.id===choice.a;$(id).append(item);}$(id).value=chosen;
 }
 return choice;
}
function openComparison(t){
 if(!project||project.takes.filter(t=>!t.deleted).length<2)return;
 comparisonOptions(t?.id??state.currentTake);$('compareBeat').checked=$('compareMatch').checked=true;show('compareDialog');playComparison('A');
}
function playComparison(side){
 const a=$('compareSelectA').value,b=$('compareSelectB').value;if(!a||!b||a===b){toast('Choose two different recordings.');return;}
 return send('compare',featureArgs({a,b,side,withBeat:$('compareBeat').checked,match:$('compareMatch').checked}));
}
$('compareButton').onclick=()=>openComparison();$('menuCompare').onclick=()=>openComparison(contextTake);
$('compareA').onclick=()=>playComparison('A');$('compareB').onclick=()=>playComparison('B');
$('compareSelectA').onchange=()=>{comparisonOptions($('compareSelectA').value,$('compareSelectB').value);playComparison('A');};
$('compareSelectB').onchange=()=>{if($('compareSelectA').value===$('compareSelectB').value){comparisonOptions($('compareSelectB').value);toast('Choose a different take for B.');}playComparison('B');};
$('compareBeat').onchange=$('compareMatch').onchange=()=>{if(transport.playing&&transport.playKind==='comparison')playComparison(state?.comparison?.side??'A');};
$('comparePause').onclick=()=>transport.playing&&transport.playKind==='comparison'?send('stop'):playComparison(state?.comparison?.side??'A');
$('compareDialog').addEventListener('close',()=>send('endCompare'));
function openSection(marker=null){
 if(!project)return;sectionTarget={projectId:project.id,id:marker?.id??''};
 text('sectionTitle',marker?'Edit section':'Add section');$('sectionName').value=marker?.name??'';
 text('sectionError','');
 const max=Math.floor(Math.max(0,project.duration-.001)*1000)/1000;
 $('sectionPosition').value=Math.min(max,marker?.position??(transport.playing?transport.position:project.anchor)).toFixed(3);
 $('sectionPosition').max=max;$('sectionDelete').hidden=!marker;show('sectionDialog');$('sectionName').focus();
}
$('addSection').onclick=()=>openSection();
$('sectionForm').onsubmit=async e=>{e.preventDefault();if(sectionSaving)return;sectionSaving=true;$('sectionSave').disabled=true;try{await request('markerSave',{...sectionTarget,name:$('sectionName').value,position:Number($('sectionPosition').value)});$('sectionDialog').close();}catch(e){text('sectionError',e.message);}finally{sectionSaving=false;$('sectionSave').disabled=false;}};
$('sectionDelete').onclick=async()=>{try{await request('markerDelete',sectionTarget);$('sectionDialog').close();}catch(e){toast(e.message,true);}};
function renderFeatures(){
 $('sectionList').replaceChildren();$('addSection').disabled=!project;
 const markers=project?.markers??[];
 if(!markers.length)$('sectionList').append(el('span','small muted','Verse, hook, bridge…'));
 for(const marker of markers){
  const region=regionAt(marker.position),regionText=region&&region.confidence>=.34?` · ${keyName(region.key,region.scale)}`:'';
  const b=el('button','sectionChip',marker.name);b.title=`${fmt(marker.position,true)}${regionText} · Right-click to rename or move`;b.setAttribute('aria-label',`Jump to ${marker.name} at ${fmt(marker.position,true)}${regionText}`);
  b.onclick=async()=>{await flushViewport();await send('markerJump',featureArgs({id:marker.id}));};
  b.oncontextmenu=e=>{e.preventDefault();openSection(marker);};$('sectionList').append(b);
 }
 $('compareButton').disabled=(project?.takes.filter(t=>!t.deleted).length??0)<2;
 const analysis=project?.analysis,keyButton=$('keyButton');keyButton.disabled=!project;
 keyButton.textContent=analysis?.key?`${analysis.key}${analysis.scale==='minor'?'m':''} · ${camelot(analysis.key,analysis.scale)}`:'Analyse key';
 keyButton.classList.toggle('confident',(analysis?.keyConfidence??0)>=.34);keyButton.classList.toggle('uncertain',!!analysis&&(analysis.keyConfidence??0)<.34);
 renderFeatureTransport();
}
function renderFeatureTransport(){
 const comparing=transport.playing&&transport.playKind==='comparison',c=state?.comparison;
 for(const side of ['A','B'])$('compare'+side).setAttribute('aria-pressed',String(comparing&&c?.side===side));
 text('comparePause',comparing?'Pause':'Resume');
 if(c){const span=Math.max(.001,c.end-c.start);$('compareProgress').style.width=(comparing?Math.max(0,Math.min(100,(transport.position-c.start)/span*100)):0)+'%';text('compareRange',`${fmt(c.start,true)} — ${fmt(c.end,true)} · Looping shared song position`);}
 text('effectPreview',transport.playing&&transport.playKind==='effects'&&transport.playingTakeId===effectsTarget?.id?'Pause preview':'Play preview');
 const at=transport.playing?transport.position:transport.pausedAt??project?.anchor??0,bpm=project?.bpm??0,beat=bpm>0?Math.floor((at-(project?.gridOffset??0))*bpm/60+1e-6):-1;
 text('barReadout',beat>=0?`Bar ${Math.floor(beat/4)+1}.${beat%4+1}`:'Bar —');
 const handle=$('gridHandle');if(handle&&project){handle.hidden=!project.grid||!bpm;handle.style.left=xPercent(project.gridOffset)+'%';handle.setAttribute('aria-valuenow',String(project.gridOffset));handle.setAttribute('aria-valuetext',fmt(project.gridOffset,true));}
}
async function openExport(){
 if(!project)return;const count=project.takes.filter(t=>t.included&&!t.deleted).length;
 text('exportSummary',`${project.name} · ${count} ticked ${count===1?'take':'takes'}`);$('exportProducer').disabled=!count;text('exportLevel','Checking loudness and clipping…');$('exportLevel').className='exportLevel';show('exportDialog');
 try{const level=await request('exportCheck',featureArgs());if(!level||!$('exportDialog').open)return;const clips=level.truePeakDb>-.2,quiet=level.integratedLufs<-18,loud=level.integratedLufs>-8;$('exportLevel').className='exportLevel '+(clips||quiet||loud?'warn':'safe');text('exportLevel',`${level.integratedLufs.toFixed(1)} LUFS · ${level.truePeakDb.toFixed(1)} dBTP · ${clips?'Peak protection will lower the export':quiet?'Quiet demo — raise Beat or Vocals if wanted':loud?'Very loud demo — check for fatigue':'Healthy car-test level'}`);}catch(e){text('exportLevel','Could not check the level · '+e.message);$('exportLevel').className='exportLevel warn';}
}
$('keyButton').onclick=()=>{const a=project?.analysis;if(!project)return;if(!a){send('reanalyze',featureArgs());return;}text('analysisKey',`${keyName(a.key,a.scale)} · ${camelot(a.key,a.scale)}`);const c=confidence(a.keyConfidence),changes=(a.keyRegions??[]).filter(r=>r.confidence>=.34&&(r.key!==a.key||r.scale!==a.scale));text('keyConfidence',c.word+(changes.length?` · Possible key change in ${changes.length} section${changes.length===1?'':'s'}`:''));$('keyConfidence').className='analysisConfidence '+c.className;text('scaleNotes',scaleNotes(a.key,a.scale));text('alternateKey',keyName(a.alternateKey,a.alternateScale));text('beatLoudness',`${a.integratedLufs.toFixed(1)} LUFS`);text('beatTruePeak',`${a.truePeakDb.toFixed(1)} dBTP`);$('keyRegions').replaceChildren();const useful=(a.keyRegions??[]).filter(r=>r.confidence>=.25);for(const r of useful){const row=el('div','keyRegion'),section=[...(project.markers??[])].reverse().find(m=>m.position<=r.start+1);row.append(el('strong',null,(section?section.name+' · ':'')+keyName(r.key,r.scale)),el('span',null,`${fmt(r.start)}–${fmt(r.end)}`),el('span',null,confidence(r.confidence).word.replace(' — check it by ear','')));$('keyRegions').append(row);}if(!useful.length)$('keyRegions').append(el('p','small muted','No confident section-level key changes detected.'));show('analysisDialog');};
$('analysisReanalyze').onclick=()=>{for(const id of ['analysisDialog','bpmDialog'])if($(id).open)$(id).close();send('reanalyze',featureArgs());};
$('halfTempo').onclick=()=>{$('bpm').value=(Number($('bpm').value)/2).toFixed(1);renderTempoEstimate();};$('doubleTempo').onclick=()=>{$('bpm').value=(Number($('bpm').value)*2).toFixed(1);renderTempoEstimate();};
document.querySelectorAll('[data-loop-bars]').forEach(button=>button.onclick=()=>send('loopBars',featureArgs({bars:Number(button.dataset.loopBars)})));
const downbeatHandle=$('gridHandle');
downbeatHandle.onpointerdown=e=>{if(e.button!==0||!project||transport.recording)return;e.preventDefault();downbeatHandle.setPointerCapture(e.pointerId);const lane=$('beatLane');const move=event=>{project.gridOffset=Math.max(0,Math.min(project.duration,pointerTime(event,lane)));downbeatHandle.style.left=xPercent(project.gridOffset)+'%';};const finish=()=>{downbeatHandle.removeEventListener('pointermove',move);downbeatHandle.removeEventListener('pointerup',finish);downbeatHandle.removeEventListener('pointercancel',finish);if(downbeatHandle.hasPointerCapture(e.pointerId))downbeatHandle.releasePointerCapture(e.pointerId);patch({gridOffset:project.gridOffset,grid:true});};downbeatHandle.addEventListener('pointermove',move);downbeatHandle.addEventListener('pointerup',finish);downbeatHandle.addEventListener('pointercancel',finish);};
downbeatHandle.onkeydown=e=>{if(!project||!['ArrowLeft','ArrowRight'].includes(e.key))return;e.preventDefault();patch({gridOffset:Math.max(0,project.gridOffset+(e.key==='ArrowLeft'?-.01:.01)),grid:true});};
$('exportDemo').onclick=()=>{$('exportDialog').close();send('export');};
$('exportPhone').onclick=async()=>{
 $('exportDialog').close();
 try{const share=await request('phoneShare',featureArgs());if(!share)return;openPhoneShareDialog(share);}
 catch(e){toast(e.message,true);}
};
function renderLyricsShare(note=selectedWriting()){
 const dock=$('lyricsQrDock');if(!dock)return;const available=!!(project&&state?.mode==='record'&&note);dock.hidden=!available;if(!available)return;
 if(lyricShareActive&&lyricShareWritingId!==note.id)resetLyricsShareDock(true);
 $('lyricsQrStart').hidden=lyricShareActive;$('lyricsQrActive').hidden=!lyricShareActive;$('lyricsQrStart').disabled=!note.text?.trim();
 $('lyricsQrStart').title=note.text?.trim()?'Share “'+note.title+'” over your local Wi-Fi':'Write something before sharing it';
}
function resetLyricsShareDock(stop=false){
 const wasActive=lyricShareActive;lyricShareActive=false;lyricShareWritingId=null;lyricShareData=null;
 $('lyricsQrImage').removeAttribute('src');$('lyricsQrActive').className='lyricsQrActive';text('lyricsQrStatus','Scan to read');
 if($('lyricsQrDock')){$('lyricsQrStart').hidden=false;$('lyricsQrActive').hidden=true;}
 if(stop&&wasActive)send('phoneShareStop');
}
$('lyricsQrStart').onclick=async()=>{
 const note=selectedWriting();if(!note?.text?.trim())return;
 try{
  if(phoneShareActive)closePhoneShare();if(lyricShareActive)resetLyricsShareDock(true);
  await flushWriting();const share=await request('writingShare',{writingId:note.id});
  lyricShareActive=true;lyricShareWritingId=note.id;lyricShareData=share;$('lyricsQrImage').src=share.qr;text('lyricsQrStatus','Scan to read');renderLyricsShare(note);toast('Lyrics ready to scan · anyone on this Wi-Fi with the link can read them.');
 }catch(e){resetLyricsShareDock(false);toast(e.message,true);}
};
$('lyricsQrStop').onclick=e=>{e.stopPropagation();resetLyricsShareDock(true);toast('Lyric sharing stopped.');};
$('lyricsQrExpand').onclick=()=>{if($('lyricsQrActive').classList.contains('expired')){resetLyricsShareDock(false);$('lyricsQrStart').click();}else if(lyricShareData)openPhoneShareDialog(lyricShareData);};
function openPhoneShareDialog(share){
 if(!share)return;phoneShareActive=true;phoneShareKind=share.kind==='text'?'text':'audio';if(phoneShareKind!=='text'&&lyricShareActive)resetLyricsShareDock(false);$('phoneShareQr').src=share.qr;$('phoneShareUrl').value=share.url;text('phoneShareStatus',phoneShareKind==='text'?'Waiting for someone to open the lyrics…':'Waiting for your phone…');$('phoneShareStatus').className='phoneShareStatus';text('phoneShareStop','Stop sharing');
 $('phoneShareIntro').innerHTML=phoneShareKind==='text'?'Open any phone’s normal Camera and scan. The link opens these lyrics as a clean reading page.':'Open your phone’s normal Camera, point it at the code, then open the link and tap <strong>Download MP3</strong>.';
 text('phoneShareFootnote',phoneShareKind==='text'?'Anyone on the same Wi-Fi can read this page if you show them the QR or link. Keep First Draft open. The random link expires in 15 minutes.':'Both devices must be on the same Wi-Fi. Keep First Draft open until the MP3 finishes downloading. If Windows Firewall asks, allow access on private networks.');show('phoneShareDialog');
}
$('exportProducer').onclick=()=>{const args=featureArgs({withDemo:$('exportWithDemo').checked});$('exportDialog').close();send('producerExport',args);};
$('phoneShareUrl').onclick=()=>{$('phoneShareUrl').select();};
function closePhoneShare(){const textShare=phoneShareKind==='text';if(phoneShareActive){phoneShareActive=false;send('phoneShareStop');}if(textShare)resetLyricsShareDock(false);if($('phoneShareDialog').open)$('phoneShareDialog').close();}
$('phoneShareStop').onclick=$('phoneShareClose').onclick=closePhoneShare;
$('phoneShareDialog').addEventListener('close',()=>{if(phoneShareActive){const textShare=phoneShareKind==='text';phoneShareActive=false;send('phoneShareStop');if(textShare)resetLyricsShareDock(false);}});
function updatePhoneShare(value){
 if(lyricShareActive){if(value==='connected'){text('lyricsQrStatus','Opened on phone');$('lyricsQrActive').classList.add('connected');}if(value==='expired'){text('lyricsQrStatus','Expired · click to renew');$('lyricsQrActive').classList.add('expired');lyricShareData=null;}}
 if(value==='connected')text('phoneShareStatus',phoneShareKind==='text'?'Lyrics opened on a phone. More people can scan the same code.':'Phone connected. Waiting for the full MP3 download…');if(value==='downloaded'){text('phoneShareStatus','Downloaded to your phone. You can stop sharing now.');$('phoneShareStatus').classList.add('success');}if(value==='expired'){phoneShareActive=false;text('phoneShareStatus','This link has expired. Close this window and make a new one to share again.');$('phoneShareStatus').classList.add('expired');text('phoneShareStop','Close');}
}
const pinnedHeader=document.querySelector('.pinned');
if(pinnedHeader)new ResizeObserver(()=>{pinnedHeader.parentElement.style.scrollPaddingTop=(pinnedHeader.getBoundingClientRect().height+8)+'px';}).observe(pinnedHeader);
// The native hello response can arrive before this separate script finishes loading.
if(state){renderFeatures();renderLyricsShare(selectedWriting());}
