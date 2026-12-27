'use strict';
// Pure library operations. Track identities remain stable across view, sort and search changes.
const LibraryModel=(()=>{
 const layouts=[
  ['desk','Studio split','Tracks alongside the selected song and its writing'],
  ['sleeves','Cover wall','Browse large sleeves and adjust their size'],
  ['crates','DJ crates','Smart crates, saved groups and sortable track details'],
  ['waves','Waveforms','Click anywhere on a waveform to listen from there'],
  ['tempo','Tempo match','Find music near a tempo, including half and double time'],
  ['board','Song board','Group beats, drafts and recordings by progress'],
  ['book','Lyric book','Read linked writing while you listen'],
  ['columns','Column browser','Narrow down by artist, album and key'],
  ['flow','Cover flow','Flip through one record at a time'],
  ['shelves','Session shelves','Pick up your Studio song and browse by shelf']
 ];
 const key=item=>item.kind+':'+item.id;
 const normal=value=>String(value??'').normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().trim();
 const compare=new Intl.Collator(undefined,{numeric:true,sensitivity:'base'}).compare;
 const stage=item=>item.kind==='inspo'?'Inspo':item.included?'In song':item.takes?'Recorded':item.notes?'Writing':'Beats';
 function items(state){
  const songs=(state.projects??[]).map(p=>{
   const m=p.metadata??{},parts=String(p.name||'Untitled beat').split(/\s+-\s+/);
   const parsedArtist=parts.length>1?parts.shift():'First Draft';
   const artist=m.artist||parsedArtist;
   const info=p.library??{};
   return {kind:'project',id:p.id,title:m.title||parts.join(' - '),artist,album:m.album||'My songs',
    original:p.name,metadata:m,duration:p.duration||0,coverUrl:m.coverUrl,bpm:p.bpm||0,key:p.key?(p.key+(info.scale==='minor'?'m':'')):'',
    takes:p.takes||0,included:p.included||0,notes:info.notes??(p.writingId?1:0),noteTitle:info.title||'',noteTempo:info.tempo||0,
    excerpt:info.excerpt||'',recent:info.recent||'',favourites:info.favourites||0,latest:info.latest||'',estimated:info.estimated,
    current:state.currentProjectId===p.id,source:'Song'};
  });
  const references=(state.inspirations??[]).filter(x=>x.audioUrl).map(x=>{
   const m=x.metadata??{};
   return {kind:'inspo',id:x.id,title:m.title||x.title||'Untitled reference',artist:m.artist||x.artist||'Unknown artist',album:m.album||x.album||'Inspo',
    original:x.title,metadata:m,duration:x.audioDuration||0,coverUrl:m.coverUrl||x.coverUrl,bpm:0,key:'',takes:0,included:0,notes:x.hasLyrics?1:0,
    noteTitle:x.hasLyrics?'Lyrics':'',excerpt:'',recent:x.audioUpdated||x.created,favourites:x.favourite?1:0,
    source:x.stemSets?.length?'Stem Studio':'Inspo'};
  });
  return [...songs,...references].map((x,index)=>{
   x.uid=key(x);x.index=index;x.stage=stage(x);
   const m=x.metadata;
   x.search=normal([x.title,x.artist,x.album,x.original,x.key,x.stage,x.source,x.noteTitle,x.excerpt,x.latest,m.producer,m.genre,m.year,m.featuredArtists,
    m.composer,m.comment,...(m.tags||[]),x.bpm?x.bpm.toFixed(1)+' BPM':''].filter(Boolean).join(' '));
   return x;
  });
 }
 function needsMetadata(x){const m=x.metadata;return !m.title||!m.artist||!m.album||m.artist==='First Draft'||m.source==='Filename';}
 function tempo(bpm,target,fold){
  if(!bpm||!target)return {value:bpm,delta:Infinity,ratio:1};
  const ratio=(fold?[1,.5,2]:[1]).reduce((r,s)=>Math.abs(bpm*s-target)<Math.abs(bpm*r-target)?s:r,1);
  return {value:bpm*ratio,delta:Math.round((bpm*ratio-target)*100)/100,ratio};
 }
 function matches(x,f){
  if(f.source!=='all'&&f.source!==x.kind||f.pinned&&!f.pins.has(x.uid)||f.lyrics&&!x.notes)return false;
  if(f.quality==='missing'&&!needsMetadata(x)||f.quality==='cover'&&x.coverUrl||f.quality==='review'&&x.metadata.source&&!['Filename','Inspo details'].includes(x.metadata.source))return false;
  if(f.stage==='vocal'&&!x.takes||f.stage==='bare'&&(x.kind!=='project'||x.takes)||f.stage==='song'&&!x.included||f.stage==='favourites'&&!x.favourites)return false;
  if(f.target&&Math.abs(tempo(x.bpm,f.target,f.fold).delta)>f.tolerance)return false;
  return f.terms.every(word=>x.search.includes(word));
 }
 function sorted(list,sort,reverse=false){
  const order=reverse?-1:1;
  return list.slice().sort((a,b)=>{
   let diff=0;
   if(sort==='added')diff=a.index-b.index;
   else if(sort==='recent')diff=(Date.parse(b.recent)||0)-(Date.parse(a.recent)||0);
   else if(sort==='takes')diff=b.takes-a.takes;
   else if(sort==='duration')diff=a.duration-b.duration;
   else if(sort==='bpm'){
    if(!a.bpm!==!b.bpm)return a.bpm?-1:1;
    diff=a.bpm-b.bpm;
   }else diff=compare(a[sort]||'',b[sort]||'');
   return order*(diff||compare(a.title,b.title)||a.index-b.index);
  });
 }
 function lanes(list){
  return ['Beats','Writing','Recorded','In song','Inspo'].map(stage=>[stage,list.filter(x=>x.stage===stage)]).filter(([,group])=>group.length);
 }
 function shelves(list,selected,pins){
  const hero=list.find(x=>x.current)||list.find(x=>x.uid===selected)||list[0];
  const others=list.filter(x=>x!==hero);
  const groups=[['Pinned',others.filter(x=>pins.has(x.uid))],['More songs',others.filter(x=>x.kind==='project'&&!pins.has(x.uid))],['Inspo audio',others.filter(x=>x.kind==='inspo'&&!pins.has(x.uid))]];
  return [[hero?.current?'In Studio':'Spotlight',hero?[hero]:[]],...groups].filter(([,group])=>group.length);
 }
 return {layouts,items,key,normal,compare,needsMetadata,tempo,matches,sorted,lanes,shelves};
})();
if(typeof module!=='undefined')module.exports=LibraryModel;
