'use strict';
const LibraryPanel=(()=>{
 const model=LibraryModel,layouts=model.layouts,host=$('musicLibraryList'),waves=libraryWaveforms(play);
 const {icon,art,setIcon}=LibraryArt;
 const storage='firstdraft-library-v2';
 let prefs={};
 try{prefs=JSON.parse(localStorage.getItem(storage))||{};}catch{}
 const pins=new Set(Array.isArray(prefs.pins)?prefs.pins:[]);
 let custom=(Array.isArray(prefs.crates)?prefs.crates:[]).filter(g=>g?.id&&g.name&&Array.isArray(g.keys));
 let layout=layouts.some(([id])=>id===prefs.layout)?prefs.layout:'desk';
 const options={size:Number(prefs.size)||205,crate:'all',columns:{},target:0,fold:true};
 let source='all',reverse=false,multi=false,selecting=false,anchor=null,focused=null;
 let all=[],list=[],byId=new Map(),positions=new Map(),selected=new Set(),context;
 let shuffle=false,repeat=false,beatOnly=false,playing=false,position=0,active='',awaiting=0;
 let lastState='',wasOpen=false,undoCount=0,menuPoint=null,lastNow='',crateTargets=[];
 const notes=new Map(),lyricsCache=new Map();
 function save(){
  try{localStorage.setItem(storage,JSON.stringify({layout,size:options.size,pins:[...pins],crates:custom}));}
  catch{toast('Could not remember these Library choices on this PC.',true);}
 }
 function pressed(node,yes){node.setAttribute('aria-pressed',String(!!yes));}
 function current(){return byId.get(focused);}
 function player(){return byId.get(active)||current();}
 function selectedItems(){return list.filter(x=>selected.has(x.uid));}
 function targets(){return selected.size?selectedItems():current()?[current()]:[];}
 function readLyrics(x){
  if(!lyricsCache.has(x.uid))lyricsCache.set(x.uid,request('libraryLyrics',{kind:x.kind,id:x.id}).catch(e=>{lyricsCache.delete(x.uid);throw e;}));
  return lyricsCache.get(x.uid);
 }
 function visibleState(){
  const sourceItems=source==='all'?all:all.filter(x=>x.kind===source);
  const filters={source,pinned:$('libraryPins').getAttribute('aria-pressed')==='true',lyrics:$('libraryLyrics').getAttribute('aria-pressed')==='true',pins,
   quality:$('libraryQuality').value,stage:$('libraryStage').value,terms:model.normal($('librarySearch').value).split(/\s+/).filter(Boolean),
   target:Math.min(400,Math.max(0,Number($('libraryBpm').value))),tolerance:Number($('libraryRange').value),fold:$('libraryFold').checked};
  const sort=$('librarySort').value,base=model.sorted(sourceItems.filter(x=>model.matches(x,filters)),sort,reverse);
  const count=Number(filters.quality!=='all')+Number(filters.stage!=='all')+Number(filters.target>0);
  $('libraryFilterButton').querySelector('small').textContent=count||'';
  $('libraryFilterButton').classList.toggle('applied',count>0);
  $('libraryFilterDone').textContent='Show '+base.length+(base.length===1?' track':' tracks');
  for(const b of document.querySelectorAll('[data-library-filter]')){
   const kind=b.dataset.libraryFilter;pressed(b,kind===source);
   b.querySelector('span').textContent=kind==='all'?all.length:all.filter(x=>x.kind===kind).length;
  }
  list=base;
  const groups=[],facets=[],crates=[];
  if(layout==='crates'){
   const builtins=[['all','All tracks','music',()=>true],['pinned','Pinned','pin',x=>pins.has(x.uid)],['blank','No takes yet','waves',x=>x.kind==='project'&&!x.takes],
    ['written','With lyrics','lines',x=>x.notes],['takes','Has takes','mic',x=>x.takes],['in','In song','check',x=>x.included],['ref','Inspo','sleeves',x=>x.kind==='inspo']];
   for(const [id,name,symbol,match] of builtins){
    const items=base.filter(match);crates.push({id,name,icon:symbol,count:items.length});
    if(options.crate===id)list=items;
   }
   custom.forEach(({id,name,keys},i)=>{
    const saved=new Set(keys),items=base.filter(x=>saved.has(x.uid));
    crates.push({id,name,icon:'folder',custom:true,first:!i,count:items.length});
    if(options.crate===id)list=items;
   });
  }else if(layout==='columns'){
   for(const [field,name] of [['artist','Artists'],['album','Albums'],['key','Keys'],['stage','Progress']]){
    const counts=new Map();
    for(const item of list){const k=item[field]||'Unknown';counts.set(k,(counts.get(k)||0)+1);}
    const values=[['',list.length],...Array.from(counts).sort((a,b)=>model.compare(a[0],b[0]))];
    if(!counts.has(options.columns[field]))options.columns[field]='';
    facets.push({field,name,values});
    if(options.columns[field])list=list.filter(x=>(x[field]||'Unknown')===options.columns[field]);
   }
  }else if(layout==='board'||layout==='shelves'){
   groups.push(...(layout==='board'?model.lanes(base):model.shelves(base,null,pins)));list=groups.flatMap(([,items])=>items);
  }else if(layout==='tempo'){
   if(!options.target)options.target=current()?.bpm||all.find(x=>x.current)?.bpm||all.find(x=>x.bpm)?.bpm||90;
   const distance=x=>Math.abs(model.tempo(x.bpm,options.target,options.fold).delta);
   list=base.slice().sort((a,b)=>distance(a)-distance(b));
  }
  $('libraryReset').hidden=!(count||filters.pinned||filters.lyrics||source!=='all'||filters.terms.length||layout==='crates'&&options.crate!=='all'||layout==='columns'&&Object.values(options.columns).some(Boolean));
  positions=new Map(list.map((x,i)=>[x.uid,i]));
  if(!positions.has(focused))focused=(list.find(x=>x.current)||list[0])?.uid??null;
  if(!positions.has(anchor))anchor=null;
  selected=new Set([...selected].filter(k=>positions.has(k)));
  const newCrate=element=>showCrates(element.getBoundingClientRect(),selectedItems());
  context={host,all,base,list,groups,facets,crates,layout,options,sort,reverse,positions,pins,notes,focused,select,open,play,pin,menu,wave:waves.strip,
   reset,step,newCrate,uncrate,dropCrate,sortBy,lyrics:readLyrics,book:x=>{focus(x);chooseLayout('book');},
   size:n=>{options.size=n;save();},crate:id=>{options.crate=id;render();},
   facet:(field,value)=>{options.columns[field]=value;render();},
   match:(x,tempo=x.bpm)=>{focus(x);options.target=tempo;chooseLayout('tempo');},
   target:n=>{if(Number.isFinite(n))options.target=Math.round(Math.min(400,Math.max(1,n))*10)/10;render();},
   fold:yes=>{options.fold=yes;render();}};
 }
 function reset(){
  source='all';$('librarySearch').value='';options.crate='all';options.columns={};
  for(const id of ['libraryPins','libraryLyrics'])pressed($(id),false);
  clearFilters();render();
 }
 function clearFilters(){
  $('libraryBpm').value='';$('libraryRange').value='3';$('libraryFold').checked=true;
  $('libraryQuality').value='all';$('libraryStage').value='all';
 }
 function sortBy(field){
  reverse=$('librarySort').value===field?!reverse:false;$('librarySort').value=field;render();
 }
 function chooseLayout(id){
  layout=id;save();render();
  if(positions.get(focused)>0)ensureVisible();
 }
 function cycle(n){chooseLayout(layouts[(layouts.findIndex(v=>v[0]===layout)+n+layouts.length)%layouts.length][0]);}
 function render(preserve=false){
  if(state?.mode!=='library')return;
  const scroll=preserve?Array.from(host.querySelectorAll('.lbScroll'),n=>[n.scrollTop,n.scrollLeft]):[];
  const i=layouts.findIndex(x=>x[0]===layout);
  text('layoutName',layouts[i][1]);text('layoutCount',String(i+1).padStart(2,'0')+' / 10');
  $('layoutChoose').setAttribute('aria-label','Library layout '+(i+1)+' of 10 · '+layouts[i][1]);
  $('layoutChoose').title=layouts[i][2];
  for(const button of $('libraryLayouts').children)pressed(button,button.dataset.layout===layout);
  pressed($('libraryDirection'),reverse);setIcon($('libraryDirection'),reverse?'descending':'ascending','Reverse sort order');
  visibleState();LibraryViews.render(context);
  host.querySelectorAll('.lbScroll').forEach((n,i)=>{if(scroll[i]){n.scrollTop=scroll[i][0];n.scrollLeft=scroll[i][1];}});
  decorate();refreshMedia();
 }
 function setPlayer(player){
  const next=player?.id?model.key(player):'';
  if(active===next)return false;
  active=next;position=0;playing=false;return true;
 }
 function acceptState(){
  if(state?.mode!=='library')return;
  const library=model.items(state);
  const changed=setPlayer(state.libraryPlayer);
  const signature=JSON.stringify(library);
  if(!wasOpen||signature!==lastState){
   all=library;byId=new Map(all.map(x=>[x.uid,x]));lastState=signature;lyricsCache.clear();
   if(!wasOpen)focused=all.find(x=>x.current)?.uid||focused;
   if(!byId.has(active))active='';
   render(wasOpen);wasOpen=true;if(positions.get(focused)>0)ensureVisible();
  }else if(changed){decorate();refreshMedia();}
 }
 function leave(){
  if(!wasOpen)return;
  wasOpen=false;active='';playing=false;position=0;lastNow='';lastState='';undoCount=0;
  selected.clear();multi=false;anchor=null;focused=null;context=null;all=[];list=[];positions.clear();byId.clear();
  waves.clear();host.replaceChildren();$('librarySeek').replaceChildren();lyricsCache.clear();notes.clear();
  document.querySelectorAll('.libPop:popover-open').forEach(p=>p.hidePopover());
 }
 function decorate(){
  host.classList.toggle('multi',multi);
  for(const row of host.querySelectorAll('.libTrack')){
   const key=row.dataset.key,chosen=selected.has(key);
   row.classList.toggle('focused',key===focused);row.setAttribute('aria-selected',String(chosen));
   row.querySelector('.lbCheck').checked=chosen;
  }
  if(positions.has(focused))host.setAttribute('aria-activedescendant','libitem-'+positions.get(focused));else host.removeAttribute('aria-activedescendant');
  selecting=multi||selected.size>1;
  $('librarySelection').hidden=!selecting;pressed($('libraryMulti'),selecting);
  $('libraryMulti').disabled=!list.length&&!selecting;
  text('libSelectedCount',selected.size+' selected');text('selectTracks',list.length&&list.length===selected.size?'Clear all':'Select all');
  $('selectTracks').disabled=!list.length;
  for(const id of ['deleteTracks','libraryMetadata','libraryExportMetadata','libraryAddCrate'])$(id).disabled=!selected.size;
  $('libraryManage').disabled=!current()&&!undoCount;
 }
 function ensureVisible(){
  if(layout==='flow'||!focused)return;
  host.querySelector('.libTrack.focused')?.scrollIntoView({block:'nearest',inline:'nearest'});
 }
 function focus(x){
  if(!x)return;
  focused=x.uid;context.focused=focused;
 }
 function select(x,event={}){
  const id=x.uid,previous=focused;
  if(event.shiftKey&&positions.has(anchor)){
   const start=positions.get(anchor),end=positions.get(id);
   for(let i=Math.min(start,end);i<=Math.max(start,end);i++)selected.add(list[i].uid);
   multi=true;
  }else if(event.ctrlKey||event.metaKey||multi){
   if(selected.has(id))selected.delete(id);else selected.add(id);
   anchor=id;multi=true;
  }else{selected=new Set([id]);anchor=id;}
  focus(x);
  if(previous!==id)LibraryViews.focus(context);
  decorate();refreshMedia();
  if(!event.preserveFocus)host.focus({preventScroll:true});
 }
 function step(delta){
  if(!list.length)return;
  const i=positions.get(focused)??0;
  select(list[(i+delta+list.length)%list.length]);ensureVisible();
 }
 async function open(item){
  if(!item)return;
  try{
   if(item.kind==='project'){
    const libraryWritingId=layout==='book'?notes.get(item.uid):undefined;
    await request('selectProject',{id:item.id,libraryWritingId});await switchMode('record');
   }
   else{selectedInspoId=item.id;await switchMode('inspo');}
  }catch(e){toast(e.message,true);}
 }
 function pin(item){
  if(pins.has(item.uid))pins.delete(item.uid);else pins.add(item.uid);
  save();render(true);
 }

 // Transport is shared across layouts. Its timer updates the playhead and
 // time only, never rebuilds a track list or repaints the waveform strips.
 let activeWaves=[],lastPlayback='';
 function updateDock(){
  const x=player(),nowKey=x?[x.uid,x.title,x.artist,x.coverUrl,x.key,x.bpm,x.duration].join('|'):'empty';
  if(nowKey!==lastNow){
   lastNow=nowKey;
   $('libraryNowArt').replaceChildren(...(x?[art(x)]:[]));
   $('librarySeek').replaceChildren(...(x?[waves.strip(x)]:[]));
   text('libraryNowTitle',x?.title||'No track selected');
   $('libraryNowTitle').title=x?.title||'';
   text('libraryNowMeta',x?[x.artist,x.bpm?x.bpm.toFixed(1)+' BPM':x.source,x.key].filter(Boolean).join(' · '):'');
   text('libraryDuration',fmt(x?.duration));
  }
  text('libraryJump',x?.kind==='inspo'?'Open Inspo':'Open Studio');
  $('libraryJump').title=x?'Open '+x.title:'Select a track';
  $('libraryBeatOnly').disabled=x?.kind!=='project';
  pressed($('libraryBeatOnly'),beatOnly&&x?.kind==='project');
  pressed($('libraryRepeat'),repeat);pressed($('libraryShuffle'),shuffle);
  $('libraryJump').disabled=$('libraryPlayPause').disabled=!x;
  $('libraryPrevious').disabled=$('libraryNext').disabled=!list.length;
  $('libraryStop').disabled=!active;
 }
 function updatePlayButtons(){
  const key=playing?active:'';
  setIcon($('libraryPlayPause'),key?'pause':'play',key?'Pause':active?'Resume':'Play');
  for(const row of host.querySelectorAll('.libTrack'))row.classList.toggle('listening',!!active&&row.dataset.key===active);
  for(const button of host.querySelectorAll('[data-play]')){
   const id=button.dataset.play,isPlaying=key===id;
   setIcon(button,isPlaying?'pause':'play',(isPlaying?'Pause ':'Play ')+byId.get(id).title);
  }
  for(const button of host.querySelectorAll('[data-pin]')){
   const id=button.dataset.pin;
   button.title=(pins.has(id)?'Unpin ':'Pin ')+byId.get(id).title;
   button.setAttribute('aria-label',button.title);
  }
  activeWaves=[];
  for(const wave of $('libraryWorkspace').querySelectorAll('[data-wave]')){
   const live=wave.dataset.wave===active;
   wave.classList.toggle('playing',live);
   if(live)activeWaves.push(wave);
   else wave.style.removeProperty('--elapsed');
  }
  lastPlayback=active+'|'+playing;
 }
 function refreshMedia(){
  updateDock();updatePlayButtons();waves.sync();syncTime();
 }
 function syncTime(){
  if(lastPlayback!==active+'|'+playing)updatePlayButtons();
  text('libraryNowTime',fmt(active?position:0));
  const distance=Math.min(100,position/Math.max(.001,player()?.duration||0)*100);
  for(const wave of activeWaves)wave.style.setProperty('--elapsed',distance+'%');
 }
 async function play(x,at){
  if(!x||state?.mode!=='library')return;
  const same=active===x.uid,toggling=same&&!Number.isFinite(at);
  if(!multi&&positions.has(x.uid)&&x.uid!==focused){select(x,{preserveFocus:true});ensureVisible();}
  awaiting++;
  try{
   const args={kind:x.kind,id:x.id,beatOnly};
   if(Number.isFinite(at))args.position=at;
   await request('libraryPlay',args);
   if(!toggling&&state?.mode==='library')position=at??0;
  }catch(e){toast(e.message,true);}
  finally{awaiting--;}
 }
 function adjacent(direction){
  if(!list.length)return null;
  let i=active&&!positions.has(active)?(direction<0?0:-1):positions.get(active)??positions.get(focused)??0;
  if(shuffle&&list.length>1)i+=1+Math.floor(Math.random()*(list.length-1));
  else i+=direction;
  return list[(i+list.length)%list.length];
 }
 function transportUpdate(m){
  if(state?.mode!=='library'||!wasOpen||m.playKind!=='library')return;
  const ended=playing&&!m.playing&&active&&!Number.isFinite(m.pausedAt)&&!awaiting&&m.position>=(player()?.duration??Infinity)-.08;
  playing=!!(active&&m.playing);position=m.pausedAt??m.position??0;
  syncTime();
  if(ended)play(repeat?player():adjacent(1),0);
 }
 if(window.chrome?.webview)window.chrome.webview.addEventListener('message',({data})=>{
  if(data.type==='libraryPlayer'&&state?.mode==='library'){
   state.libraryPlayer=data.player;
   if(setPlayer(data.player))refreshMedia();
  }
  if(data.type==='transport')transportUpdate(data);
  if(data.type==='state'&&data.mode!=='library')leave();
 });
 $('libraryPlayPause').onclick=()=>play(player());
 $('libraryPrevious').onclick=()=>play(adjacent(-1),0);
 $('libraryNext').onclick=()=>play(adjacent(1),0);
 $('libraryStop').onclick=async()=>{awaiting++;try{await send('libraryStop');}finally{awaiting--;}};
 $('libraryJump').onclick=()=>open(player());
 $('libraryShuffle').onclick=()=>{shuffle=!shuffle;updateDock();};
 $('libraryRepeat').onclick=()=>{repeat=!repeat;updateDock();};
 $('libraryBeatOnly').onclick=async()=>{
  beatOnly=!beatOnly;updateDock();
  const x=player();
  if(x&&x.kind==='project'&&active){
   const requested=beatOnly;
   try{await request('libraryPreviewMix',{id:x.id,beatOnly});}
   catch(error){
    if(beatOnly===requested&&active===x.uid){beatOnly=!requested;updateDock();}
    toast(error.message,true);
   }
  }
 };

 function showMenu(panel,rect){
  if(!panel.matches(':popover-open'))panel.showPopover();
  positionMenu(panel,rect);
 }
 function positionMenu(panel,rect){
  const x=Math.min(innerWidth-panel.offsetWidth-12,Math.max(12,rect.right-panel.offsetWidth));
  const below=rect.bottom+6,above=rect.top-panel.offsetHeight-6;
  const y=below+panel.offsetHeight<innerHeight-12?below:above>=12?above:Math.max(12,innerHeight-panel.offsetHeight-12);
  panel.style.left=x+'px';panel.style.top=y+'px';
 }
 function hideMenus(){for(const p of document.querySelectorAll('.libPop:popover-open'))p.hidePopover();}
 function menu(x,e){
  if(!selected.has(x.uid)||!multi){selected=new Set([x.uid]);anchor=x.uid;}
  const changed=focused!==x.uid;focus(x);
  if(changed){LibraryViews.focus(context);refreshMedia();}
  decorate();
  const rect=e.type==='contextmenu'?{right:e.clientX+210,top:e.clientY,bottom:e.clientY}:e.currentTarget.getBoundingClientRect();
  menuPoint=rect;showMenu($('libraryActions'),rect);
 }
 function prepareMenu(){
  const item=current(),count=targets().length;
  text('libraryActionTitle',count>1?count+' tracks selected':item?.title||'Track actions');
  text('libraryPinLabel',item&&pins.has(item.uid)?'Unpin track':'Pin track');
  for(const b of $('libraryActions').querySelectorAll('[data-lib-action]')){
   const name=b.dataset.libAction;
   b.disabled=name==='undo'?!undoCount||!state.undo:!count;
   b.hidden=['open','match','pin'].includes(name)&&(!item||count>1)||name==='match'&&!item?.bpm||name==='undo'&&(!undoCount||!state.undo);
  }
 }
 function showCrates(rect,items=targets()){
  crateTargets=items.map(x=>x.uid);
  const choices=$('libraryCrateChoices');choices.replaceChildren();
  choices.hidden=!crateTargets.length;
  $('libraryCrates').querySelector('strong').textContent=crateTargets.length?'Add to crate':'New crate';
  for(const group of custom){
   const b=el('button');b.append(icon('folder'),el('span',null,group.name));
   b.onclick=()=>addTo(group);b.disabled=!crateTargets.length||crateTargets.every(k=>group.keys.includes(k));choices.append(b);
  }
  $('libraryCrateName').value='';hideMenus();showMenu($('libraryCrates'),rect);
  $('libraryCrateName').focus();
 }
 function addTo(group){
  group.keys=[...new Set([...group.keys,...crateTargets])];save();hideMenus();
  toast('Saved to '+group.name);
  if(layout==='crates'){options.crate=group.id;render();}
 }
 function uncrate(){
  const group=custom.find(x=>x.id===options.crate);
  if(!group||!targets().length)return;
  const removed=new Set(targets().map(x=>x.uid));group.keys=group.keys.filter(k=>!removed.has(k));save();render();
 }
 function dropCrate(){
  const group=custom.find(x=>x.id===options.crate);
  if(!group||!confirm('Delete the crate “'+group.name+'”? Its tracks will stay in the library.'))return;
  custom=custom.filter(x=>x!==group);options.crate='all';save();render();
 }
 $('libraryNewCrate').onsubmit=e=>{
  e.preventDefault();const name=$('libraryCrateName').value.trim();if(!name)return;
  let group=custom.find(x=>model.normal(x.name)===model.normal(name));
  if(!group){group={id:'crate-'+crypto.randomUUID(),name,keys:[]};custom.push(group);}
  addTo(group);
 };
 $('libraryAddCrate').onclick=e=>showCrates(e.currentTarget.getBoundingClientRect());
 function done(){multi=false;selected.clear();anchor=null;decorate();}
 async function remove(items){
  if(!items.length)return;
  const tracks=items.map(({kind,id})=>({kind,id}));
  const what=items.length===1?'“'+items[0].title+'”':items.length+' selected tracks';
  if(!confirm('Remove '+what+' from the library, including project takes or Inspo notes? Audio files stay on disk. Ctrl+Z undoes the removal.'))return;
  $('deleteTracks').disabled=true;
  try{await request('libraryDelete',{tracks});undoCount++;done();toast('Tracks removed. Ctrl+Z to undo.');}
  catch(error){toast(error.message,true);}
  finally{decorate();}
 }
 async function undo(){
  if(undoCount&&state.undo){
   try{await request('undo');undoCount--;decorate();}catch(e){toast(e.message,true);}
  }
 }
 $('libraryManage').onpointerdown=()=>{menuPoint=null;};
 $('libraryActions').addEventListener('beforetoggle',e=>{if(e.newState==='open')prepareMenu();});
 for(const b of $('libraryActions').querySelectorAll('[data-lib-action]'))b.onclick=()=>{
  const action=b.dataset.libAction,item=current(),items=targets(),rect=$('libraryManage').getBoundingClientRect();hideMenus();
  if(action==='undo'){undo();return;}
  if(!items.length)return;
  if(action==='open')open(item);
  if(action==='pin')pin(item);
  if(action==='match')context.match(item);
  if(action==='crate')showCrates(rect);
  if(action==='delete')remove(items);
  if(action==='edit'||action==='export'){
   selected=new Set(items.map(x=>x.uid));decorate();
   if(action==='edit')openMetadataStudio();else exportMetadata();
  }
 };
 $('libraryMulti').onclick=()=>{if(selecting)done();else{multi=true;decorate();}};
 $('libraryDone').onclick=done;
 $('selectTracks').onclick=()=>{
  selected=new Set(selected.size===list.length?[]:list.map(x=>x.uid));decorate();
 };
 $('deleteTracks').onclick=()=>remove(selectedItems());

 for(const node of document.querySelectorAll('[data-li]')){
  if(node.tagName==='BUTTON')setIcon(node,node.dataset.li,node.title);
  else node.append(icon(node.dataset.li));
 }
 for(const [i,[id,name,details]] of layouts.entries()){
  const b=el('button'),title=el('span');
  title.append(el('strong',null,name),el('small',null,details));
  b.append(icon(id),title,el('small',null,String(i+1).padStart(2,'0')));
  b.dataset.layout=id;b.title=details;
  b.onclick=()=>{hideMenus();chooseLayout(id);$('layoutChoose').focus();};
  $('libraryLayouts').append(b);
 }
 for(const [panel,trigger] of [['libraryLayouts','layoutChoose'],['libraryFilters','libraryFilterButton'],['libraryActions','libraryManage']]){
  $(panel).addEventListener('toggle',e=>{
   if(e.newState!=='open')return;
   const rect=panel==='libraryActions'&&menuPoint||$(trigger).getBoundingClientRect();
   positionMenu($(panel),rect);menuPoint=null;
  });
 }
 window.addEventListener('resize',()=>{if(wasOpen)hideMenus();});
 $('layoutPrev').onclick=()=>cycle(-1);
 $('layoutNext').onclick=()=>cycle(1);
 $('libraryImport').onclick=()=>send('import');
 $('libraryReset').onclick=reset;
 $('libraryResetFilters').onclick=()=>{clearFilters();render();};
 for(const b of document.querySelectorAll('[data-library-filter]'))b.onclick=()=>{source=b.dataset.libraryFilter;render();};
 for(const id of ['libraryPins','libraryLyrics'])$(id).onclick=()=>{
  pressed($(id),$(id).getAttribute('aria-pressed')!=='true');render();
 };
 for(const id of ['libraryStage','libraryQuality','libraryFold','libraryRange'])$(id).onchange=()=>render();
 $('libraryBpm').oninput=()=>render();
 $('librarySearch').oninput=()=>render();
 $('librarySearch').onkeydown=e=>{
  if((e.key==='ArrowDown'||e.key==='Enter')&&!e.isComposing&&list.length){
   e.preventDefault();select(list[0]);ensureVisible();
  }
 };
 $('librarySort').onchange=()=>{reverse=false;render();};
 $('libraryDirection').onclick=()=>sortBy($('librarySort').value);
 document.addEventListener('keydown',e=>{
  if(state?.mode!=='library'||e.defaultPrevented||e.altKey||e.isComposing||document.querySelector('dialog[open],[popover]:popover-open'))return;
  const command=e.ctrlKey||e.metaKey,key=e.key.toLowerCase();
  if(e.target.closest('input,textarea,select,[contenteditable=true]'))return;
  if(key==='/'||key==='f3'||(key==='j'&&!command)||(command&&key==='f')){e.preventDefault();$('librarySearch').focus();$('librarySearch').select();return;}
  if(e.target.closest('.libLayout')&&['arrowleft','arrowright'].includes(key)){
   e.preventDefault();cycle(key==='arrowleft'?-1:1);return;
  }
  if(command&&key==='z'&&!e.shiftKey&&undoCount){e.preventDefault();undo();return;}
  if(command&&key==='a'&&!window.getSelection()?.toString()&&list.length){
   e.preventDefault();multi=true;selected=new Set(list.map(x=>x.uid));decorate();return;
  }
  if(key==='escape'){if(selecting)done();else if(active)$('libraryStop').click();return;}
  if(key==='delete'&&!e.repeat&&selected.size){e.preventDefault();remove(selectedItems());return;}
  if(command||e.target.closest('button,a'))return;
  if(key==='home'||key==='end'){e.preventDefault();if(list.length){select(list[key==='home'?0:list.length-1]);ensureVisible();}return;}
  if(key===' '){e.preventDefault();if(!e.repeat)play(current()||player());return;}
  if(key==='enter'&&!e.repeat){e.preventDefault();open(current());return;}
  if(['arrowup','arrowdown','arrowleft','arrowright'].includes(key)){
   e.preventDefault();step(['arrowup','arrowleft'].includes(key)?-1:1);
  }
 });
 return {acceptState,selected:selectedItems};
})();
function renderMusicLibrary(){LibraryPanel.acceptState();}

const metadataFields=[['title','Title'],['artist','Artist'],['featuredArtists','Featured artists'],['album','Album'],['albumArtist','Album artist'],['year','Year','number'],['genre','Genre'],['composer','Composer'],['producer','Producer'],['track','Track','number'],['trackTotal','Track total','number'],['disc','Disc','number'],['discTotal','Disc total','number'],['isrc','ISRC'],['comment','Comment'],['tags','Tags']];
const libraryKey=LibraryModel.key;
function libraryMusicIcon(){return LibraryArt.icon('music');}
function selectedLibraryItems(){return LibraryPanel.selected();}
function installMetadataStudio(){
 const edit=$('libraryMetadata'),exp=$('libraryExportMetadata'),undo=$('libraryMetadataUndo');
 const dialog=el('dialog','metadataStudio');dialog.id='metadataStudio';dialog.innerHTML='<div class="metadataHead"><div><span class="caps">LIBRARY · TAG EDITOR</span><h2 id="metadataTitle">Metadata Studio</h2><p id="metadataSubtitle"></p></div><button data-metadata-close aria-label="Close">×</button></div><div class="metadataBody"><aside><div id="metadataCover" class="metadataCover"></div><div class="metadataCoverActions"><button id="metadataFindCover">Find cover</button><button id="metadataChooseCover">Choose image</button></div><p id="metadataFormatNote" class="small muted"></p><div class="metadataActions"><span class="caps">BATCH ACTIONS</span><button data-meta-action="trim">Trim whitespace</button><button data-meta-action="case">Normalize capitalization</button><button data-meta-action="featured">Extract feat. from title</button><button data-meta-action="albumArtist">Artist → Album artist</button><button data-meta-action="common">Use first album info</button><button data-meta-action="number">Auto-number tracks</button></div></aside><section><div id="metadataForm" class="metadataForm"></div><div class="metadataLookup"><div><strong>Online suggestions</strong><small>MusicBrainz + Deezer. Nothing changes until you review and apply.</small></div><button id="metadataFind">Find metadata</button></div><div id="metadataResults" class="metadataResults"></div><div id="metadataReview" class="metadataReview" hidden></div></section></div><div class="dialogActions metadataFooter"><button data-metadata-close>Cancel</button><label><input id="metadataEmbed" type="checkbox" checked> Embed tags in supported managed audio copies</label><span class="spacer"></span><button id="metadataReviewButton" class="primary">Review changes</button><button id="metadataApply" class="primary" hidden>Apply changes</button></div>';document.body.append(dialog);
 dialog.querySelectorAll('[data-metadata-close]').forEach(x=>x.onclick=()=>dialog.close());edit.onclick=openMetadataStudio;exp.onclick=exportMetadata;undo.onclick=()=>{$('libraryActions').hidePopover();undoMetadata();};$('metadataFind').onclick=findMetadata;$('metadataFindCover').onclick=findMetadataCover;$('metadataChooseCover').onclick=chooseMetadataCover;$('metadataReviewButton').onclick=reviewMetadataChanges;$('metadataApply').onclick=applyMetadataChanges;dialog.querySelectorAll('[data-meta-action]').forEach(x=>x.onclick=()=>metadataAction(x.dataset.metaAction));
}
let metadataEditorItems=[],metadataDirty=new Set(),metadataCoverData='',metadataChosenSource='',metadataOverrides=new Map();
function metadataValue(item,name){const value=item.metadata?.[name];return name==='tags'?(value??[]).join(', '):value??'';}
function commonMetadataValue(name){const values=metadataEditorItems.map(x=>String(metadataValue(x,name)));return values.every(x=>x===values[0])?values[0]:'';}
function setMetadataCover(url){const host=$('metadataCover');host.replaceChildren();if(url){const img=document.createElement('img');img.src=url;img.alt='Proposed album cover';host.append(img);}else host.append(libraryMusicIcon());}
async function openMetadataStudio(){metadataEditorItems=selectedLibraryItems();if(!metadataEditorItems.length)return;metadataDirty=new Set();metadataOverrides=new Map();metadataCoverData='';metadataChosenSource='';$('metadataReview').hidden=true;$('metadataApply').hidden=true;$('metadataReviewButton').hidden=false;$('metadataResults').replaceChildren();$('metadataTitle').textContent=metadataEditorItems.length===1?metadataEditorItems[0].title:'Edit '+metadataEditorItems.length+' tracks';$('metadataSubtitle').textContent=metadataEditorItems.length===1?metadataEditorItems[0].artist+' · '+metadataEditorItems[0].album:'Blank mixed fields are kept unchanged.';$('metadataStudio').showModal();
 try{const details=await Promise.all(metadataEditorItems.map(x=>request('libraryMetadataDetail',{kind:x.kind,id:x.id})));details.forEach((m,i)=>metadataEditorItems[i]={...metadataEditorItems[i],metadata:m});renderMetadataForm();}catch(e){toast(e.message,true);$('metadataStudio').close();}}
function renderMetadataForm(){const form=$('metadataForm');form.replaceChildren();for(const [name,label,type='text'] of metadataFields){const field=el('label','metadataField'),caption=el('span',null,label),input=name==='comment'?document.createElement('textarea'):document.createElement('input');input.dataset.metaField=name;if(input.tagName==='INPUT')input.type=type;const value=commonMetadataValue(name);input.value=value;if(!value&&metadataEditorItems.length>1)input.placeholder='Mixed — keep existing';input.oninput=()=>{metadataDirty.add(name);metadataOverrides.clear();hideMetadataReview();};field.append(caption,input);form.append(field);}setMetadataCover(metadataEditorItems[0]?.metadata?.coverUrl||metadataEditorItems[0]?.coverUrl||'');const unsafe=metadataEditorItems.filter(x=>!x.metadata?.embeddedWritable);$('metadataFormatNote').textContent=unsafe.length?unsafe.length+' selected file'+(unsafe.length===1?' is':'s are')+' app-only for safe tagging (such as M4A/AAC). Originals outside the app are never changed.':'Tags can be embedded safely; originals outside the app are never changed.';$('metadataFind').disabled=metadataEditorItems.length!==1;$('metadataFindCover').disabled=metadataEditorItems.length!==1;}
function hideMetadataReview(){$('metadataReview').hidden=true;$('metadataApply').hidden=true;$('metadataReviewButton').hidden=false;}
function setMetadataField(name,value){const input=document.querySelector('[data-meta-field="'+name+'"]');if(!input)return;input.value=value??'';metadataDirty.add(name);hideMetadataReview();}
function progressCard(textValue){const box=el('div','metadataProgress');box.innerHTML='<strong></strong><div><i></i></div><small>Checking both catalogues…</small>';box.querySelector('strong').textContent=textValue;return box;}
async function findMetadata(){const host=$('metadataResults');host.replaceChildren(progressCard('Finding metadata matches…'));try{const results=await request('libraryMetadataSearch',{artist:document.querySelector('[data-meta-field="artist"]').value,title:document.querySelector('[data-meta-field="title"]').value,album:document.querySelector('[data-meta-field="album"]').value});host.replaceChildren();if(!results.length){host.append(el('p','muted','No close matches. Try shortening the title or correcting the artist.'));return;}for(const result of results){const card=el('button','metadataCandidate'),identity=el('span');identity.append(el('strong',null,result.title),el('small',null,result.artist+' · '+(result.album||'Unknown album')),el('small',null,result.source+' · '+result.confidence+'% match'));card.append(identity);if(result.coverData){const img=document.createElement('img');img.src=result.coverData;img.alt='';card.prepend(img);}card.onclick=()=>useMetadataCandidate(result);host.append(card);}}catch(e){host.replaceChildren(el('p','muted',e.message));}}
function useMetadataCandidate(result){for(const [name] of metadataFields){if(result[name]!==undefined&&result[name]!==null&&result[name]!=='')setMetadataField(name,result[name]);}metadataChosenSource=result.source;if(result.coverData){metadataCoverData=result.coverData;setMetadataCover(result.coverData);}toast('Suggestion loaded. Review each field before applying.');}
async function findMetadataCover(){const host=$('metadataResults');host.replaceChildren(progressCard('Finding album covers…'));try{const results=await request('libraryCoverSearch',{artist:document.querySelector('[data-meta-field="artist"]').value,title:document.querySelector('[data-meta-field="title"]').value,album:document.querySelector('[data-meta-field="album"]').value});host.replaceChildren();if(!results.length){host.append(el('p','muted','No covers found. You can still choose your own image.'));return;}for(const result of results){const card=el('button','metadataCoverCandidate'),img=document.createElement('img');img.src=result.coverData;img.alt='';card.append(img,el('small',null,result.title+' · '+result.source));card.onclick=()=>{metadataCoverData=result.coverData;setMetadataCover(result.coverData);hideMetadataReview();};host.append(card);}}catch(e){host.replaceChildren(el('p','muted',e.message));}}
async function chooseMetadataCover(){try{const data=await request('libraryCoverChoose');if(data){metadataCoverData=data;setMetadataCover(data);hideMetadataReview();}}catch(e){toast(e.message,true);}}
function titleCase(value){return String(value).toLowerCase().replace(/(^|[\s\-([{])([a-z])/g,(_,a,b)=>a+b.toUpperCase()).replace(/\b(And|Or|The|A|An|Of|In|On|To|For|Feat)\b/g,x=>x.toLowerCase());}
async function metadataAction(action){metadataOverrides=new Map();const first=metadataEditorItems[0];if(action==='common'&&first.coverUrl&&!metadataCoverData){try{const blob=await(await fetch(first.coverUrl)).blob(),bytes=new Uint8Array(await blob.arrayBuffer());let binary='';for(const byte of bytes)binary+=String.fromCharCode(byte);metadataCoverData='data:'+blob.type+';base64,'+btoa(binary);}catch{}}for(let index=0;index<metadataEditorItems.length;index++){const item=metadataEditorItems[index],fields={};if(action==='trim')for(const [name] of metadataFields)if(typeof metadataValue(item,name)==='string')fields[name]=metadataValue(item,name).trim().replace(/\s{2,}/g,' ');if(action==='case')for(const name of ['title','artist','album','albumArtist'])if(metadataValue(item,name))fields[name]=titleCase(metadataValue(item,name));if(action==='featured'){const match=String(metadataValue(item,'title')).match(/^(.*?)\s*[\[(]\s*feat\.?\s+([^\])]+)[\])]/i);if(match){fields.title=match[1].trim();fields.featuredArtists=match[2].trim();}}if(action==='albumArtist')fields.albumArtist=metadataValue(item,'artist');if(action==='common')for(const name of ['album','albumArtist','year','genre'])if(metadataValue(first,name)!=='')fields[name]=metadataValue(first,name);if(action==='number')fields.track=index+1;metadataOverrides.set(libraryKey(item),fields);}reviewMetadataChanges();}
function fieldPatch(){const fields={};for(const name of metadataDirty){let value=document.querySelector('[data-meta-field="'+name+'"]')?.value??'';if(['year','track','trackTotal','disc','discTotal'].includes(name))value=value?Number(value):null;if(name==='tags')value=value.split(',').map(x=>x.trim()).filter(Boolean);fields[name]=value;}if(metadataDirty.size)fields.source=metadataChosenSource||'Manual edit';return fields;}
function plannedMetadataUpdates(){const shared=fieldPatch();return metadataEditorItems.map(item=>({kind:item.kind,id:item.id,fields:{...shared,...(metadataOverrides.get(libraryKey(item))??{})},coverData:metadataCoverData}));}
function reviewMetadataChanges(){const updates=plannedMetadataUpdates(),hasFields=updates.some(x=>Object.keys(x.fields).length),hasCover=!!metadataCoverData;if(!hasFields&&!hasCover){toast('Change a field, choose a suggestion, or pick a cover first.');return;}const review=$('metadataReview');review.replaceChildren(el('strong',null,'Review before applying'));for(const update of updates){const item=metadataEditorItems.find(x=>x.kind===update.kind&&x.id===update.id),changes=[];for(const [name,value] of Object.entries(update.fields)){if(name==='source')continue;const old=metadataValue(item,name),next=Array.isArray(value)?value.join(', '):value??'';if(String(old)!==String(next))changes.push((metadataFields.find(x=>x[0]===name)?.[1]??name)+': “'+old+'” → “'+next+'”');}if(hasCover)changes.push('Cover: '+(item.coverUrl?'replace existing':'add cover'));if(changes.length){const block=el('div','metadataDiff');block.append(el('b',null,item.artist+' — '+item.title),...changes.map(x=>el('span',null,x)));review.append(block);}}review.hidden=false;$('metadataReviewButton').hidden=true;$('metadataApply').hidden=false;}
async function applyMetadataChanges(){const button=$('metadataApply');button.disabled=true;try{const result=await request('libraryMetadataApply',{updates:plannedMetadataUpdates(),embed:$('metadataEmbed').checked});$('metadataStudio').close();toast(result.changed+' track'+(result.changed===1?'':'s')+' updated'+(result.warnings?.length?' · '+result.warnings[0]:''));}catch(e){toast(e.message,true);}finally{button.disabled=false;}}
async function undoMetadata(){try{const result=await request('libraryMetadataUndo');toast('Undid metadata changes for '+result.changed+' track'+(result.changed===1?'':'s')+'.');}catch(e){toast(e.message,true);}}
async function exportMetadata(){const items=selectedLibraryItems().map(x=>({kind:x.kind,id:x.id}));try{const result=await request('libraryMetadataExport',{items});if(result.exported)toast('Exported '+result.exported+' tagged cop'+(result.exported===1?'y':'ies')+'.');}catch(e){toast(e.message,true);}}
installMetadataStudio();
