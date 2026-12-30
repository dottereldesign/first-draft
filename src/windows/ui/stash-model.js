'use strict';
(function(root){
 const split=value=>String(value??'').split('\n');
 const countLines=value=>split(value).length;
 // Use logical lines, not screen wraps. A selection that ends at column
 // zero of the next line should not add an extra blank to the passage.
 function capture(note,info){
  // ALT is an independent line. Keep the editor selection for focus
  // restoration and let Stash estimate this alternative's own syllables.
  if(typeof info.altText==='string')
   return info.altText.trim()?{text:info.altText,syllables:[null],label:'Stash ALT line'}:null;
  const rows=split(note.text),{range,pos,line}=info;
  if(line<0||line>=rows.length)return null;
  const inRange=range&&range.text.trim()&&pos>=range.start&&pos<=range.end;
  let from=rows.slice(0,line).reduce((n,s)=>n+s.length+1,0),to=from+rows[line].length;
  if(inRange){
   from=range.start;to=range.end;
   while(from<to&&note.text[from]==='\n')from++;
   while(to>from&&note.text[to-1]==='\n')to--;
  }
  const text=note.text.slice(from,to);
  if(!text.trim())return null;
  const start=split(note.text.slice(0,from)).length-1,selected=split(text);
  const syllables=selected.map((row,i)=>{
   const n=start+i;
   return row===rows[n]?(note.lines?.[n]?.syllables??note.syllables?.[n]??null):null;
  });
  return {text,syllables,label:selected.length>1?'Stash '+selected.length+' lines':
   text===rows[start]?'Stash line':'Stash selection'};
 }
 function insert(note,meta,entry,end){
  const rows=split(note.text),added=split(entry.text);
  const cursor=Math.min(note.text.length,Math.max(0,end));
  const index=split(note.text.slice(0,cursor)).length-1;
  const empty=!rows[index].trim()&&!meta[index]?.alternatives?.length;
  const at=index+(empty?0:1);
  const rest=at+(empty?1:0);
  const text=rows.slice(0,at).concat(added,rows.slice(rest)).join('\n');
  // IDs and annotation objects must belong to the new writing. Copy only
  // explicit syllable targets. Estimates are display-only.
  const copied=added.map((_,i)=>({syllables:entry.syllables?.[i]??null}));
  return {text,lines:meta.slice(0,at).concat(copied,meta.slice(rest)),last:at+added.length-1};
 }
 function filter(entries,query,nearBpm){
  const tokens=query.trim().toLowerCase().split(/\s+/).filter(Boolean);
  return entries.filter(e=>{
   const voices=e.voices||[];
   if(nearBpm>0&&![e.bpm,...voices.map(v=>v.bpm)].some(bpm=>bpm>0&&Math.abs(bpm-nearBpm)<=5))return false;
   if(!tokens.length)return true;
   const terms=[e.text,e.title,e.song,e.bpm?e.bpm+' bpm':'',...voices.map(v=>v.label+' '+v.bpm+' bpm')].join(' ').toLowerCase();
   return tokens.every(token=>terms.includes(token));
  }).sort((a,b)=>Number(b.pinned)-Number(a.pinned));
 }
 const api={capture,insert,filter,countLines};
 if(typeof module!=='undefined')module.exports=api;
 else root.StashModel=api;
})(globalThis);
