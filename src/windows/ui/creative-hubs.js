'use strict';
let selectedInspoId=null,editingInspoId=null,inspoCoverData='',coverSearchToken=0,coverSearchTimer=null;
const coverFinderDialog=el('dialog','hubDialog coverFinderDialog'),coverFinderHead=el('div','dialogHead'),coverFinderTitle=el('div'),coverFinderClose=el('button',null,'✕'),coverFinderQuery=el('p','muted'),coverFinderResults=el('div','coverFinderResults'),coverFinderActions=el('div','dialogActions'),coverFinderManual=el('button',null,'Choose my own image…'),quickCoverInput=document.createElement('input');coverFinderTitle.append(el('span','caps','MUSICBRAINZ · COVER ART ARCHIVE · DEEZER'),el('h2',null,'Choose album cover'));coverFinderClose.type=coverFinderManual.type='button';coverFinderClose.setAttribute('aria-label','Close cover finder');coverFinderClose.onclick=()=>coverFinderDialog.close();coverFinderHead.append(coverFinderTitle,coverFinderClose);coverFinderActions.append(el('span','small muted','Artwork is saved locally only after you choose it.'),coverFinderManual);coverFinderDialog.append(coverFinderHead,coverFinderQuery,coverFinderResults,coverFinderActions);quickCoverInput.type='file';quickCoverInput.accept='image/jpeg,image/png';quickCoverInput.hidden=true;coverFinderDialog.addEventListener('close',()=>{coverSearchToken++;stopCoverSearchProgress();});document.body.append(coverFinderDialog,quickCoverInput);
for(const note of document.querySelectorAll('.inspoColumns aside .small.muted'))if(note.textContent.includes('Nothing is fetched or posted'))note.textContent='Your notes stay private. Cover search sends only the artist and album title to MusicBrainz and Deezer.';
let inspoUploading=false,inspoSelection=null,inspoSelectionSongId=null,activeInspoLoopId=null,inspoLooping=true,inspoLineIndex=null,inspoWaveDrag=null,activeStemSetId=null,stemSaving=null,stemBusy=false,inspoWaveFrame=null,previewStemName=null,stemSyncAfter=0,stemPlayGeneration=0;
const inspoDetailLoading=new Set(),inspoDetailCache=new Map();
let remotePeer=null,remoteChannel=null,remoteAudioContext=null,remoteDestination=null,remoteAudioSender=null,remoteAudioSources=new Map(),remoteStateTimer=null,remoteReconnectTimer=null,remoteSession=false,remoteOutputMode='phone',remotePhoneTake=null,remoteTakeEnabled=true,remoteUploadChain=Promise.resolve(),remoteTargetKind='',remoteTargetId='',lastRecordRemoteOutput='',lastRecordRemoteSync=0;
let remoteNativeShare=null,remoteNativePreparing=null,remoteNativeRetryTimer=null,remoteNativeFailures=0,remoteNativeConnected=false;
const recordRemoteAudio=document.createElement('audio');recordRemoteAudio.id='recordRemoteAudio';recordRemoteAudio.preload='metadata';recordRemoteAudio.crossOrigin='anonymous';recordRemoteAudio.hidden=true;document.body.append(recordRemoteAudio);
const inspoLyricsLabel=$('inspoLyrics').previousElementSibling,inspoLyricsHead=el('div','inspoLyricsHead'),copyInspoLyrics=el('button',null,'Copy lyrics');copyInspoLyrics.id='copyInspoLyrics';copyInspoLyrics.type='button';copyInspoLyrics.title='Copy only the lyrics, without syllable and note controls';inspoLyricsLabel.replaceWith(inspoLyricsHead);inspoLyricsHead.append(inspoLyricsLabel,copyInspoLyrics);

function renderCreativeHubs(){
 if(!state)return;
 const creative=state.mode==='library'||state.mode==='inspo';document.body.classList.toggle('creativeHub',creative);
 const remoteValid=remoteTargetKind==='record'?state.mode==='record'&&state.project?.id===remoteTargetId:remoteTargetKind==='inspo'?state.mode==='inspo':true;if((remotePeer||remoteTargetKind)&&!remoteValid)closeRemotePeer(true);
 renderRecordRemoteDock();
 if(state.mode!=='inspo'){pauseInspoAudio();releaseStemAudio();}
 if(state.mode==='inspo')renderInspoHub();
}
function resetInspoHub(){if(remotePeer)closeRemotePeer(true);selectedInspoId=null;activeInspoLoopId=null;inspoSelection=null;activeStemSetId=null;pauseInspoAudio();releaseStemAudio();renderInspoHub();}
function coverNode(song,className=''){
 const wrap=el('div','coverArt '+className);if(song.coverUrl){const image=document.createElement('img');image.src=song.coverUrl;image.alt=`${song.album||song.title} cover`;wrap.append(image);}else{wrap.append(el('span',null,'M&M'));}return wrap;
}
function inspirationArtist(song){return song.artist+(song.featuredArtists?' feat. '+song.featuredArtists:'');}
async function loadInspoDetail(song){
 if(!song||song._detailLoaded||inspoDetailLoading.has(song.id))return;const cacheKey=song.id+':'+song.detailVersion,cached=inspoDetailCache.get(cacheKey);if(cached){Object.assign(song,cached,{_detailLoaded:true});renderInspoHub();return;}inspoDetailLoading.add(song.id);
 try{const detail=await request('inspoDetail',{id:song.id}),current=(state?.inspirations??[]).find(x=>x.id===song.id),loaded={lyrics:detail.lyrics,notes:detail.notes,loops:detail.loops,lineNotes:detail.lineNotes,audioPeaks:detail.peaks,audioSpectrum:detail.spectrum};inspoDetailCache.set(cacheKey,loaded);if(current){Object.assign(current,loaded,{_detailLoaded:true});if(selectedInspoId===current.id)renderInspoHub();}}
 catch(error){toast('Could not load that inspiration: '+error.message,true);}finally{inspoDetailLoading.delete(song.id);}
}
function renderInspoHub(){
 const songs=state?.inspirations??[],query=$('inspoSearch').value.trim().toLowerCase(),filtered=songs.filter(x=>(x.artist+' '+(x.featuredArtists||'')+' '+x.title+' '+x.album+' '+x.producer+' '+x.tags.join(' ')).toLowerCase().includes(query));
 const grid=$('inspoGrid');grid.replaceChildren();
 if(selectedInspoId&&!songs.some(x=>x.id===selectedInspoId))selectedInspoId=null;
 if(!filtered.length){const empty=el('div','hubEmpty');empty.append(el('strong',null,songs.length?'No references match that search.':'Drop a song to start your private reference shelf.'),el('span',null,songs.length?'Try a different artist, song or tag.':'Audio tags fill the title, artist, album and year when the file includes them.'));grid.append(empty);}
 for(const song of filtered){const card=el('button','inspoCard');card.dataset.inspoId=song.id;card.append(coverNode(song),el('strong',null,song.title),el('span',null,inspirationArtist(song)));const foot=el('small',null,[song.album,song.year,song.audioUrl?'♫ audio':''].filter(Boolean).join(' · '));if(song.favourite)foot.prepend('★ ');card.append(foot);card.onclick=()=>{if(remotePeer)closeRemotePeer(true);if(selectedInspoId!==song.id)releaseStemAudio();selectedInspoId=song.id;inspoSelection=null;activeInspoLoopId=null;remotePhoneTake=null;renderRemoteTakePanel();renderInspoHub();};grid.append(card);}
 const detail=$('inspoDetail'),song=songs.find(x=>x.id===selectedInspoId);detail.hidden=!song;grid.hidden=!!song;$('inspoDropHint').hidden=!!song;$('inspoSearch').disabled=!!song;
 if(!song)return;
 const coverActions=el('div','inspoCoverActions'),findCover=el('button',null,'Find cover'),chooseCover=el('button',null,'Choose image');findCover.type=chooseCover.type='button';findCover.onclick=()=>openCoverFinder(song);chooseCover.onclick=chooseManualCover;coverActions.append(findCover,chooseCover);$('inspoCover').title='Hover to find or choose a different album cover';$('inspoCover').replaceChildren(coverNode(song,'large'),coverActions);text('inspoAlbum',[song.album,song.year].filter(Boolean).join(' · '));text('inspoTitle',song.title);text('inspoArtist',inspirationArtist(song));text('inspoCredits',song.producer?'Produced / credits: '+song.producer:'');
 const tags=$('inspoTags');tags.replaceChildren(...song.tags.map(x=>el('span',null,x)));if(!song._detailLoaded){$('editInspo').disabled=true;$('inspoLyrics').replaceChildren(el('p','muted','Loading lyrics, notes and waveform…'));loadInspoDetail(song);return;}$('editInspo').disabled=false;if(document.activeElement!==$('inspoStudyNotes'))$('inspoStudyNotes').value=song.notes||'';
 renderInspoLyrics(song);renderInspoPractice(song);
 text('favouriteInspo',song.favourite?'★ Favourite':'☆ Favourite');$('favouriteInspo').setAttribute('aria-pressed',String(song.favourite));
}
function renderInspoLyrics(song){
 const host=$('inspoLyrics');host.replaceChildren();copyInspoLyrics.disabled=!song.lyrics?.trim();const notes=new Map((song.lineNotes??[]).map(x=>[x.line,x]));
 for(const [index,raw] of (song.lyrics||'No lyrics saved.').split(/\r?\n/).entries()){
  const line=raw.trimEnd();if(/^\[[^\]]+\]$/.test(line)){const heading=el('h3',null,line.slice(1,-1));heading.className='inspoLyricSection';host.append(heading);continue;}if(!line){host.append(el('div','lyricGap'));continue;}
  const saved=notes.get(index),row=el('div','inspoLyricRow'),count=el('button','inspoLineCount'+(saved?.syllables?' set':''),saved?.syllables||'S'),words=el('p',null,line),note=el('button','inspoLineNote'+(saved?.note?' set':''),saved?.note?'●':'＋');
  count.title=saved?.syllables?`${saved.syllables} syllables · click to edit`:'Set syllable count or note';note.title=saved?.note?saved.note:'Add a note for this line';count.onclick=note.onclick=()=>openInspoLineEditor(song,index,line);row.append(count,words,note);host.append(row);
 }
}
function selectedInspoText(selection=window.getSelection()){
 const host=$('inspoLyrics');if(!selection||selection.isCollapsed||!selection.rangeCount)return '';const range=selection.getRangeAt(0);if(!range.intersectsNode(host))return '';
 const wrapper=document.createElement('div');wrapper.append(range.cloneContents());wrapper.querySelectorAll('.inspoLineCount,.inspoLineNote').forEach(button=>button.remove());const blocks=[...wrapper.querySelectorAll('.inspoLyricSection,.inspoLyricRow p,.lyricGap')];
 const value=blocks.length?blocks.map(block=>block.classList.contains('lyricGap')?'':block.classList.contains('inspoLyricSection')?'['+block.textContent.trim()+']':block.textContent.trimEnd()).join('\n'):selection.toString();return value.replace(/^[\r\n]+|[\r\n]+$/g,'');
}
async function writeInspoClipboard(value){
 try{await navigator.clipboard.writeText(value);}catch{const field=document.createElement('textarea');field.value=value;field.readOnly=true;field.style.position='fixed';field.style.opacity='0';document.body.append(field);field.select();document.execCommand('copy');field.remove();}
 toast('Lyrics copied · study controls were left out.');
}
$('inspoLyrics').addEventListener('copy',event=>{const value=selectedInspoText();if(!value)return;event.preventDefault();event.clipboardData.setData('text/plain',value);toast('Lyrics copied · study controls were left out.');});
copyInspoLyrics.onclick=()=>{const song=currentInspo(),value=song?.lyrics?.trim();if(value)writeInspoClipboard(value);};
function openInspoLineEditor(song,index,line){
 inspoLineIndex=index;text('inspoLineHeading',line.length>55?line.slice(0,52)+'…':line);const saved=(song.lineNotes??[]).find(x=>x.line===index);$('inspoLineSyllables').value=saved?.syllables||'';$('inspoLineNote').value=saved?.note||'';show('inspoLineDialog');
}
function currentInspo(){return (state?.inspirations??[]).find(x=>x.id===selectedInspoId);}
function chooseManualCover(){quickCoverInput.value='';quickCoverInput.click();}
async function setInspoCover(song,coverData){await request('inspoCoverSet',{id:song.id,coverData});coverFinderDialog.close();toast('Album cover updated.');}
function stopCoverSearchProgress(){if(coverSearchTimer!==null){clearInterval(coverSearchTimer);coverSearchTimer=null;}}
function startCoverSearchProgress(){
 stopCoverSearchProgress();const root=el('div','coverFinderProgress'),label=el('strong',null,'Searching music catalogs for matching releases…'),track=el('div','coverFinderProgressTrack'),fill=el('i'),timing=el('span','small muted');track.setAttribute('role','progressbar');track.setAttribute('aria-label','Album cover search progress');track.setAttribute('aria-valuemin','0');track.setAttribute('aria-valuemax','100');label.setAttribute('aria-live','polite');timing.setAttribute('aria-hidden','true');track.append(fill);root.append(label,track,timing);const started=Date.now(),update=()=>{const elapsed=(Date.now()-started)/1000,pct=Math.min(92,Math.round(12+elapsed*5)),stage=elapsed<2.5?'Searching music catalogs for matching releases…':elapsed<7?'Checking MusicBrainz and Deezer for artwork…':elapsed<13?'Loading cover previews…':'Still checking the cover sources…';if(label.textContent!==stage)label.textContent=stage;fill.style.width=pct+'%';track.setAttribute('aria-valuenow',String(pct));const seconds=Math.floor(elapsed),estimate=elapsed<15?'usually 3–15s':'taking longer than usual';timing.textContent=`${seconds}s elapsed · ${estimate}`;};update();coverSearchTimer=setInterval(update,250);return {root,label,track,fill,timing,started};
}
async function finishCoverSearchProgress(progress,message){stopCoverSearchProgress();progress.label.textContent=message;progress.fill.style.width='100%';progress.track.setAttribute('aria-valuenow','100');progress.timing.textContent=`Finished in ${Math.max(.1,(Date.now()-progress.started)/1000).toFixed(1)}s`;await new Promise(resolve=>setTimeout(resolve,180));}
async function openCoverFinder(song){
 const token=++coverSearchToken;coverFinderQuery.textContent=`Searching for ${song.artist||'Unknown artist'} — ${song.album||song.title}`;const progress=startCoverSearchProgress();coverFinderResults.replaceChildren(progress.root);coverFinderDialog.showModal();
 try{const results=await request('inspoCoverSearch',{id:song.id});if(token!==coverSearchToken||!coverFinderDialog.open)return;await finishCoverSearchProgress(progress,results?.length?'Covers ready':'Search complete');if(token!==coverSearchToken||!coverFinderDialog.open)return;coverFinderResults.replaceChildren();if(!results?.length){coverFinderResults.append(el('div','coverFinderStatus','No matching cover art was found. You can still choose your own image.'));return;}for(const result of results){const button=el('button','coverCandidate'),image=document.createElement('img'),words=el('span');image.src=result.coverData;image.alt='';words.append(el('strong',null,result.title),el('small',null,[result.artist,result.year].filter(Boolean).join(' · ')),el('small','coverSource',result.source));button.append(image,words);button.onclick=async()=>{button.disabled=true;try{await setInspoCover(song,result.coverData);}catch(error){button.disabled=false;toast(error.message,true);}};coverFinderResults.append(button);}}
 catch(error){if(token===coverSearchToken){stopCoverSearchProgress();if(coverFinderDialog.open)coverFinderResults.replaceChildren(el('div','coverFinderStatus',error.message));}}
}
coverFinderManual.onclick=chooseManualCover;quickCoverInput.onchange=async()=>{const song=currentInspo(),file=quickCoverInput.files[0];if(!song||!file)return;if(!/^image\/(jpeg|png)$/i.test(file.type)||file.size>20*1024*1024){toast('Choose a JPG or PNG under 20 MB.',true);return;}try{await setInspoCover(song,await fileData(file));}catch(error){toast(error.message,true);}};
function renderInspoPractice(song){
 const has=!!song.audioUrl;$('inspoPractice').hidden=!has;$('inspoNoAudio').hidden=has;if(!has){$('inspoAudio').pause();return;}
 const audio=$('inspoAudio'),audioKey=song.id+':'+(song.audioUpdated||'');if(audio.dataset.audioKey!==audioKey){audio.pause();releaseStemAudio();audio.dataset.songId=song.id;audio.dataset.audioKey=audioKey;audio.src=song.audioUrl;audio.load();inspoSelection=null;inspoSelectionSongId=song.id;activeInspoLoopId=null;}
 text('inspoAudioName',`${song.title} · ${formatPracticeTime(song.audioDuration)}`);renderInspoLoops(song);renderStemMixer(song);updatePracticeSelection(song);requestAnimationFrame(()=>drawInspoWave(song));
}
function formatPracticeTime(value){value=Math.max(0,Number(value)||0);const minutes=Math.floor(value/60),seconds=Math.floor(value%60);return `${minutes}:${String(seconds).padStart(2,'0')}`;}
function practiceRange(song){if(inspoSelectionSongId!==song.id)return null;return inspoSelection&&inspoSelection.end>inspoSelection.start+.05?inspoSelection:null;}
function inspoWaveView(song){
 if(inspoWaveDrag?.view)return inspoWaveDrag.view;
 return {start:0,duration:Math.max(.001,song.audioDuration),following:false};
}
function visibleInspoRange(range,view){if(!range)return null;const start=Math.max(range.start,view.start),end=Math.min(range.end,view.start+view.duration);return end>start?{left:(start-view.start)/view.duration,width:(end-start)/view.duration}:null;}
function positionPracticeMarker(song){
 const view=inspoWaveView(song),visible=visibleInspoRange(practiceRange(song),view),audio=$('inspoAudio'),x=(audio.currentTime-view.start)/view.duration;
 const place=(host,range,head)=>{if(range){range.hidden=!visible;if(visible){range.style.left=(visible.left*100)+'%';range.style.width=(visible.width*100)+'%';}}if(head){head.hidden=x<0||x>1;if(!head.hidden)head.style.transform=`translate3d(${Math.max(0,Math.min(host.clientWidth-1,x*host.clientWidth))-1}px,0,0)`;}};
 place($('inspoWaveform'),$('inspoLoopRange'),$('inspoAudioHead'));
}
function updatePracticeSelection(song){
 const range=practiceRange(song);positionPracticeMarker(song);if(range)text('inspoSelectionReadout',`${range.start.toFixed(2)} – ${range.end.toFixed(2)} · ${(range.end-range.start).toFixed(2)} seconds`);else text('inspoSelectionReadout','Drag across the waveform to select a phrase.');
 $('saveInspoLoop').disabled=!range;$('sendInspoLoop').disabled=!range;
}
function drawInspoWave(song){
 const canvas=$('inspoWaveCanvas');if(!canvas||canvas.offsetWidth<2)return;const duration=Math.max(.001,song.audioDuration),view=inspoWaveView(song);drawWave(canvas,song.audioPeaks??[],view.start/duration,(view.start+view.duration)/duration,'beat',song.audioSpectrum);positionPracticeMarker(song);}
function renderInspoLoops(song){
 const host=$('inspoLoops');host.replaceChildren();for(const loop of song.loops??[]){const chip=el('div','inspoLoopChip'+(loop.id===activeInspoLoopId?' active':'')),choose=el('button',null,`${loop.name} · ${formatPracticeTime(loop.start)}–${formatPracticeTime(loop.end)}`),remove=el('button','loopRemove','×');choose.onclick=()=>{activeInspoLoopId=loop.id;inspoSelection={start:loop.start,end:loop.end};inspoSelectionSongId=song.id;$('inspoLoopName').value=loop.name;const audio=$('inspoAudio');audio.currentTime=loop.start;updatePracticeSelection(song);renderInspoLoops(song);};remove.title='Delete loop';remove.onclick=async()=>{await request('inspoLoopDelete',{id:song.id,loopId:loop.id});if(activeInspoLoopId===loop.id)activeInspoLoopId=null;};chip.append(choose,remove);host.append(chip);}
}
function currentStemSet(song=currentInspo()){
 const sets=song?.stemSets??[];if(!sets.some(x=>x.id===activeStemSetId))activeStemSetId=sets.find(x=>x.mode===$('stemMode').value)?.id??sets[0]?.id??null;return sets.find(x=>x.id===activeStemSetId)??null;
}
function stemAudioElements(){return [...$('stemAudioHost').querySelectorAll('audio')];}
function releaseStemAudio(){
 stemPlayGeneration++;previewStemName=null;stemSyncAfter=0;const host=$('stemAudioHost');for(const audio of stemAudioElements()){try{audio.pause();const source=remoteAudioSources.get(audio);source?.disconnect();remoteAudioSources.delete(audio);audio.removeAttribute('src');audio.load();}catch{}}host.replaceChildren();delete host.dataset.key;
}
function stopInspoWaveAnimation(){if(inspoWaveFrame!==null){cancelAnimationFrame(inspoWaveFrame);inspoWaveFrame=null;}}
function startInspoWaveAnimation(){if(inspoWaveFrame!==null)return;const tick=()=>{inspoWaveFrame=null;const song=currentInspo(),audio=$('inspoAudio');if(!song||audio.paused||state?.mode!=='inspo'){if(song)positionPracticeMarker(song);return;}positionPracticeMarker(song);inspoWaveFrame=requestAnimationFrame(tick);};inspoWaveFrame=requestAnimationFrame(tick);}
function pauseInspoAudio(){stemPlayGeneration++;try{$('inspoAudio')?.pause();}catch{}try{$('inspoPhoneTake')?.pause();}catch{}stopInspoWaveAnimation();for(const audio of stemAudioElements())audio.pause();sendRemoteState();}
function setInspoTime(value){const song=currentInspo(),time=Math.max(0,Math.min(song?.audioDuration??0,Number(value)||0)),audio=$('inspoAudio');audio.currentTime=time;for(const stem of stemAudioElements())stem.currentTime=time;syncRemotePhoneTake(time,false);if(song)positionPracticeMarker(song);sendRemoteState();}
function updateStemVolumes(set=currentStemSet()){
 if(!set)return;const solo=set.stems.some(x=>x.solo);for(const audio of stemAudioElements()){const stem=set.stems.find(x=>x.name===audio.dataset.stem),auditioning=!!previewStemName;audio.volume=stem&&(auditioning?stem.name===previewStemName:!stem.muted&&(!solo||stem.solo))?Math.min(1,stem.gain*set.masterGain):0;audio.playbackRate=Number($('inspoSpeed').value)||1;}
}
function updateStemPreviewButtons(){const playing=!$('inspoAudio').paused;for(const button of $('stemRows').querySelectorAll('[data-stem-preview]')){const active=playing&&button.dataset.stemPreview===previewStemName;button.textContent=active?'❚❚':'▶';button.setAttribute('aria-pressed',String(active));button.title=active?'Pause preview':'Play only '+button.dataset.stemPreview+' from the current position';}}
async function playInspoAudio(){
 const generation=++stemPlayGeneration,song=currentInspo(),main=$('inspoAudio'),set=currentStemSet(song),range=song&&practiceRange(song);if(!song)return;if(range&&(main.currentTime<range.start||main.currentTime>=range.end))setInspoTime(range.start);
 if(set){main.muted=true;updateStemVolumes(set);for(const audio of stemAudioElements()){try{audio.currentTime=main.currentTime;audio.playbackRate=main.playbackRate;audio.play().catch(()=>{});}catch{}}}else main.muted=false;await main.play();
 if(set)await main.play();if(generation!==stemPlayGeneration){main.pause();return;}updateStemPreviewButtons();syncRemotePhoneTake(main.currentTime,true);sendRemoteState();
}
async function toggleStemPreview(name){const main=$('inspoAudio');if(previewStemName===name&&!main.paused){pauseInspoAudio();return;}previewStemName=name;updateStemVolumes();await playInspoAudio();updateStemPreviewButtons();}
function stopStemPreview(){pauseInspoAudio();previewStemName=null;setInspoTime(practiceRange(currentInspo())?.start??0);updateStemVolumes();updateStemPreviewButtons();}
function stemMixArgs(set=currentStemSet()){
 return set?{id:currentInspo().id,setId:set.id,masterGain:set.masterGain,stems:set.stems.map(x=>({name:x.name,gain:x.gain,muted:x.muted,solo:x.solo}))}:null;
}
function saveStemMix(set=currentStemSet()){clearTimeout(stemSaving);stemSaving=setTimeout(()=>{const args=stemMixArgs(set);if(args)send('inspoStemMixUpdate',args);},180);}
function applyStemPreset(name,set=currentStemSet()){
 if(!set)return;for(const stem of set.stems){stem.solo=false;stem.muted=name==='instrumental'?stem.name==='vocals':name==='acapella'?stem.name!=='vocals':name==='rhythm'?!['drums','bass'].includes(stem.name):name==='nodrums'?stem.name==='drums':false;stem.gain=1;}set.masterGain=1;renderStemMixer(currentInspo());saveStemMix(set);
}
function renderStemMixer(song){
 const sets=song.stemSets??[],set=currentStemSet(song),mixer=$('stemMixer');mixer.hidden=!set;$('stemStatus').textContent=stemBusy?'Working locally. This can take several minutes…':sets.length?`${sets.length} cached separation${sets.length===1?'':'s'} · original preserved`:(state?.stemEngine?.installed?'Engine ready · choose Clean or Detailed.':'First use downloads a private local CPU engine (about 1.5 GB).');
 if(!set){releaseStemAudio();$('inspoAudio').muted=false;return;}$('stemMode').value=set.mode;
 const tabs=$('stemSetTabs');tabs.replaceChildren();for(const item of sets){const button=el('button',item.id===set.id?'active':'',item.mode==='detailed'?'Detailed · 6':'Clean · 4');button.onclick=()=>{pauseInspoAudio();activeStemSetId=item.id;renderStemMixer(song);};tabs.append(button);}
 $('stemMaster').value=set.masterGain;$('stemMasterValue').value=Math.round(set.masterGain*100)+'%';const part=$('stemExportPart'),oldPart=part.value;part.replaceChildren(option('mix','Custom mix'));for(const stem of set.stems)part.append(option(stem.name,stem.name[0].toUpperCase()+stem.name.slice(1)));part.value=[...part.options].some(x=>x.value===oldPart)?oldPart:'mix';
 const host=$('stemAudioHost'),key=set.id+':'+set.created;if(host.dataset.key!==key){releaseStemAudio();host.dataset.key=key;for(const stem of set.stems){const audio=document.createElement('audio');audio.preload='none';audio.crossOrigin='anonymous';audio.src=stem.url;audio.dataset.stem=stem.name;host.append(audio);}if(remotePeer){ensureRemoteAudioGraph();routeRemoteOutput(remoteSession);}}
 const rows=$('stemRows');rows.replaceChildren();for(const stem of set.stems){const display=stem.name==='other'?'melody':stem.name,row=el('div','stemRow'),name=el('strong','stemName',display),mute=el('button','stemToggle'+(stem.muted?' active':''),'M'),solo=el('button','stemToggle'+(stem.solo?' active':''),'S'),gain=document.createElement('input'),value=el('output','stemGain',Math.round(stem.gain*100)+'%'),preview=el('button','stemPreview','▶'),stop=el('button','stemStop','■');gain.type='range';gain.min='0';gain.max='1';gain.step='.01';gain.value=stem.gain;mute.title='Mute '+display;solo.title='Solo '+display;preview.dataset.stemPreview=stem.name;stop.title='Stop preview and return to the start';stop.setAttribute('aria-label','Stop '+display+' preview');mute.onclick=()=>{stem.muted=!stem.muted;renderStemMixer(song);saveStemMix(set);sendRemoteState();};solo.onclick=()=>{stem.solo=!stem.solo;renderStemMixer(song);saveStemMix(set);sendRemoteState();};gain.oninput=()=>{stem.gain=Number(gain.value);value.value=Math.round(stem.gain*100)+'%';updateStemVolumes(set);};gain.onchange=()=>saveStemMix(set);preview.onclick=()=>toggleStemPreview(stem.name);stop.onclick=stopStemPreview;row.append(name,mute,solo,gain,value,preview,stop);rows.append(row);}
 updateStemVolumes(set);updateStemPreviewButtons();
}
async function pickInspoAudio(targetId=null){
 const target=targetId===null?null:(state?.inspirations??[]).find(x=>x.id===targetId);if(targetId!==null&&!target){toast('That inspiration is no longer open. Choose it again.',true);return;}
 try{const result=await request('inspoAudioPick',{id:target?.id??''});if(result?.id){if(target&&result.id!==target.id)throw new Error('The audio was not attached to the selected inspiration. Try again.');selectedInspoId=result.id;inspoSelection=null;toast(target?'Audio replaced.':'Inspiration created from audio.');}}catch(error){toast(error.message,true);}
}
async function uploadInspoAudio(file,targetId=''){
 if(inspoUploading)return;if(!/\.(mp3|wav|flac|m4a|aac|wma|aif|aiff)$/i.test(file.name)){toast('Use MP3, WAV, FLAC, M4A, AAC, WMA or AIFF audio.',true);return;}inspoUploading=true;$('inspoDropZone').classList.add('uploading');$('inspoAudioProgress').hidden=false;let begin=null;
 try{begin=await request('inspoUploadBegin',{name:file.name,mime:file.type,size:file.size,targetId});const size=begin.chunkLimit;for(let offset=0;offset<file.size;offset+=size){const data=await file.slice(offset,Math.min(file.size,offset+size)).arrayBuffer();await request('inspoUploadChunk',{id:begin.id,data:arrayBase64(data)});$('inspoAudioProgress').firstElementChild.style.width=(Math.min(file.size,offset+size)/file.size*100)+'%';}const done=await request('inspoUploadFinish',{id:begin.id});begin=null;selectedInspoId=done.id;inspoSelection=null;toast(targetId?'Audio attached.':'Inspiration created from audio.');}catch(error){toast(error.message,true);}finally{if(begin)send('inspoUploadCancel',{id:begin.id});inspoUploading=false;$('inspoDropZone').classList.remove('uploading');$('inspoAudioProgress').hidden=true;$('inspoAudioProgress').firstElementChild.style.width='0%';}
}
function openInspoEditor(song=null){
 editingInspoId=song?.id??null;inspoCoverData='';text('inspoEditorHeading',song?'Edit inspiration':'Add inspiration');
 $('inspoArtistInput').value=song?.artist??'';$('inspoTitleInput').value=song?.title??'';$('inspoAlbumInput').value=song?.album??'';$('inspoYearInput').value=song?.year??'';$('inspoFeaturedInput').value=song?.featuredArtists??'';$('inspoProducerInput').value=song?.producer??'';$('inspoLyricsInput').value=song?.lyrics??'';$('inspoNotesInput').value=song?.notes??'';$('inspoTagsInput').value=song?.tags?.join(', ')??'';$('inspoFavouriteInput').checked=!!song?.favourite;$('inspoCoverInput').value='';$('inspoAudioInput').value='';$('deleteInspo').hidden=!song;show('inspoEditorDialog');
}
$('addInspo').onclick=()=>openInspoEditor();$('closeInspoDetail').onclick=resetInspoHub;$('editInspo').onclick=()=>openInspoEditor(currentInspo());
$('favouriteInspo').onclick=async()=>{const song=currentInspo();if(song)await send('inspoSave',{id:song.id,favourite:!song.favourite});};$('inspoSearch').oninput=renderInspoHub;
$('inspoCoverInput').onchange=async()=>{const file=$('inspoCoverInput').files[0];if(!file){inspoCoverData='';return;}if(file.size>20*1024*1024){toast('Keep cover art under 20 MB.',true);$('inspoCoverInput').value='';return;}inspoCoverData=await fileData(file);};
$('inspoForm').onsubmit=async e=>{e.preventDefault();const audio=$('inspoAudioInput').files[0],args={id:editingInspoId??'',artist:$('inspoArtistInput').value,featuredArtists:$('inspoFeaturedInput').value,title:$('inspoTitleInput').value,album:$('inspoAlbumInput').value,year:Number($('inspoYearInput').value)||0,producer:$('inspoProducerInput').value,lyrics:$('inspoLyricsInput').value,notes:$('inspoNotesInput').value,tags:$('inspoTagsInput').value,favourite:$('inspoFavouriteInput').checked,coverData:inspoCoverData};try{const saved=await request('inspoSave',args);selectedInspoId=saved.id;$('inspoEditorDialog').close();if(audio)await uploadInspoAudio(audio,saved.id);else toast('Reference saved.');}catch(error){toast(error.message,true);}};
$('deleteInspo').onclick=async()=>{if(!editingInspoId||!confirm('Delete this inspiration reference?'))return;try{await request('inspoDelete',{id:editingInspoId});selectedInspoId=null;$('inspoEditorDialog').close();toast('Reference deleted.');}catch(error){toast(error.message,true);}};
$('browseInspoAudio').onclick=()=>pickInspoAudio();$('attachInspoAudio').onclick=$('replaceInspoAudio').onclick=()=>{const song=currentInspo();if(song)pickInspoAudio(song.id);};$('removeInspoAudio').onclick=async()=>{if(selectedInspoId&&confirm('Remove the attached practice audio? Lyrics and notes stay saved.'))await request('inspoAudioRemove',{id:selectedInspoId});};
$('saveInspoNotes').onclick=async()=>{const song=currentInspo();if(song){await request('inspoNotesUpdate',{id:song.id,notes:$('inspoStudyNotes').value});toast('Song notes saved.');}};
for(let i=1;i<=20;i++)$('inspoLineSyllables').append(option(String(i),String(i)));
$('saveInspoLine').onclick=async()=>{const song=currentInspo();if(!song||inspoLineIndex==null)return;await request('inspoLineUpdate',{id:song.id,line:inspoLineIndex,syllables:Number($('inspoLineSyllables').value)||0,note:$('inspoLineNote').value});$('inspoLineDialog').close();toast('Line note saved.');};
$('clearInspoLine').onclick=async()=>{const song=currentInspo();if(!song||inspoLineIndex==null)return;await request('inspoLineUpdate',{id:song.id,line:inspoLineIndex,syllables:0,note:''});$('inspoLineDialog').close();};
$('inspoAudio').ontimeupdate=()=>{const song=currentInspo(),audio=$('inspoAudio'),range=song&&practiceRange(song);if(range&&inspoLooping&&audio.currentTime>=range.end-.015){setInspoTime(range.start);if(audio.paused)playInspoAudio();}const now=performance.now();if(!audio.paused&&now>=stemSyncAfter){for(const stem of stemAudioElements())if(stem.readyState>=1&&Math.abs(stem.currentTime-audio.currentTime)>.75){try{stem.currentTime=audio.currentTime;}catch{}}stemSyncAfter=now+2000;}syncRemotePhoneTake(audio.currentTime,!audio.paused);if(song){text('inspoAudioTime',`${formatPracticeTime(audio.currentTime)} / ${formatPracticeTime(song.audioDuration)}`);if(audio.paused)positionPracticeMarker(song);}};
$('inspoAudio').onplay=()=>{text('inspoAudioPlay','❚❚');updateStemPreviewButtons();startInspoWaveAnimation();};$('inspoAudio').onpause=()=>{stopInspoWaveAnimation();for(const audio of stemAudioElements())audio.pause();text('inspoAudioPlay','▶');updateStemPreviewButtons();const song=currentInspo();if(song)positionPracticeMarker(song);};$('inspoAudio').onended=()=>{stopInspoWaveAnimation();for(const audio of stemAudioElements())audio.pause();text('inspoAudioPlay','▶');updateStemPreviewButtons();const song=currentInspo();if(song)positionPracticeMarker(song);};
$('inspoAudioPlay').onclick=()=>{if($('inspoAudio').paused){previewStemName=null;updateStemVolumes();playInspoAudio();}else pauseInspoAudio();};
$('inspoBackFive').onclick=()=>setInspoTime($('inspoAudio').currentTime-5);$('inspoForwardFive').onclick=()=>setInspoTime($('inspoAudio').currentTime+5);$('inspoSpeed').onchange=()=>{const rate=Number($('inspoSpeed').value);$('inspoAudio').playbackRate=rate;for(const audio of stemAudioElements())audio.playbackRate=rate;};
$('inspoLoopToggle').onclick=()=>{inspoLooping=!inspoLooping;$('inspoLoopToggle').setAttribute('aria-pressed',String(inspoLooping));text('inspoLoopToggle',inspoLooping?'↻ Loop on':'↻ Loop off');};
function waveTime(event,song,view=inspoWaveView(song)){const rect=$('inspoWaveCanvas').getBoundingClientRect();return Math.max(0,Math.min(song.audioDuration,view.start+(event.clientX-rect.left)/rect.width*view.duration));}
$('inspoWaveform').onpointerdown=e=>{const song=currentInspo();if(!song?.audioUrl)return;const view=inspoWaveView(song),time=waveTime(e,song,view);inspoWaveDrag={start:time,view};inspoSelection={start:time,end:time};inspoSelectionSongId=song.id;activeInspoLoopId=null;$('inspoWaveform').setPointerCapture(e.pointerId);updatePracticeSelection(song);};
$('inspoWaveform').onpointermove=e=>{const song=currentInspo();if(!song||!inspoWaveDrag)return;const time=waveTime(e,song,inspoWaveDrag.view);inspoSelection={start:Math.min(inspoWaveDrag.start,time),end:Math.max(inspoWaveDrag.start,time)};updatePracticeSelection(song);};
$('inspoWaveform').onpointerup=e=>{const song=currentInspo();if(!song||!inspoWaveDrag)return;const point=waveTime(e,song,inspoWaveDrag.view);if(Math.abs(point-inspoWaveDrag.start)<inspoWaveDrag.view.duration*.003){setInspoTime(point);inspoSelection=null;}else setInspoTime(inspoSelection.start);$('inspoWaveform').releasePointerCapture(e.pointerId);inspoWaveDrag=null;updatePracticeSelection(song);};
$('inspoSetStart').onclick=()=>{const song=currentInspo();if(!song)return;const current=Math.max(0,Math.min(song.audioDuration-.05,$('inspoAudio').currentTime)),end=Math.max(current+.05,practiceRange(song)?.end??Math.min(song.audioDuration,current+10));inspoSelection={start:current,end:Math.min(song.audioDuration,end)};inspoSelectionSongId=song.id;updatePracticeSelection(song);};
$('inspoSetEnd').onclick=()=>{const song=currentInspo();if(!song)return;const current=Math.max(.05,Math.min(song.audioDuration,$('inspoAudio').currentTime)),start=Math.min(current-.05,practiceRange(song)?.start??Math.max(0,current-10));inspoSelection={start:Math.max(0,start),end:current};inspoSelectionSongId=song.id;updatePracticeSelection(song);};
$('saveInspoLoop').onclick=async()=>{const song=currentInspo(),range=song&&practiceRange(song);if(!song||!range)return;const saved=await request('inspoLoopSave',{id:song.id,loopId:activeInspoLoopId||'',name:$('inspoLoopName').value,start:range.start,end:range.end});activeInspoLoopId=saved.id;toast('Practice loop saved.');};
$('sendInspoLoop').onclick=async()=>{const song=currentInspo(),range=song&&practiceRange(song);if(!song||!range)return;try{const share=await request('inspoLoopShare',{id:song.id,start:range.start,end:range.end,name:$('inspoLoopName').value});openPhoneShareDialog(share);}catch(error){toast(error.message,true);}};
$('separateStems').onclick=async()=>{const song=currentInspo();if(!song||stemBusy)return;const mode=$('stemMode').value,label=mode==='detailed'?'six detailed stems':'four clean stems';if(!state?.stemEngine?.installed&&!confirm('First use downloads the private local stem engine (about 1.5 GB). It stays on this PC and works offline afterwards. Continue?'))return;if((song.stemSets??[]).some(x=>x.mode===mode)&&!confirm(`Replace the cached ${label}? The original song will stay untouched.`))return;stemBusy=true;$('separateStems').disabled=true;try{if(!state?.stemEngine?.installed)await request('inspoStemInstall');await request('inspoStemSeparate',{id:song.id,mode});toast(`${label[0].toUpperCase()+label.slice(1)} ready.`);}catch(error){toast(error.message,true);}finally{stemBusy=false;$('separateStems').disabled=false;const fresh=currentInspo();if(fresh)renderStemMixer(fresh);}};
$('stemMode').onchange=()=>{const song=currentInspo(),found=(song?.stemSets??[]).find(x=>x.mode===$('stemMode').value);if(found){pauseInspoAudio();activeStemSetId=found.id;renderStemMixer(song);}};
document.querySelectorAll('[data-stem-preset]').forEach(button=>button.onclick=()=>applyStemPreset(button.dataset.stemPreset));
$('stemMaster').oninput=()=>{const set=currentStemSet();if(!set)return;set.masterGain=Number($('stemMaster').value);$('stemMasterValue').value=Math.round(set.masterGain*100)+'%';updateStemVolumes(set);};$('stemMaster').onchange=()=>saveStemMix();
function stemRangeArgs(song){const selected=$('stemExportRange').value==='selection'?practiceRange(song):null;if($('stemExportRange').value==='selection'&&!selected)throw new Error('Drag across the waveform or choose a saved loop first.');return {start:selected?.start??0,end:selected?.end??song.audioDuration};}
$('exportStemMix').onclick=async()=>{const song=currentInspo(),set=currentStemSet(song);if(!song||!set)return;try{await request('inspoStemMixUpdate',stemMixArgs(set));const range=stemRangeArgs(song),only=$('stemExportPart').value==='mix'?'':$('stemExportPart').value;await request('inspoStemExport',{id:song.id,setId:set.id,only,...range});toast('Stem export saved.');}catch(error){toast(error.message,true);}};
$('shareStemMix').onclick=async()=>{const song=currentInspo(),set=currentStemSet(song);if(!song||!set)return;try{await request('inspoStemMixUpdate',stemMixArgs(set));const range=stemRangeArgs(song),only=$('stemExportPart').value==='mix'?'':$('stemExportPart').value,share=await request('inspoStemShare',{id:song.id,setId:set.id,only,...range});openPhoneShareDialog(share);}catch(error){toast(error.message,true);}};
$('deleteStemSet').onclick=async()=>{const song=currentInspo(),set=currentStemSet(song);if(!song||!set||!confirm(`Remove the cached ${set.mode} stems? The original song stays untouched.`))return;pauseInspoAudio();await request('inspoStemDelete',{id:song.id,setId:set.id});activeStemSetId=null;toast('Stem cache removed.');};
function logicalStemState(set=currentStemSet()){
 const group=name=>set?.stems.filter(x=>name==='melody'?!['vocals','drums','bass'].includes(x.name):x.name===name)??[];
 return Object.fromEntries(['vocals','drums','bass','melody'].map(name=>[name,group(name).some(x=>!x.muted)]));
}
function setLogicalStem(name,enabled){const set=currentStemSet();if(!set)return;const members=set.stems.filter(x=>name==='melody'?!['vocals','drums','bass'].includes(x.name):x.name===name);for(const stem of members){stem.muted=!enabled;stem.solo=false;}renderStemMixer(currentInspo());saveStemMix(set);sendRemoteState();}
function remoteWriting(song){return state?.writings?.find(x=>x.id===state.activeWritingId)?.text||song?.lyrics||'';}
function recordRemoteProject(){return state?.projects?.find(x=>x.id===remoteTargetId);}
function recordRemoteWriting(){const id=state?.project?.writingId||state?.activeWritingId;return state?.writings?.find(x=>x.id===id)?.text||'';}
function remoteElements(){if(remoteTargetKind==='record')return [recordRemoteAudio];const set=currentStemSet(),elements=set?stemAudioElements():[$('inspoAudio')];if(remotePhoneTake?.url)elements.push($('inspoPhoneTake'));return elements.filter(Boolean);}
function sendRemoteState(full=false){
 if(remoteChannel?.readyState!=='open')return;const appearance=typeof activeAppearance==='function'?activeAppearance():AppearanceModel.resolve(state?.settings),track=remoteDestination?.stream.getAudioTracks()[0];let live;
 if(remoteTargetKind==='record'){
  const item=recordRemoteProject(),opened=state?.project;if(!item||opened?.id!==item.id)return;live={type:full?'state':'clock',mode:'record',capabilities:{stems:false,latestTake:false,recordToProject:true},duration:item.duration,position:transport.position,playing:transport.playing,loop:!!opened.loop,outputMode:remoteOutputMode,stems:{},latestTake:false,latestTakeEnabled:false,senderAudioState:remoteAudioContext?.state??'missing',senderTrackState:track?.readyState??'missing'};
  if(full)Object.assign(live,{title:item.name,lyrics:recordRemoteWriting(),peaks:opened.peaks,spectrum:opened.spectrum,theme:appearance.theme.id,spectrumPalette:appearance.theme.spectrum??[]});
 }else{
  const song=currentInspo(),set=currentStemSet(song),main=$('inspoAudio');if(!song||!set)return;live={type:full?'state':'clock',mode:'inspo',capabilities:{stems:true,latestTake:true,recordToProject:false},duration:song.audioDuration,position:main.currentTime,playing:!main.paused,loop:inspoLooping,outputMode:remoteOutputMode,stems:logicalStemState(set),latestTake:!!remotePhoneTake,latestTakeEnabled:remoteTakeEnabled,senderAudioState:remoteAudioContext?.state??'missing',senderTrackState:track?.readyState??'missing'};
  if(full)Object.assign(live,{title:`${song.artist} — ${song.title}`,lyrics:remoteWriting(song),peaks:song.audioPeaks,spectrum:song.audioSpectrum,theme:appearance.theme.id,spectrumPalette:appearance.theme.spectrum??[]});
 }
 try{remoteChannel.send(JSON.stringify(live));}catch{}
}
function ensureRemoteAudioGraph(){
 const elements=remoteElements();if(!elements.length)return null;remoteAudioContext??=new AudioContext({latencyHint:'interactive',sampleRate:48000});if(!remoteAudioContext.datasetBound){remoteAudioContext.datasetBound=true;remoteAudioContext.onstatechange=()=>sendRemoteState(true);}if(!remoteDestination){remoteDestination=remoteAudioContext.createMediaStreamDestination();remoteDestination.channelCount=2;remoteDestination.channelCountMode='explicit';remoteDestination.channelInterpretation='speakers';}for(const audio of elements)if(audio&&!remoteAudioSources.has(audio)){const source=remoteAudioContext.createMediaElementSource(audio);remoteAudioSources.set(audio,source);}return remoteDestination;
}
function unlockRemoteAudio(){ensureRemoteAudioGraph();const pending=remoteAudioContext?.resume();pending?.then(()=>sendRemoteState(true)).catch(()=>{});return pending;}
function routeRemoteOutput(mode=remoteOutputMode){if(['phone','pc','both'].includes(mode))remoteOutputMode=mode;const active=remoteSession?remoteOutputMode:'pc',allowed=new Set(remoteElements());for(const [audio,source] of remoteAudioSources){try{source.disconnect();if(!allowed.has(audio))continue;if(remoteTargetKind!=='record'&&(active==='pc'||active==='both'))source.connect(remoteAudioContext.destination);if((active==='phone'||active==='both')&&remoteDestination)source.connect(remoteDestination);}catch{}}unlockRemoteAudio();if(remoteTargetKind==='record'&&lastRecordRemoteOutput!==active){lastRecordRemoteOutput=active;send('remoteRecordControl',{action:'output',mode:active});}sendRemoteState();}
function waitRemoteIce(peer){return peer.iceGatheringState==='complete'?Promise.resolve():new Promise(resolve=>{const done=()=>{if(peer.iceGatheringState==='complete'){peer.removeEventListener('icegatheringstatechange',done);resolve();}};peer.addEventListener('icegatheringstatechange',done);setTimeout(resolve,5000);});}
async function startRemotePeer(){
 closeRemotePeer(false);const peer=remotePeer=new RTCPeerConnection({iceServers:[{urls:'stun:stun.cloudflare.com:3478'}]});remoteChannel=peer.createDataChannel('margin-and-mic');bindRemoteChannel(remoteChannel);const destination=ensureRemoteAudioGraph(),track=destination?.stream.getAudioTracks()[0];remoteAudioSender=null;if(track){track.contentHint='music';remoteAudioSender=peer.addTrack(track,destination.stream);}routeRemoteOutput();peer.onconnectionstatechange=()=>{if(peer!==remotePeer)return;const status=peer.connectionState;if(status==='connected'){clearTimeout(remoteReconnectTimer);remoteReconnectTimer=null;}else if(status==='disconnected'||status==='failed'){text('remoteStudioStatus',status==='disconnected'?'Phone link interrupted · waiting for the network…':'Phone link interrupted · rebuilding it…');clearTimeout(remoteReconnectTimer);remoteReconnectTimer=setTimeout(()=>{if(peer===remotePeer)startRemotePeer().catch(error=>text('remoteStudioStatus','Reconnect failed: '+error.message));},status==='failed'?500:4000);}};const offer=await peer.createOffer();await peer.setLocalDescription(offer);if(remoteAudioSender){const parameters=remoteAudioSender.getParameters();if(parameters.encodings?.length){parameters.encodings[0].maxBitrate=192000;remoteAudioSender.setParameters(parameters).catch(()=>{});}}await waitRemoteIce(peer);if(peer!==remotePeer)return;await request('remoteOffer',{offer:JSON.stringify(peer.localDescription)});
}
async function acceptRemoteAnswer(answer){if(!remotePeer||remotePeer.signalingState==='closed')return;try{await remotePeer.setRemoteDescription(JSON.parse(answer));text('remoteStudioStatus','Phone paired · the live mix is starting.');}catch(error){text('remoteStudioStatus','Pairing failed: '+error.message);}}
function bindRemoteChannel(value){
 remoteChannel=value;value.onopen=()=>{remoteSession=true;routeRemoteOutput();text('remoteStudioStatus','Phone connected · live mix is playing there.');sendRemoteState(true);clearInterval(remoteStateTimer);remoteStateTimer=setInterval(sendRemoteState,250);};
 value.onclose=()=>{remoteSession=false;routeRemoteOutput();text('remoteStudioStatus','Phone disconnected · Windows output restored.');clearInterval(remoteStateTimer);remoteStateTimer=null;};
 value.onmessage=e=>{if(typeof e.data!=='string')return;let message;try{message=JSON.parse(e.data);}catch{return;}handleRemoteMessage(message);};
}
function syncRecordRemoteTransport(value=transport){
 if(remoteTargetKind!=='record'||!remotePeer)return;const item=recordRemoteProject();if(!item||state?.mode!=='record'||state.project?.id!==item.id){closeRemotePeer(true);return;}const now=performance.now(),position=Math.max(0,Math.min(item.duration,value.position||0));if(recordRemoteAudio.src&&recordRemoteAudio.readyState&&Math.abs(recordRemoteAudio.currentTime-position)>.12&&now-lastRecordRemoteSync>300){lastRecordRemoteSync=now;try{recordRemoteAudio.currentTime=position;}catch{}}
 if(remoteSession&&value.playing){if(recordRemoteAudio.paused)recordRemoteAudio.play().catch(()=>{});}else if(!recordRemoteAudio.paused)recordRemoteAudio.pause();sendRemoteState();
}
function handleRemoteMessage(message){
 const record=remoteTargetKind==='record',song=record?null:currentInspo(),main=$('inspoAudio');if(record?!recordRemoteProject():!song)return;
 if(message.type==='ready'){unlockRemoteAudio();sendRemoteState(true);return;}if(message.type==='play'){unlockRemoteAudio();if(record)send('remoteRecordControl',{action:'play',position:transport.position});else main.paused?playInspoAudio():pauseInspoAudio();return;}if(message.type==='seek'){if(record)send('remoteRecordControl',{action:'seek',position:message.position,play:!!message.play});else{setInspoTime(message.position);if(message.play){unlockRemoteAudio();playInspoAudio();}}return;}if(message.type==='output'){unlockRemoteAudio();routeRemoteOutput(message.mode);sendRemoteState(true);return;}if(message.type==='loop'){if(record)send('remoteRecordControl',{action:'loop',enabled:!!message.enabled});else{inspoLooping=!!message.enabled;$('inspoLoopToggle').setAttribute('aria-pressed',String(inspoLooping));text('inspoLoopToggle',inspoLooping?'↻ Loop on':'↻ Loop off');sendRemoteState();}return;}if(message.type==='stem'&&!record){setLogicalStem(message.name,!!message.enabled);return;}if(message.type==='takeToggle'&&!record){remoteTakeEnabled=!!message.enabled;renderRemoteTakePanel();syncRemotePhoneTake(main.currentTime,!main.paused);sendRemoteState();return;}if(message.type==='recordStart'){unlockRemoteAudio();if(record)send('remoteRecordControl',{action:'seek',position:message.position,play:true});else{setInspoTime(message.position);playInspoAudio();}return;}
 if(message.type==='takeBegin'){remoteUploadChain=Promise.resolve(request('remoteTakeBegin',{uploadId:message.id,start:message.start,size:message.size,timingReliable:!!message.timingReliable}));return;}
 if(message.type==='takeChunk'){remoteUploadChain=remoteUploadChain.then(()=>request('remoteTakeChunk',{uploadId:message.id,data:message.data}));return;}
 if(message.type==='takeEnd')remoteUploadChain=remoteUploadChain.then(()=>request('remoteTakeFinish',{uploadId:message.id})).then(result=>{if(result.mode==='record'){remoteChannel?.send(JSON.stringify({type:'takeSaved',mode:'record',takeName:result.takeName,projectName:result.projectName}));sendRemoteState(true);return;}installRemotePhoneTake(result);inspoSelection={start:result.start,end:Math.min(song.audioDuration,result.start+result.duration)};inspoSelectionSongId=song.id;activeInspoLoopId=null;inspoLooping=true;$('inspoLoopToggle').setAttribute('aria-pressed','true');text('inspoLoopToggle','↻ Loop on');updatePracticeSelection(song);setInspoTime(result.start);playInspoAudio();remoteChannel?.send(JSON.stringify({type:'takeSaved',mode:'inspo'}));sendRemoteState();}).catch(error=>{toast(error.message,true);remoteChannel?.send(JSON.stringify({type:'takeError',message:error.message}));});
}
function installRemotePhoneTake(value){remotePhoneTake=value;remoteTakeEnabled=true;const audio=$('inspoPhoneTake');audio.src=value.url;audio.load();renderRemoteTakePanel();ensureRemoteAudioGraph();if(remoteSession)routeRemoteOutput();}
function renderRemoteTakePanel(){$('remoteTakePanel').hidden=!remotePhoneTake;$('remoteTakeToggle').setAttribute('aria-pressed',String(remoteTakeEnabled));text('remoteTakeToggle',`My latest take · ${remoteTakeEnabled?'ON':'OFF'}`);}
function syncRemotePhoneTake(time,playing){const audio=$('inspoPhoneTake');if(!remotePhoneTake?.url||!remoteTakeEnabled){audio.pause();return;}const local=time-remotePhoneTake.start,inRange=local>=0&&local<remotePhoneTake.duration;if(!inRange){audio.pause();if(local<0)audio.currentTime=0;return;}if(Math.abs(audio.currentTime-local)>.09)audio.currentTime=local;if(playing&&audio.paused)audio.play().catch(()=>{});if(!playing&&!audio.paused)audio.pause();}
function setRecordRemoteDock(message,status='preparing'){const label=$('recordRemoteMiniStatus'),dot=$('recordRemoteDot');if(label)label.textContent=message;if(dot)dot.className=status;}
function applyRemoteStudioShare(share,message){remoteNativeShare=share;$('remoteStudioInternet').checked=!!share.internetEnabled;$('recordRemoteMiniQr').src=share.qr;$('remoteStudioQr').src=share.qr;$('remoteStudioUrl').value=share.url;const route=share.route==='internet'?'Internet fallback ready':'Direct Wi-Fi ready';setRecordRemoteDock(message||route,remoteNativeConnected?'connected':'ready');text('remoteStudioStatus',remoteNativeConnected?'First Draft Pocket connected · local recording is protected.':route+' · scan with the Android app.');}
function updateRemoteStudioShare(message){if(state?.mode!=='record'||message.targetId!==state.project?.id)return;applyRemoteStudioShare(message.share,message.share.route==='internet'?'Wi-Fi + fallback ready':'Direct Wi-Fi ready');}
function updateRemoteStudioStatus(message){if(message.targetId&&message.targetId!==state?.project?.id)return;if(message.status==='connected')remoteNativeConnected=true;setRecordRemoteDock(message.message,remoteNativeConnected?'connected':message.status==='error'?'error':'preparing');text('remoteStudioStatus',message.message);}
let restoredPhoneProject=null;
function renderRecordRemoteDock(){
 const dock=$('recordRemoteDock');if(!dock)return;
 const active=state?.mode==='record'&&!!state.project;
 dock.hidden=!active;
 if(!active){restoredPhoneProject=null;return;}
 if(restoredPhoneProject!==state.project.id){
  restoredPhoneProject=state.project.id;
  if(state.project.phonePaired&&!remoteNativeShare){
   const id=state.project.id;
   // A rapid second change can arrive while the old server is closing.
   Promise.resolve(remoteNativePreparing).then(()=>{
    if(state?.project?.id===id&&state.project.phonePaired&&!remoteNativeShare)prepareRecordRemote(id,false,false,true);
   });
  }
 }
 if(remoteTargetKind==='record'&&remoteTargetId===state.project.id&&remoteNativeShare){
  setRecordRemoteDock(remoteNativeConnected?'Phone connected':remoteNativeShare.route==='internet'?'Wi-Fi + fallback ready':'Scan with First Draft Pocket',remoteNativeConnected?'connected':'ready');
 }else if(!remoteNativePreparing)setRecordRemoteDock('Create pairing code','idle');
}
function scheduleRecordRemoteRetry(targetId){
 clearTimeout(remoteNativeRetryTimer);const delay=Math.min(30000,5000*Math.max(1,remoteNativeFailures));
 remoteNativeRetryTimer=setTimeout(()=>{
  remoteNativeRetryTimer=null;
  if(state?.mode==='record'&&state.project?.id===targetId&&(state.project.phonePaired||$('remoteStudioDialog').open||$('sharePanel').matches(':popover-open')))prepareRecordRemote(targetId,false,false,true);
  else renderRecordRemoteDock();
 },delay);
}
function showRemoteDialog(mode){
 for(const hint of $('remoteStudioDialog').querySelectorAll('[data-pair-help]'))hint.hidden=hint.dataset.pairHelp!==mode;
 if(!$('remoteStudioDialog').open)show('remoteStudioDialog');
}
async function prepareRecordRemote(targetId=state?.project?.id,showDialog=false,force=false,automatic=false){if(!targetId||state?.mode!=='record'||state.project?.id!==targetId)return null;if(showDialog)showRemoteDialog('pocket');if(!force&&remoteTargetKind==='record'&&remoteTargetId===targetId&&remoteNativeShare){applyRemoteStudioShare(remoteNativeShare);return remoteNativeShare;}if(remoteNativePreparing)return remoteNativePreparing;
 remoteNativePreparing=(async()=>{try{clearTimeout(remoteNativeRetryTimer);remoteNativeRetryTimer=null;setRecordRemoteDock('Preparing direct link…');text('remoteStudioStatus','Preparing a direct connection to this project…');if(remoteTargetKind&&(remoteTargetKind!=='record'||remoteTargetId!==targetId)||force)await closeRemotePeer(true);if(state?.mode!=='record'||state.project?.id!==targetId)return null;remoteTargetKind='record';remoteTargetId=targetId;const item=recordRemoteProject();remoteOutputMode='phone';lastRecordRemoteOutput='';remoteNativeConnected=false;if(item?.audioUrl){recordRemoteAudio.src=item.audioUrl;recordRemoteAudio.load();}const share=await request('remoteStart',{kind:'record',id:targetId,automatic});if(state?.mode!=='record'||state.project?.id!==targetId)return null;remoteNativeFailures=0;applyRemoteStudioShare(share);return share;}catch(error){remoteNativeFailures++;remoteNativeShare=null;remoteNativeConnected=false;$('recordRemoteMiniQr').removeAttribute('src');setRecordRemoteDock('Connection failed · retry','error');text('remoteStudioStatus','Could not prepare First Draft Pocket: '+error.message);clientLog('error',`prepare target=${targetId.slice(0,8)} attempt=${remoteNativeFailures} error=${error.message}`);if(showDialog)toast(error.message,true);scheduleRecordRemoteRetry(targetId);return null;}finally{remoteNativePreparing=null;}})();return remoteNativePreparing;}
async function closeRemotePeer(stopNative=true){const hadNativeSession=stopNative&&!!remoteTargetKind;clearInterval(remoteStateTimer);clearTimeout(remoteReconnectTimer);remoteStateTimer=null;remoteReconnectTimer=null;remoteSession=false;try{remoteChannel?.close();remotePeer?.close();}catch{}remoteChannel=null;remotePeer=null;remoteAudioSender=null;if(stopNative){clearTimeout(remoteNativeRetryTimer);remoteNativeRetryTimer=null;remoteTargetKind=remoteTargetId='';lastRecordRemoteOutput='';remoteOutputMode='phone';remoteNativeShare=null;remoteNativeConnected=false;$('recordRemoteMiniQr')?.removeAttribute('src');}routeRemoteOutput();recordRemoteAudio.pause();if(hadNativeSession)try{await request('remoteStop');}catch{}}
async function openRemoteStudio(kind){
 if(kind==='record'){await prepareRecordRemote(state?.project?.id,true);return;}
 const target=currentInspo();if(!target||!currentStemSet(target))return;const button=$('remoteStudioButton');
 try{button.disabled=true;if(remoteTargetKind&&(remoteTargetKind!==kind||remoteTargetId!==target.id))await closeRemotePeer(true);remoteTargetKind=kind;remoteTargetId=target.id;remoteOutputMode='phone';lastRecordRemoteOutput='';
  unlockRemoteAudio();const share=await request('remoteStart',{kind,id:target.id});$('remoteStudioInternet').checked=!!share.internetEnabled;$('remoteStudioQr').src=share.qr;$('remoteStudioUrl').value=share.url;text('remoteStudioStatus',remoteSession?'Phone connected · live audio is playing there.':'Waiting for your phone…');showRemoteDialog('guest');if(!remoteSession)await startRemotePeer();
 }catch(error){await closeRemotePeer(true);$('remoteStudioQr').removeAttribute('src');$('remoteStudioUrl').value='';$('remoteStudioDialog').close();toast(error.message,true);}finally{button.disabled=false;}
}
$('remoteStudioButton').onclick=()=>openRemoteStudio('inspo');$('recordRemoteButton').onclick=async()=>{
 if(remoteNativeShare||remoteNativePreparing){await openRemoteStudio('record');return;}
 $('recordRemoteButton').disabled=true;
 try{await prepareRecordRemote(state.project?.id,false);}
 finally{$('recordRemoteButton').disabled=false;}
};
$('disconnectPocket').onclick=async()=>{
 const studio=remoteTargetKind==='record';
 await closeRemotePeer(true);
 if(studio){if(state?.project)state.project.phonePaired=false;await request('remoteReset',{kind:'record'});}
 $('remoteStudioDialog').close();
 $('remoteStudioQr').removeAttribute('src');$('remoteStudioUrl').value='';renderRecordRemoteDock();
 toast('First Draft Pocket disconnected.');
};
$('remoteStudioUrl').onclick=()=>$('remoteStudioUrl').select();$('remoteStudioCopy').onclick=async()=>{const value=$('remoteStudioUrl').value;if(!value)return;try{await navigator.clipboard.writeText(value);toast('Pairing link copied.');}catch{$('remoteStudioUrl').select();document.execCommand('copy');toast('Pairing link copied.');}};$('remoteStudioClose').onclick=()=>$('remoteStudioDialog').close();$('remoteTakeToggle').onclick=()=>{remoteTakeEnabled=!remoteTakeEnabled;renderRemoteTakePanel();syncRemotePhoneTake($('inspoAudio').currentTime,!$('inspoAudio').paused);sendRemoteState();};
$('remoteStudioLogs').onclick=()=>send('openLogs');$('remoteStudioStop').onclick=async()=>{const id=state?.project?.id;await closeRemotePeer(true);if(id){await request('remoteReset',{kind:'record',id});await prepareRecordRemote(id,true,true);}};
new ResizeObserver(()=>{const song=currentInspo();if(song&&state?.mode==='inspo'&&song._detailLoaded)drawInspoWave(song);}).observe($('inspoPractice'));
for(const event of ['dragenter','dragover'])document.addEventListener(event,e=>{if(state?.mode!=='inspo'||![...e.dataTransfer.types].includes('Files'))return;e.preventDefault();e.dataTransfer.dropEffect='copy';$('inspoDropZone').classList.add('dragging');});
document.addEventListener('dragleave',e=>{if(state?.mode==='inspo'&&!e.relatedTarget)$('inspoDropZone').classList.remove('dragging');});document.addEventListener('drop',e=>{if(state?.mode!=='inspo')return;const file=[...e.dataTransfer.files].find(x=>/\.(mp3|wav|flac|m4a|aac|wma|aif|aiff)$/i.test(x.name));if(!file)return;e.preventDefault();$('inspoDropZone').classList.remove('dragging');const card=e.target.closest('[data-inspo-id]'),targetId=card?.dataset.inspoId||(e.target.closest('#inspoDetail')?selectedInspoId:'')||'';uploadInspoAudio(file,targetId);});
function arrayBase64(buffer){const bytes=new Uint8Array(buffer);let binary='';for(let i=0;i<bytes.length;i+=32768)binary+=String.fromCharCode(...bytes.subarray(i,i+32768));return btoa(binary);}
function fileData(file){return new Promise((resolve,reject)=>{const reader=new FileReader();reader.onload=()=>resolve(reader.result);reader.onerror=()=>reject(reader.error);reader.readAsDataURL(file);});}

// This script loads after the native hello may have already delivered state.
if(state)renderCreativeHubs();

$('remoteStudioInternet').onchange=async()=>{const box=$('remoteStudioInternet'),enabled=box.checked;box.disabled=true;try{const share=await request('remoteInternet',{enabled});if(share.url)applyRemoteStudioShare(share,enabled?'Internet fallback requested':'Local Wi-Fi only');}catch(e){box.checked=!enabled;toast(e.message,true);}finally{box.disabled=false;}};
