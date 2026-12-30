'use strict';
// One drawer shared between the Studio sidebar and the expanded editor.
// Only the revision and count travel with normal Studio state.
window.lyricStash=(()=>{
 const drawer=$('stashDrawer'),list=$('stashList'),search=$('stashSearch'),near=$('stashNear');
 const toggles=[$('recordStash'),$('editorStash')],quick=$('stashIdea');
 const icons={
  pin:'M8 3h8l-1 2v5l3 3v1H6v-1l3-3V5zm4 11v7',
  remove:'M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 10v7m4-7v7',
  plus:'M5 12h14M12 5v14'
 };
 const studio=()=>state?.mode==='record';
 const surface=()=>studio()?'record':'editor';
 const note=()=>studio()?selectedWriting():activeWriting();
 const beat=()=>Number((project?.bpm||note()?.originalBpm||0).toFixed(1));
 let book=null,loading=false,opened=false,nearby=false,lastView='',lastLocation='';
 function available(){
  if(state?.stashRevision)return true;
  toast('Reopen First Draft from its desktop shortcut to finish updating Stash.',true);
  return false;
 }
 function button(label,tip,run,icon){
  const b=el('button');b.type='button';b.title=tip;b.setAttribute('aria-label',tip);
  if(icon){
   const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');
   svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
   const path=document.createElementNS(svg.namespaceURI,'path');path.setAttribute('d',icons[icon]);
   svg.append(path);b.append(svg);
  }
  if(label)b.append(el('span',null,label));
  b.onclick=run;return b;
 }
 function feedback(message,revision,canOpen=false){
  toast(message);
  const bar=$('toast');
  function hide(){clearTimeout(toastTimer);bar.hidden=true;}
  if(canOpen&&!opened)bar.append(button('Open Stash','Open Stash',()=>{hide();toggle(true);}));
  if(revision)bar.append(button('Undo','Undo this Stash change',()=>{hide();change({action:'undo',revision});}));
  clearTimeout(toastTimer);toastTimer=setTimeout(()=>bar.hidden=true,8000);
 }
 function changed({revision,count}){
  if(!state)return;
  state.stashRevision=revision;state.stashCount=count;
  if(book?.revision!==revision)book=null;
  refresh();
 }
 function accept(data){
  book=data;
  changed({revision:data.revision,count:data.entries.length});
 }
 async function load(){
  if(loading||!opened||transport.recording)return;
  loading=true;
  try{accept(await request('stash',{action:'list'}));}
  catch(e){
   list.replaceChildren(button('Retry','Retry loading Stash',load));
   toast(e.message,true);
  }finally{loading=false;}
 }
 async function change(op){
  if(!available())return false;
  if(transport.recording){toast('Finish recording to change Stash.');return false;}
  try{
   const data=await request('stash',op);
   const saved=op.action==='save';
   if(saved){search.value='';nearby=false;list.scrollTop=0;}
   accept(data);
   if(saved){
    const n=StashModel.countLines(op.text);
    const label=n>1?n+' lines':op.label==='Stash selection'?'Selection':'Line';
    feedback(op.voice?'Saved to Voice Stash':data.duplicate?'Already stashed · moved to recent':label+' stashed',data.revision,true);
    const target=[...list.children].find(child=>child.dataset.entry===data.entryId);
    if(target){target.classList.add('stashNew');list.scrollTop=Math.max(0,target.offsetTop-4);}
   }
   if(op.action==='removeVoice')feedback('Voice removed · words kept',data.revision);
   if(op.action==='remove')feedback('Removed from Stash',data.revision);
   if(op.action==='undo')toast('Stash change undone.');
   return true;
  }catch(e){toast(e.message,true);return false;}
 }
 function source(w){
  return {title:w?.title||'',writingId:w?.id||'',song:project?.name||'',targetId:project?.id||'',
   bpm:w?.originalBpm||project?.bpm||0};
 }
 function prepareMenu(info,w,surfaceName){
  const btn=$('stashPassage'),menu=$('wordMenu'),voice=$('stashWithVoice');
  const entry=info&&w?StashModel.capture(w,info):null;
  const rhymes=!info||!!info.word;
  for(const child of menu.children)if(child!==btn&&child.id!=='stashDivider')child.hidden=!rhymes;
  voice.hidden=true;voice.onclick=null;
  btn.hidden=!entry;$('stashDivider').hidden=!entry||!rhymes;btn.onclick=null;
  if(!entry)return false;
  const op={action:'save',...entry,...source(w)};
  const choices=window.voiceStash?.options(w)||[];
  voice.hidden=!choices.length;
  voice.onclick=()=>{lyricUI.close();window.voiceStash.open(op,choices,change);};
  btn.querySelector('span').textContent=entry.label;
  btn.onclick=()=>{
   lyricUI.close();
   const editor=editorForSurface(surfaceName);
   if(editor.noteId===w.id)editor.focus();
   change(op);
  };
  return true;
 }
 function stashTake(t){
  const id=t.assignedWritingId||t.draftWritingId||t.writingId;
  const w=state.writings.find(item=>item.id===id);
  const text=t.words?.trim()?t.words:w?.text?.trim()?w.text:t.name;
  window.voiceStash.open({action:'save',text,syllables:t.words===text?t.wordSyllables:null,...source(w)},
    [{take:t,projectId:project.id,projectName:project.name}],change);
 }
 function insert(entry){
  const w=note(),editor=editorForSurface(surface());
  if(!w||editor.noteId!==w.id||w.id!==writingId||transport.recording)return;
  const sel=editor.getSelection();
  const end=sel.end-(sel.text.endsWith('\n')?1:0);
  const edit=StashModel.insert(w,WritingDocument.normalizeMeta(w.text,w.lines),entry,end);
  if(edit.text.length>500000){toast('This writing is full. Choose another page.',true);return;}
  applyWritingDraft(edit.text,edit.lines,edit.last,surface(),true);
 }
 function buildRow(entry){
  const row=el('article','stashEntry');row.dataset.entry=entry.id;
  const copy=el('div','stashCopy');
  entry.text.split('\n').forEach((line,i)=>{
   const value=entry.syllables?.[i],estimate=!value&&line.trim()?altSyllables(line):0;
   const count=el('span','stashNumber',String(value||estimate||''));
   count.title=value?'Saved syllable count':'Estimated syllables';
   const part=el('div','stashLine');part.append(count,el('span',null,line));copy.append(part);
  });
  const meta=el('div','stashOrigin');
  if(entry.bpm)meta.append(el('b',null,entry.bpm+' BPM'));
  const from=[entry.title,entry.song].filter(Boolean).join(' · ')||'Quick note';
  const origin=el('span',null,from);origin.title=from;meta.append(origin);copy.append(meta);
  window.voiceStash?.clips(copy,entry,change);
  const items=el('div','stashActions');
  const pin=button('',entry.pinned?'Unpin passage':'Pin passage',()=>change({action:'pin',entryId:entry.id,pinned:!entry.pinned}),'pin');
  pin.setAttribute('aria-pressed',String(entry.pinned));
  const add=button('Insert','Insert below the current line',()=>insert(entry),'plus');
  add.className='stashInsert';add.disabled=!note()||transport.recording;
  if(!note())add.title='Choose a writing first';
  const remove=button('','Remove from Stash',()=>change({action:'remove',entryId:entry.id}),'remove');
  if(transport.recording)remove.disabled=pin.disabled=true;
  items.append(pin,add,remove);row.append(copy,items);return row;
 }
 // Filter the whole collection, but build just the first screenful and
 // a buffer. Searching should stay responsive as the library fills up.
 let loadNext=null;
 list.addEventListener('scroll',()=>{
  if(opened&&loadNext&&list.scrollHeight-list.scrollTop-list.clientHeight<300)loadNext();
 },{passive:true});
 function renderList(){
  if(!opened)return;
  const bpm=beat(),q=search.value;
  if(!bpm)nearby=false;
  near.hidden=!bpm;near.textContent='≈ '+bpm+' BPM';near.setAttribute('aria-pressed',String(nearby));
  near.title='Within 5 BPM of '+bpm+' BPM';
  const signature=JSON.stringify([book?.revision,q,nearby,bpm,note()?.id,transport.recording]);
  if(signature===lastView)return;
  lastView=signature;loadNext=null;
  if(!book){list.replaceChildren(el('div','stashEmpty',transport.recording?'Finish recording to open Stash.':'Loading Stash…'));return;}
  const entries=StashModel.filter(book.entries,q,nearby?bpm:0);
  if(!entries.length){
   list.replaceChildren(el('div','stashEmpty',book.entries.length?'No matching lines.':'Right-click a line or selection and choose Stash.'));
   return;
  }
  let group=null,index=0;
  loadNext=()=>{
   const start=index,fragment=document.createDocumentFragment();
   const end=Math.min(entries.length,start+32);
   for(;index<end;index++){
    const entry=entries[index];
    if(group!==entry.pinned){
     group=entry.pinned;fragment.append(el('div','stashGroup',group?'Pinned':'Recent · all songs'));
    }
    fragment.append(buildRow(entry));
   }
   if(start)list.append(fragment);
   else list.replaceChildren(fragment);
   if(index===entries.length)loadNext=null;
  };
  loadNext();
 }
 function refresh(){
  if(!state)return;
  const canView=state.mode==='write'||studio();
  if(!canView)opened=false;
  if(book&&state.stashRevision&&state.stashRevision!==book.revision)book=null;
  for(const b of toggles){
   const count=b.querySelector('small');
   count.hidden=!state.stashCount;count.textContent=String(state.stashCount||0);
   b.setAttribute('aria-expanded',String(opened));
  }
  drawer.hidden=!opened;$('lineAlts').hidden=opened&&studio();
  if(!opened||transport.recording)window.voiceStash?.stop();
  if(!opened){lastView='';return;}
  if(lastLocation!==state.mode){
   if(studio())$('recordWritingPaper').append(drawer);
   else $('writingCanvas').append(drawer);
   lastLocation=state.mode;
  }
  if(!book)load();
  renderList();
 }
 function toggle(value){
  if(value&&!available())return;
  opened=value;refresh();
  const editor=editorForSurface(surface());
  if(opened){search.focus({preventScroll:true});search.select();}
  else if(note())editor.focus();
  editor.view.requestMeasure();
 }
 function showQuick(yes){
  $('stashForm').hidden=!yes;$('stashQuick').setAttribute('aria-expanded',String(yes));
  if(yes)quick.focus();
 }
 for(const b of toggles)b.onclick=()=>toggle(!opened);
 $('stashClose').onclick=()=>toggle(false);
 $('stashQuick').onclick=()=>showQuick($('stashForm').hidden);
 $('stashForm').onsubmit=async e=>{
  e.preventDefault();const value=quick.value;
  if(!value.trim()){quick.focus();return;}
  const submit=$('stashForm').querySelector('button');if(submit.disabled)return;
  submit.disabled=true;
  if(await change({action:'save',...source(null),text:value})&&quick.value===value){
   quick.value='';showQuick(false);search.focus();
  }
  submit.disabled=false;
 };
 quick.onkeydown=e=>{if(e.key==='Enter'&&(e.ctrlKey||e.metaKey)){e.preventDefault();$('stashForm').requestSubmit();}};
 near.onclick=()=>{nearby=!nearby;renderList();list.scrollTop=0;};
 search.oninput=()=>{renderList();list.scrollTop=0;};
 window.addEventListener('keydown',e=>{
  if(!opened||e.key!=='Escape'||e.defaultPrevented||document.querySelector('dialog[open], [popover]:popover-open')||
    !$('wordMenu').hidden||!$('takeMenu').hidden||!$('syllablePicker').hidden)return;
  e.preventDefault();e.stopImmediatePropagation();
  if(!$('stashForm').hidden){showQuick(false);search.focus();}
  else if(search.value&&document.activeElement===search){search.value='';renderList();}
  else toggle(false);
 },true);
 function acceptPhone(edit){
  if(writingSave||writingDrafts.has(edit.id)||held||transport.recording)return false;
  if(writingId!==edit.id||note()?.id!==edit.id){
   writingHistory.clear(edit.id);return true;
  }
  const editor=editorForSurface(surface());
  if(editor.noteId!==edit.id||editor.getValue()!==edit.original)return false;
  const current=editor.getSelection();
  const offset=lineOffset(edit.original,Math.min(edit.at,edit.original.split('\n').length-1));
  const delta=edit.text.length-edit.original.length;
  const adjust=pos=>pos>=offset&&(edit.filledBlank||edit.at<edit.original.split('\n').length)?Math.max(0,pos+delta):pos;
  applyWritingDraft(edit.text,edit.lines,null,surface());
  editor.setSelection(adjust(current.start),adjust(current.end));
  toast('Inserted from First Draft Pocket · Ctrl+Z to undo.');
  return true;
 }
 return {prepareMenu,refresh,changed,acceptPhone,stashTake};
})();
