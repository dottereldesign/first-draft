'use strict';
// A voice is a snapshot. Playback never changes the current song, writing,
// selected take or playhead, even when the original came from another song.
window.voiceStash=(()=>{
 let player=null,playing=null,token=0,selection=0;
 function stop(){
  token++;
  if(player){player.pause();player.removeAttribute('src');player.load();player=null;}
  if(playing){playing.textContent=playing.dataset.title;playing.setAttribute('aria-pressed','false');playing=null;}
 }
 async function listen(button,source,from=0,to=Infinity){
  if(button===playing){stop();return;}
  stop();
  const current=token;
  button.dataset.title=button.textContent;playing=button;
  button.textContent='■ Stop';button.setAttribute('aria-pressed','true');
  try{
   const url=await source();
   if(current!==token)return;
   const audio=player=new Audio(url);
   audio.currentTime=from;
   audio.onended=()=>{if(audio===player)stop();};
   audio.onerror=()=>{if(audio===player){stop();toast('Couldn’t play this voice clip.',true);}};
   await audio.play();
   if(Number.isFinite(to)){
    const tick=()=>{
     if(current!==token||player!==audio)return;
     if(audio.currentTime>=to)stop();else requestAnimationFrame(tick);
    };
    tick();
   }
  }catch(e){if(current===token){stop();toast(e.message,true);}}
 }
 function clips(copy,entry,change){
  for(const voice of entry.voices||[]){
   const wrap=el('div','stashVoiceRow');
   const name=voice.label||'Voice';
   const listenButton=el('button','listenVoice','▶ '+name+' · '+voice.duration.toFixed(1)+'s'+(voice.bpm?' · '+voice.bpm+' BPM':''));
   listenButton.title='Play saved delivery · '+name;
   listenButton.disabled=!!transport.recording;
   listenButton.onclick=()=>listen(listenButton,async()=>(await request('stashAudio',{voiceId:voice.id})).url);
   const remove=el('button','removeVoice','×');
   remove.title='Remove this voice and keep the words';remove.setAttribute('aria-label',remove.title);
   remove.disabled=!!transport.recording;
   remove.onclick=()=>{stop();change({action:'removeVoice',voiceId:voice.id,entryId:entry.id});};
   wrap.append(listenButton,remove);copy.append(wrap);
  }
 }
 function options(w){
  const rows=state.mode==='record'?(project?.takes||[]).filter(t=>!t.deleted)
   .map(t=>({projectId:project.id,projectName:project.name,take:t})):linkedForWriting(w?.id);
  const score=({take:t})=>(t.id===transport.playingTakeId&&transport.playing?16:0)+(t.id===state.writingTakeId?8:0)+
   (t.id===state.currentTake?4:0)+(w&&[t.assignedWritingId,t.draftWritingId,t.writingId].includes(w.id)?2:0)+(t.included?1:0);
  return [...rows].sort((a,b)=>score(b)-score(a));
 }
 function open(op,choices,change){
  if(held||transport.recording||!choices.length)return;
  stop();
  const dialog=$('voiceDialog'),picker=$('voiceTake'),words=$('voiceText'),start=$('voiceStart'),length=$('voiceLength');
  const play=$('voicePreview'),save=$('voiceSave'),range=$('voiceRange');
  picker.replaceChildren(...choices.map(({projectName,take},i)=>option(String(i),take.name+' · '+projectName)));
  words.value=op.text||'';
  let source=null,link=null;
  const values=()=>({from:Number(start.value),seconds:Number(length.value)});
  function update(){
   stop();
   if(!source)return;
   const limit=Math.max(.05,Math.min(20,source.end-Number(start.value)));
   const whole=Number(length.value)>=Number(length.max)-.01;
   length.max=String(limit);
   if(whole)length.value=length.max;
   const {from,seconds}=values();
   $('voiceStartValue').textContent=from.toFixed(2)+'s';
   $('voiceLengthValue').textContent=seconds.toFixed(2)+'s';
   range.textContent='Keep '+fmt(from,true)+' – '+fmt(from+seconds,true)+' · up to 20 seconds';
  }
  async function choose(){
   stop();const attempt=++selection;
   link=choices[picker.selectedIndex];source=null;
   play.disabled=save.disabled=start.disabled=length.disabled=true;
   range.textContent='Opening take…';
   try{
    const data=await request('stashPreview',{targetId:link.projectId,audioId:link.take.id});
    if(attempt!==selection)return;
    if(data.end-data.start<.05)throw Error('Choose a longer take.');
    source=data;
    start.min=data.start;start.max=data.end-.05;
    const pos=transport.playing&&transport.playingTakeId===link.take.id?transport.position-link.take.start:data.start;
    // Include the words that prompted the click. A short take fits as-is.
    start.value=data.end-data.start>20&&pos>data.start&&pos<data.end?
      Math.min(Math.max(data.start,pos-2),data.end-2):data.start;
    length.min=.05;length.max=20;length.value=20;
    play.disabled=save.disabled=start.disabled=length.disabled=false;
    update();
   }catch(e){if(attempt===selection)range.textContent=e.message;}
  }
  picker.onchange=choose;start.oninput=length.oninput=update;
  play.onclick=()=>{if(source){const {from,seconds}=values();listen(play,()=>source.url,from,from+seconds);}};
  save.onclick=async()=>{
   if(!source||!link||save.disabled)return;
   if(!words.value.trim()){words.focus();words.setCustomValidity('Give this idea a name or add the words.');words.reportValidity();return;}
   stop();save.disabled=true;
   const t=link.take,{from,seconds}=values();
   const ok=await change({...op,text:words.value,syllables:words.value===op.text?op.syllables:null,
    targetId:link.projectId,song:link.projectName,bpm:t.recordedBpm||op.bpm||0,
    voice:{id:'',targetId:link.projectId,audioId:t.id,label:t.name,start:from,duration:seconds,bpm:t.recordedBpm||op.bpm||0}});
   if(ok)dialog.close();else save.disabled=false;
  };
  words.oninput=()=>words.setCustomValidity('');words.setCustomValidity('');
  dialog.onclose=()=>{selection++;stop();};
  $('voiceCancel').onclick=()=>dialog.close();
  dialog.showModal();choose();
 }
 return {options,clips,open,stop};
})();
