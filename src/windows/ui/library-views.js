'use strict';
// Each layout has a different browsing model. They all delegate selection,
// playback, track operations and Studio navigation to the same controller.
const LibraryViews=(()=>{
 const {icon,art}=LibraryArt;
 function add(parent,...children){parent.append(...children.filter(Boolean));return parent;}
 function box(cls,...children){return add(el('div',cls),...children);}
 const span=(value,cls)=>el('span',cls,value);
 const label=value=>span(value,'lbLabel');
 function button(title,fn,cls='',symbol,caption){
  const b=el('button',cls);b.type='button';b.title=title;b.setAttribute('aria-label',title);
  if(symbol)b.append(icon(symbol));
  if(caption)b.append(span(caption));
  b.onclick=e=>{e.stopPropagation();fn(e);};b.ondblclick=e=>e.stopPropagation();
  return b;
 }
 const bpm=x=>x.bpm?x.bpm.toFixed(1):'';
 function tempoTag(x){
  if(!x.bpm)return span(x.source,'lbRef');
  const tag=span(bpm(x)+' BPM','lbBpm');
  if(x.estimated)tag.title='Estimated tempo · Check the beat grid in Studio';
  return tag;
 }
 const takes=x=>x.kind==='inspo'?x.source:x.takes===1?'1 take':x.takes+' takes';
 function details(x){return [x.artist,x.key,x.bpm?bpm(x)+' BPM':'',takes(x)].filter(Boolean).join(' · ');}
 function title(x,subtitle=x.artist){
  const head=el('strong',null,x.title);head.title=x.title;
  const sub=el('small',null,subtitle);sub.title=subtitle;
  return box('lbTitle',head,sub);
 }
 function play(c,x,cls=''){
  const b=button('Play '+x.title,()=>c.play(x),'lbPlay '+cls,'play');b.dataset.play=x.uid;return b;
 }
 function pin(c,x){
  const b=button('Pin '+x.title,()=>c.pin(x),'lbPin','pin');b.dataset.pin=x.uid;
  b.setAttribute('aria-pressed',String(c.pins.has(x.uid)));return b;
 }
 function open(c,x,compact=false){
  const text=x.kind==='project'?'Open Studio':'Open Inspo';
  return button(text+' · '+x.title,()=>c.open(x),compact?'lbOpen':'lbOpen libPrimary','open',compact?null:text);
 }
 function row(c,x,cls,...children){
  const item=el('div','libTrack '+cls);item.dataset.key=x.uid;
  item.id='libitem-'+c.positions.get(x.uid);
  item.setAttribute('role','option');item.setAttribute('aria-label',x.title+' · '+details(x));
  const check=el('input','lbCheck');check.type='checkbox';check.tabIndex=-1;
  check.setAttribute('aria-label','Select '+x.title);
  check.onclick=e=>{e.stopPropagation();c.select(x,{ctrlKey:true,shiftKey:e.shiftKey});};
  item.onclick=e=>{if(!e.target.closest('button,input,select'))c.select(x,e);};
  item.ondblclick=e=>{if(!e.target.closest('button,input,select'))c.open(x);};
  item.oncontextmenu=e=>{e.preventDefault();c.menu(x,e);};
  return add(item,...children,check);
 }
 function stat(n,name){return box('lbStat',el('b',null,n),label(name));}
 function snippet(x){
  return (x.excerpt||'').split(/\r?\n/).map(s=>s.trim()).filter(s=>s&&!s.startsWith('#')).slice(0,4).join('\n');
 }
 function heading(main,value){return box('lbHeading',el('h2',null,main),value!=null?span(value,'lbCount'):null);}
 function plain(c,x){
  return row(c,x,'lbPlain',art(x),title(x),tempoTag(x),span(takes(x),'lbTakes'),el('time',null,fmt(x.duration)),pin(c,x),play(c,x),open(c,x,true));
 }
 function empty(c){
  return box('lbEmpty',icon('music'),el('h2',null,c.all.length?'No tracks match':'Your library is empty'),
   c.all.length?button('Reset filters',c.reset,'libOutline',null,'Reset filters'):button('Add a beat',()=>$('libraryImport').click(),'libPrimary','add','Add beat'));
 }

 // 1. A fast audition list with a writing and session inspector.
 function desk(c){
  const list=box('lbDeskList lbScroll',heading('Tracks',c.list.length));
  c.list.forEach(x=>list.append(row(c,x,'lbDeskRow',art(x),title(x,x.artist+' · '+takes(x)),
   c.wave(x),box('lbTiming',tempoTag(x),el('time',null,fmt(x.duration))),pin(c,x),play(c,x))));
  return box('lbDesk',list,box('lbInspector lbScroll'));
 }
 function inspector(c,x){
  const panel=c.host.querySelector('.lbInspector');if(!panel||!x)return;
  const intro=box('lbIntro',art(x),box('lbFeatureText',label(x.current?'In Studio':x.kind==='inspo'?'Inspo audio':x.stage),el('h2',null,x.title),span(x.artist)));
  const stats=box('lbStats',stat(bpm(x)||'—','BPM'),stat(x.key||'—','Key'),
   ...(x.kind==='project'?[stat(x.takes,'Takes'),stat(x.included,'In song')]:[stat(fmt(x.duration),'Length')]));
  const btns=box('lbFeatureButtons',play(c,x,'lbLarge'),open(c,x),pin(c,x),
   button('Track actions',e=>c.menu(x,e),'lbDots','more'));
  const bits=[intro,btns];
  if(x.kind==='project')bits.push(stats);
  else bits.push(box('lbReference',label('Album'),span([x.album,x.metadata.year].filter(Boolean).join(' · '))));
  bits.push(c.wave(x));
  if(x.notes){
   const note=box('lbNote',box('lbNoteHead',icon('lines'),el('strong',null,x.noteTitle||'Lyrics'),
    x.noteTempo?span(x.noteTempo.toFixed(1)+' BPM'):null,button('Read lyrics',()=>c.book(x),'lbLink',null,'Read lyrics')));
   if(snippet(x))note.append(el('p',null,snippet(x)));
   bits.push(note);
  }
  if(x.latest)bits.push(box('lbLatest',icon('mic'),label('Latest take'),span(x.latest)));
  if(x.bpm)bits.push(button('Find tracks near '+bpm(x)+' BPM',()=>c.match(x),'lbLink lbFind','tempo','Find similar tempos'));
  panel.replaceChildren(...bits);panel.scrollTop=0;
 }

 // 2. Edge-to-edge sleeves with a density control.
 function tile(c,x,cls=''){
  return row(c,x,'lbTile '+cls,box('lbSleeve',art(x),play(c,x),pin(c,x),span(fmt(x.duration),'lbStamp')),
   box('lbCaption',title(x,[x.artist,bpm(x)?bpm(x)+' BPM':x.source].join(' · ')),open(c,x,true)));
 }
 function sleeves(c){
  const slider=el('input');Object.assign(slider,{type:'range',min:'145',max:'315',step:'5',value:String(c.options.size)});
  slider.setAttribute('aria-label','Cover size');
  const grid=box('lbWall',...c.list.map(x=>tile(c,x)));
  const scale=()=>grid.style.setProperty('--tile',slider.value+'px');scale();
  slider.oninput=scale;slider.onchange=()=>c.size(Number(slider.value));
  const controls=add(el('label','lbSize'),icon('sleeves'),span('Cover size'),slider);
  return box('lbWallWrap lbScroll',box('lbWallHead',heading('Covers',c.list.length),controls),grid);
 }

 // 3. A dense crate browser with local saved groups and column sorting.
 function crates(c){
  const panel=box('lbCrateNav lbScroll',label('Smart crates'));
  for(const group of c.crates){
   if(group.first)panel.append(label('My crates'));
   const b=button(group.name,()=>c.crate(group.id),'lbCrate',group.icon,group.name);
   b.append(el('small',null,group.count));b.setAttribute('aria-pressed',String(group.id===c.options.crate));panel.append(b);
  }
  panel.append(button('Create a crate with selected tracks',e=>c.newCrate(e.currentTarget),'lbNewCrate','add','New crate'));
  const current=c.crates.find(g=>g.id===c.options.crate)??c.crates[0];
  const head=heading(current.name,c.list.length);
  if(current.custom){
   const remove=button('Remove selected tracks from this crate only',c.uncrate,'lbLink',null,'Remove from crate');
   remove.disabled=!c.list.length;
   head.append(remove,button('Delete this crate only',c.dropCrate,'lbDots','trash'));
  }
  const labels=box('lbDataRow lbDataLabels',span(''));
  for(const [field,name] of [['title','Title'],['artist','Artist'],['album','Album'],['bpm','BPM'],['key','Key'],['takes','Takes'],['duration','Time']]){
   const b=button('Sort by '+name,()=>c.sortBy(field),'lbCol-'+field,null,name);
   if(c.sort===field)b.append(icon(c.reverse?'descending':'ascending'));
   labels.append(b);
  }
  const table=box('lbTable lbScroll',labels);
  for(const x of c.list){
   const key=span(x.key||'—','lbCol-key');if(x.key)key.style.setProperty('--tone',LibraryArt.identity(x.key)%360);
   const titleCell=add(span(x.title,'lbCol-title'));titleCell.title=x.title;
   if(x.notes)titleCell.prepend(icon('lines'));
   table.append(row(c,x,'lbDataRow',play(c,x),titleCell,span(x.artist,'lbCol-artist'),span(x.album,'lbCol-album'),
    span(bpm(x)||'—','lbCol-bpm'),key,span(x.kind==='project'?x.takes:'—','lbCol-takes'),span(fmt(x.duration),'lbCol-duration'),pin(c,x),open(c,x,true)));
  }
  if(!c.list.length)table.append(empty(c));
  return box('lbCrates',panel,box('lbTablePane',head,table));
 }

 // 4. The entire width of each lane is a seek target for that song.
 function waves(c){
  const host=box('lbWaveList lbScroll');
  c.list.forEach((x,i)=>{
   const id=String(i+1).padStart(2,'0');
   host.append(row(c,x,'lbLane',span(id,'lbIndex'),play(c,x),title(x,x.artist+' · '+takes(x)),
    box('lbLaneWave',c.wave(x),box('lbLaneRuler',...[0,.25,.5,.75,1].map(n=>el('time',null,fmt(n*x.duration))))),
    box('lbTiming',tempoTag(x),span(x.key||x.source)),pin(c,x),open(c,x,true)));
  });
  return host;
 }

 // 5. Show the relationship to the target without changing the audio or saved tempo.
 function tempo(c){
  const target=c.options.target;
  const input=el('input');Object.assign(input,{type:'number',min:1,max:400,step:.1,value:target});
  input.setAttribute('aria-label','Target BPM');input.onchange=()=>c.target(input.valueAsNumber);
  input.onkeydown=e=>{if(e.key==='Enter')input.blur();};
  const picks=box('lbPresets');
  for(const x of Array.from(new Set(c.all.flatMap(x=>[x.bpm,x.noteTempo]).filter(Boolean))).slice(0,8)){
   const b=button('Match '+x+' BPM',()=>c.target(x),'',null,Number(x.toFixed(1)));
   b.setAttribute('aria-pressed',String(Math.abs(x-target)<.05));picks.append(b);
  }
  const fold=el('input');fold.type='checkbox';fold.checked=c.options.fold;fold.onchange=()=>c.fold(fold.checked);
  const control=box('lbTempoControl lbScroll',label('Target BPM'),
   box('lbTarget',button('Decrease BPM',()=>c.target(target-1),'libOutline','minus'),input,button('Increase BPM',()=>c.target(target+1),'libOutline','add')),
   add(el('label','lbFold'),fold,span('Half and double time')),picks.childElementCount?label('From your beats and lyrics'):null,picks);
  const results=box('lbMatches lbScroll',heading('Closest tempos',c.list.filter(x=>x.bpm).length));
  let unknown=false;
  for(const x of c.list){
   if(!x.bpm){
    if(!unknown){results.append(heading('No tempo',null));unknown=true;}
    results.append(plain(c,x));continue;
   }
   const {ratio,value,delta}=LibraryModel.tempo(x.bpm,target,c.options.fold);
   const dist=delta===0?'Exact match':(delta>0?'+':'−')+Number(Math.abs(delta).toFixed(2))+' BPM';
   const note=ratio===1?(x.key||takes(x)):(ratio===2?'2×':'½×')+' = '+Number(value.toFixed(2));
   const meter=box('lbDeviation',el('i'));meter.style.setProperty('--marker',Math.min(96,Math.max(4,50+delta*4.5))+'%');
   const scale=box('lbCompare',meter,span(dist));
   if(Math.abs(delta)<=3)scale.classList.add('close');
   results.append(row(c,x,'lbMatch',art(x),title(x),box('lbTiming',tempoTag(x),span(note)),scale,play(c,x),pin(c,x),open(c,x,true)));
  }
  return box('lbTempo',control,results);
 }

 // 6. Automatic groups reflect the actual recording state of each song.
 function board(c){
  const host=box('lbBoard');
  for(const [stage,items] of c.groups){
   const col=box('lbBoardCol',heading(stage,items.length)),cards=box('lbCards lbScroll');
   col.dataset.stage=stage;
   for(const x of items){
    const info=x.included?x.included+' of '+x.takes+' in song':x.latest||x.noteTitle||x.source;
    const card=row(c,x,'lbCard',box('lbCardHeading',art(x),title(x),pin(c,x)),c.wave(x));
    if(x.excerpt)card.append(el('p',null,snippet(x)));
    card.append(box('lbCardMeta',tempoTag(x),span(x.key||fmt(x.duration))),
     box('lbCardActions',play(c,x),span(info),open(c,x,true)));
    cards.append(card);
   }
   col.append(cards);host.append(col);
  }
  return host;
 }

 // 7. A horizontal song index leaves the rest of the screen for reading.
 function book(c){
  const nav=box('lbBookIndex lbScroll',...c.list.map(x=>row(c,x,'lbTab',art(x),title(x,x.notes?x.notes+' linked':x.source),play(c,x))));
  return box('lbBook',nav,box('lbPages'));
 }
 function bookPage(c,x){
  const pages=c.host.querySelector('.lbPages');if(!pages||!x)return;
  const head=box('lbBookHead',title(x,details(x)),pin(c,x),play(c,x),open(c,x));
  const noteNav=box('lbBookChoices');
  const body=box('lbReading lbScroll');
  pages.replaceChildren(head,noteNav,body);
  const empty=()=>body.replaceChildren(box('lbBlankPage',icon('book'),span('No lyrics linked to this track.'),open(c,x)));
  if(!x.notes){empty();return;}
  body.append(span('Loading lyrics…','lbMessage'));
  c.lyrics(x).then(notes=>{
   if(!body.isConnected)return;
   if(!notes.length){empty();return;}
   const match=button('Find beats for these lyrics',()=>c.match(x,notes.find(note=>note.id===c.notes.get(x.uid)).tempo),'lbLink lbBookMatch','tempo','Find matching beats');
   head.insertBefore(match,head.querySelector('.lbPin'));
   function read(index){
    const entry=notes[index];
    c.notes.set(x.uid,entry.id);
    match.hidden=!entry.tempo;match.title=entry.tempo?'Find beats near '+entry.tempo.toFixed(1)+' BPM':'';
    Array.from(noteNav.children).forEach((b,i)=>b.setAttribute('aria-pressed',String(index===i)));
    const text=el('div','lbPoem');
    // Prefer a new column between stanzas. Preserve every typed line and space.
    for(const verse of entry.text.replace(/\r\n?/g,'\n').split(/(?<=\n\n)(?!\n)/))text.append(el('span',null,verse));
    body.replaceChildren(text);body.scrollTop=0;body.scrollLeft=0;
   }
   for(const [i,entry] of notes.entries()){
    const caption=[entry.title,entry.tempo?Number(entry.tempo.toFixed(1))+' BPM':'',entry.source].filter(Boolean).join(' · ');
    const b=button(caption,()=>read(i),'lbTextTab','lines',caption);noteNav.append(b);
   }
   read(Math.max(0,notes.findIndex(note=>note.id===c.notes.get(x.uid))));
  }).catch(error=>body.replaceChildren(span(error.message,'lbMessage')));
 }

 // 8. Column choices progressively narrow the columns to their right.
 function columns(c){
  const fields=box('lbColumns');
  for(const {field,name,values} of c.facets){
   const col=box('lbColumn',label(name)),scroll=box('lbScroll');
   for(const [value,count] of values){
    const caption=value||'All';
    const b=button(caption,()=>c.facet(field,value),'',null,caption);
    b.append(el('small',null,count));b.setAttribute('aria-pressed',String(value===c.options.columns[field]));scroll.append(b);
   }
   col.append(scroll);fields.append(col);
  }
  return box('lbExplorer',fields,box('lbColumnList lbScroll',...c.list.map(x=>plain(c,x))));
 }

 // 9. Keep only the centre record and two neighbours either side mounted.
 function flow(c){
  const deck=box('lbDeck');
  let wheelTime=0;
  deck.onwheel=e=>{
   if(e.ctrlKey||e.metaKey)return;
   e.preventDefault();
   if(performance.now()-wheelTime<170)return;
   wheelTime=performance.now();c.step(Math.sign(e.deltaY||e.deltaX));
  };
  return box('lbFlow',deck,box('lbFlowInfo'));
 }
 function flowFocus(c,x){
  const deck=c.host.querySelector('.lbDeck'),info=c.host.querySelector('.lbFlowInfo');
  if(!deck||!x)return;
  const i=c.positions.get(x.uid),n=c.list.length;
  let layer=deck.querySelector('.lbRack');
  if(!layer){
   const prev=button('Previous sleeve',()=>c.step(-1),'lbDeckPrev','left');
   const next=button('Next sleeve',()=>c.step(1),'lbDeckNext','right');
   prev.disabled=next.disabled=n<2;
   layer=box('lbRack');deck.append(prev,layer,next);
  }
  const mounted=new Map([...layer.children].map(record=>[record.dataset.key,record]));
  const offsets=n===2?[0,1]:n===4?[-1,0,1,2]:n===1?[0]:n===3?[-1,0,1]:[-2,-1,0,1,2];
  for(const delta of offsets){
   const entry=c.list[(i+delta+n)%n];
   let record=mounted.get(entry.uid);
   mounted.delete(entry.uid);
   // Reuse neighbouring records so their covers slide into position. Recreate
   // a wrapping record at the far edge so it never flies across the centre.
   if(record&&Math.abs(Number(record.dataset.offset)-delta)>1){record.remove();record=null;}
   if(!record){
    record=row(c,entry,'lbRecord',art(entry));
    record.title=entry.title;layer.append(record);
   }
   record.dataset.offset=String(delta);
   const control=record.querySelector('.lbPlay');
   if(!delta&&!control)record.append(play(c,entry));
   if(delta&&control)control.remove();
  }
  for(const record of mounted.values())record.remove();
  info.replaceChildren(label((i+1)+' / '+n),el('h2',null,x.title),span(details(x)),box('lbFlowButtons',pin(c,x),open(c,x),button('Track actions',e=>c.menu(x,e),'lbDots','more')));
 }

 // 10. A prominent Studio shortcut and horizontal, independently scrollable shelves.
 function shelves(c){
  const host=box('lbShelves lbScroll');
  for(const [name,items] of c.groups){
   if(!host.childElementCount){
    const x=items[0],copy=box('lbHeroCopy',label(name),el('h2',null,x.title),span(details(x)),
     box('lbFeatureButtons',play(c,x,'lbLarge'),open(c,x),pin(c,x)));
    host.append(row(c,x,'lbHero',art(x),copy,box('lbHeroWave',c.wave(x),span(x.noteTitle||x.album))));
   }else{
    const rail=box('lbShelf lbScroll',...items.map(x=>row(c,x,'lbSpine',art(x),title(x,[x.artist,x.bpm?bpm(x)+' BPM':fmt(x.duration)].join(' · ')),play(c,x),open(c,x,true))));
    const head=heading(name,items.length);
    if(items.length>2)for(const n of [-1,1])head.append(button(n===1?'Scroll right':'Scroll left',()=>rail.scrollBy({left:rail.clientWidth*.8*n,behavior:'smooth'}),'lbDots',n===1?'right':'left'));
    host.append(head,rail);
   }
  }
  return host;
 }
 const views={desk,sleeves,crates,waves,tempo,board,book,columns,flow,shelves};
 function focus(c){
  const x=c.list.find(x=>x.uid===c.focused);
  if(c.layout==='desk')inspector(c,x);
  if(c.layout==='book')bookPage(c,x);
  if(c.layout==='flow')flowFocus(c,x);
 }
 function render(c){
  c.host.dataset.layout=c.layout;
  const view=c.list.length||c.layout==='crates'&&c.base.length?views[c.layout](c):empty(c);
  c.host.replaceChildren(view);focus(c);
 }
 return {render,focus};
})();
