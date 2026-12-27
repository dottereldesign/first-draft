'use strict';
(() => {
 const youtube=$('youtubeDialog'),url=$('youtubeUrl'),progress=$('youtubeProgress'),status=$('youtubeStatus');
 const links=$('writingLinksDialog'),list=$('writingLinksList'),filter=$('writingLinksFilter'),confirm=$('writingReplaceConfirm');
 let importing=false,submitted=false,cancelling=false,saving=false,noteId=null,rows=[];
 const unsupported='Reopen First Draft from your desktop shortcut to load the new project tools.';
 const locked=()=>held||transport.recording;
 function message(node,value,error=false){
  node.hidden=!value;node.textContent=value||'';node.classList.toggle('projectToolError',error);
 }
 function updateImport(){
  url.disabled=importing;
  $('youtubeSubmit').disabled=importing||!url.value.trim();
  $('youtubeSubmit').textContent=importing?'Importing…':'Import beat';
  $('youtubeClose').disabled=$('youtubeCancel').disabled=cancelling;
  $('youtubeCancel').textContent=cancelling?'Cancelling…':importing?'Cancel import':'Cancel';
  progress.hidden=!importing;
 }
 window.updateBeatProgress=value=>{
  if(!importing||cancelling)return;
  const percent=value.match(/(\d+)%$/);
  if(percent)progress.value=Number(percent[1]);else progress.removeAttribute('value');
  message(status,value);
 };
 $('youtubeButton').onclick=()=>{
  if(locked()||importing)return;
  if(typeof state?.beatToolsReady!=='boolean')return toast(unsupported,true);
  closeQuickPopovers();
  url.value='';message(status,'');updateImport();
  $('youtubeSetup').hidden=state.beatToolsReady;
  $('youtubeDestination').textContent=state.currentProjectId
   ?'Opens a new song in Studio. Your current beat, takes and lyrics stay in the Library.'
   :'Opens a new song in Studio. Your saved writings stay available.';
  youtube.showModal();url.focus();
 };
 url.oninput=()=>{message(status,'');updateImport();};
 function cancelImport(){
  if(!importing){youtube.close();return;}
  if(cancelling)return;
  cancelling=true;updateImport();message(status,'Cancelling import…');
  if(submitted)send('cancelYoutubeImport');
 }
 $('youtubeClose').onclick=$('youtubeCancel').onclick=cancelImport;
 youtube.oncancel=event=>{event.preventDefault();cancelImport();};
 youtube.onclose=()=>{url.value='';};
 $('youtubeForm').onsubmit=async event=>{
  event.preventDefault();
  const input=url.value.trim();
  if(locked()||!input||importing)return;
  importing=true;submitted=cancelling=false;updateImport();
  window.updateBeatProgress('Saving your current work…');
  try{
   await finishTrimEdit?.();finishReorderEdit?.(false);await flushWriting();
   if(cancelling){youtube.close();return;}
   submitted=true;
   const result=await request('youtubeImport',{url:input});
   if(result?.cancelled){youtube.close();return;}
   if(!result?.id)throw new Error('The import did not finish. Try again.');
   youtube.close();toast('Beat added. Your new song is ready to record.');
  }catch(error){
   message(status,error.message,true);
  }finally{
   importing=submitted=cancelling=false;updateImport();
   if(youtube.open){url.focus();url.select();}
  }
 };

 const menu=$('instrumentalMenu'),renameBeat=$('renameInstrumentalDialog'),beatName=$('instrumentalName');
 const saveBeat=$('saveInstrumentalName'),beatStatus=$('renameInstrumentalStatus');
 for(const heading of [$('projectName'),$('beatLabel')])heading.oncontextmenu=event=>{
  if(!project||state?.mode!=='record'||locked())return;
  event.preventDefault();
  const {id,name}=project;
  lyricUI.close();closeTakeMenu();
  menu.showPopover();
  menu.style.left=Math.max(8,Math.min(event.clientX,innerWidth-menu.offsetWidth-8))+'px';
  menu.style.top=Math.max(8,Math.min(event.clientY,innerHeight-menu.offsetHeight-8))+'px';
  $('renameInstrumental').focus();
  $('renameInstrumental').onclick=()=>{
   menu.hidePopover();
   if(project?.id!==id||locked())return;
   message(beatStatus,'');
   beatName.value=name;
   beatName.oninput=()=>saveBeat.disabled=!beatName.value.trim()||beatName.value.trim()===name;
   beatName.oninput();
   $('renameInstrumentalForm').onsubmit=async e=>{
    e.preventDefault();
    if(saveBeat.disabled||locked())return;
    if(project?.id!==id){renameBeat.close();return toast('The instrumental changed. Try again.',true);}
    saveBeat.disabled=true;
    try{
     await request('project',{projectId:id,name:beatName.value.trim()});
     renameBeat.close();
    }catch(error){message(beatStatus,error.message,true);beatName.oninput();}
   };
   renameBeat.showModal();beatName.select();
  };
 };

 const rename=$('renameLyricsDialog'),nameInput=$('renameLyricsInput'),renameSave=$('renameLyricsSave');
 $('renameLyricsCancel').onclick=()=>rename.close();
 $('recordRenameLyrics').onclick=$('editorRenameLyrics').onclick=()=>{
  const surface=state.mode==='record'?'record':'editor';
  const note=surface==='record'?selectedWriting():activeWriting();
  if(!note||locked())return;
  nameInput.value=note.title;
  nameInput.oninput=()=>renameSave.disabled=!nameInput.value.trim()||nameInput.value.trim()===note.title;
  nameInput.oninput();
  $('renameLyricsForm').onsubmit=async event=>{
   event.preventDefault();
   if(renameSave.disabled||locked())return;
   const current=activeWriting();
   if(current?.id!==note.id){rename.close();return toast('Lyrics changed. Select the writing again.',true);}
   const draft={...current,title:nameInput.value.trim()};
   writingHistory.record(note.id,writingSnapshot(current,null,surface),writingSnapshot(draft,null,surface));
   writingDrafts.set(note.id,draft);
   renderLyrics();
   if(surface==='editor')renderWriting();
   rename.close();
   try{await flushWriting();}catch{/* The save status and retry button stay visible. */}
  };
  rename.showModal();
  nameInput.select();
 };
 const tempo=$('lyricsBpmDialog'),bpmInput=$('lyricsBpmInput'),useBeat=$('lyricsBpmUseBeat');
 const tempoSave=$('lyricsBpmSave'),tempoCancel=$('lyricsBpmCancel'),tempoError=$('lyricsBpmError');
 tempoCancel.onclick=()=>tempo.close();
 $('recordLyricsBpm').onclick=$('editorLyricsBpm').onclick=()=>{
  const current=()=>state.mode==='record'?selectedWriting():state.mode==='write'?activeWriting():null;
  const note=current();
  if(!note||locked())return;
  const beat=Number(project?.bpm?.toFixed(1))||0,hasBeat=beat>=1&&beat<=300;
  text('lyricsBpmName',note.title||'Untitled writing');
  message(tempoError,'');
  useBeat.hidden=!hasBeat;
  useBeat.textContent=hasBeat?'Use beat tempo · '+beat+' BPM':'';
  bpmInput.value=note.originalBpm>0?Number(note.originalBpm.toFixed(1)):hasBeat?beat:'';
  bpmInput.oninput=()=>message(tempoError,'');
  let busy=false;
  function savingTempo(value){
   busy=value;
   bpmInput.disabled=useBeat.disabled=tempoSave.disabled=tempoCancel.disabled=value;
  }
  async function saveTempo(bpm){
   if(locked()||busy)return;
   savingTempo(true);
   try{
    await flushWriting();
    if(current()?.id!==note.id){tempo.close();toast('Lyrics changed. Choose the writing again.',true);return;}
    await request('writingTempo',{id:note.id,bpm});
    tempo.close();toast('Lyrics saved at '+bpm+' BPM.');
   }catch(error){message(tempoError,error.message,true);}
   finally{savingTempo(false);}
  }
  tempo.oncancel=event=>{if(busy)event.preventDefault();};
  useBeat.onclick=()=>saveTempo(beat);
  $('lyricsBpmForm').onsubmit=event=>{event.preventDefault();saveTempo(bpmInput.valueAsNumber);};
  tempo.showModal();bpmInput.focus();bpmInput.select();
 };
 const assign=$('assignLyricsDialog'),choice=$('assignLyricsChoice'),saveAssignment=$('assignLyricsSave');
 $('assignLyricsCancel').onclick=()=>assign.close();
 $('menuAssignLyrics').onclick=()=>{
  const take=contextTake,projectId=project?.id;
  closeTakeMenu();
  if(!take||take.deleted||locked())return;
  if(!state.projects.find(p=>p.id===projectId)?.lyricTakes)return toast(unsupported,true);
  const previousWritingId=take.assignedWritingId??null;
  text('assignLyricsName',take.name);
  choice.replaceChildren(option('',take.draftWritingId?'Use take draft':'Use song lyrics'),
    ...state.writings.map(note=>option(note.id,writingLabel(note))));
  choice.value=previousWritingId??'';
  choice.onchange=()=>saveAssignment.disabled=choice.value===(previousWritingId??'');
  choice.onchange();
  $('assignLyricsForm').onsubmit=async event=>{
   event.preventDefault();
   if(locked()||saveAssignment.disabled)return;
   const writingId=choice.value||previousWritingId;
   const change={projectId,takeId:take.id,previousWritingId,linked:!!choice.value};
   saveAssignment.disabled=true;
   try{
    await flushWriting();
    await request('writingLinks',{writingId,changes:[change]});
    assign.close();toast(change.linked?'Lyrics assigned to '+take.name+'.':'Assignment removed.');
   }catch(error){toast(error.message,true);choice.onchange();}
  };
  assign.showModal();
 };

 window.renderProjectTools=()=>{
  const note=state?.mode==='record'?selectedWriting():state?.mode==='write'?activeWriting():null;
  const projects=state?.projects??[];
  const count=note?projects.reduce((n,p)=>n+Number(p.writingId===note.id)+(p.lyricTakes??[]).filter(t=>t.assignedWritingId===note.id).length,0):0;
  for(const id of ['recordLinkSongs','editorLinkSongs']){
   const button=$(id);
   button.hidden=!note||!projects.length;
   button.textContent=count?'Link lyrics ('+count+')':'Link lyrics';
   button.title='Choose which songs and takes share these lyrics';
  }
 };
 function changes(){
  return rows.filter(row=>row.checked.checked!==row.initial).map(row=>({
   projectId:row.project.id,takeId:row.project.takeId,previousWritingId:row.project.writingId??null,linked:row.checked.checked
  }));
 }
 function refreshLinks(){
  const changed=changes(),replacing=changed.filter(x=>x.linked&&x.previousWritingId).length;
  const count=rows.filter(row=>row.checked.checked).length;
  $('writingLinksSummary').textContent=count+(count===1?' link':' links')+
   (changed.some(x=>!x.linked)?' · Unlinking keeps the writing saved.':'');
  $('writingReplace').hidden=!replacing;
  $('writingReplaceText').textContent='Replace the current lyrics link on '+replacing+(replacing===1?' item.':' items.')+' Previous writings stay saved.';
  $('writingLinksSave').disabled=saving||!changed.length||!!replacing&&!confirm.checked;
  $('writingLinksCancel').disabled=$('writingLinksClose').disabled=filter.disabled=confirm.disabled=saving;
  for(const row of rows)row.checked.disabled=saving;
 }
 function filterSongs(){
  const query=filter.value.trim().toLowerCase();
  for(const row of rows)row.label.hidden=!(row.project.name+' '+(row.project.songName??'')).toLowerCase().includes(query);
  $('writingLinksEmpty').hidden=rows.some(row=>!row.label.hidden);
 }
 function openLinks(){
  if(locked()||saving)return;
  const note=state.mode==='record'?selectedWriting():activeWriting();
  if(!note||!state.projects.length)return;
  if(!state.projects.every(song=>'writingId' in song))return toast(unsupported,true);
  noteId=note.id;confirm.checked=false;
  message($('writingLinksError'),'');text('writingLinksName',writingLabel(note)||'Untitled writing');
  const titles=new Map(state.writings.map(w=>[w.id,w.title||'Untitled writing']));
  const songs=[...state.projects].sort((a,b)=>Number(b.id===state.currentProjectId)-Number(a.id===state.currentProjectId)||
    Number(b.writingId===noteId)-Number(a.writingId===noteId)||a.name.localeCompare(b.name));
  const targets=songs.flatMap(song=>[song,...(song.lyricTakes??[]).map(take=>({
    id:song.id,takeId:take.id,name:take.name,songName:song.name,writingId:take.assignedWritingId,
    bpm:take.recordedBpm||song.bpm
  }))]);
  rows=targets.map(project=>{
   const initial=project.writingId===noteId;
   const label=el('label','writingLinkRow'),checked=el('input'),copy=el('span');
   checked.type='checkbox';checked.checked=initial;if(project.takeId){
    checked.dataset.takeId=project.takeId;
    label.style.paddingLeft='38px';
   }else checked.dataset.projectId=project.id;
   const description=initial?'Linked':project.writingId?'Currently linked to '+(titles.get(project.writingId)||'another writing'):'No lyrics linked';
   const detail=el('small','muted',description);
   if(project.takeId&&project.id!==state.currentProjectId)copy.append(el('small','muted',project.songName));
   const bpm=project.bpm>0?' · '+Number(project.bpm.toFixed(1))+' BPM':'';
   copy.append(el('strong',null,project.name+bpm),detail);
   label.append(checked,copy);
   label.append(el('span','caps',project.takeId?'TAKE':project.id===state.currentProjectId?'CURRENT SONG':'SONG'));
   checked.onchange=()=>{
    detail.textContent=checked.checked===initial?description:initial?'Will unlink':
     project.writingId?'Will replace '+(titles.get(project.writingId)||'the current link'):'Will link';
    confirm.checked=false;message($('writingLinksError'),'');refreshLinks();
   };
   return {project,label,checked,initial};
  });
  const empty=el('p','muted','No matching songs or takes.');empty.id='writingLinksEmpty';
  list.replaceChildren(...rows.map(row=>row.label),empty);
  filter.hidden=targets.length<8;filter.value='';filterSongs();refreshLinks();links.showModal();
  list.scrollTop=0;
  if(!filter.hidden)filter.focus();else rows[0].checked.focus();
 }
 filter.oninput=filterSongs;
 confirm.onchange=refreshLinks;
 $('recordLinkSongs').onclick=$('editorLinkSongs').onclick=openLinks;
 $('writingLinksClose').onclick=$('writingLinksCancel').onclick=()=>links.close();
 links.oncancel=event=>{if(saving)event.preventDefault();};
 links.onclose=()=>{rows=[];noteId=null;list.replaceChildren();};
 $('writingLinksForm').onsubmit=async event=>{
  event.preventDefault();if(locked()||saving||$('writingLinksSave').disabled)return;
  const batch=changes();
  saving=true;refreshLinks();
  try{
   await flushWriting();
   await request('writingLinks',{writingId:noteId,changes:batch});
   if(batch.some(x=>x.projectId===state.currentProjectId)){selectedWords='';updateRecordPassageHint();}
   links.close();toast('Lyric links saved.');
  }catch(error){message($('writingLinksError'),error.message,true);}
  finally{saving=false;refreshLinks();}
 };
 if(state)window.renderProjectTools();
})();
