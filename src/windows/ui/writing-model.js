'use strict';
(function(root){
 const sectionPattern=/^#\s*(Intro|Verse|Hook|Chorus|Pre[- ]?(?:Hook|Chorus)|Bridge|Outro)(?:\s+(\d+))?\s*(?:\[(\d+)\s*bars?\])?\s*$/i;
 const slashPattern=/^\/(intro|verse|hook|chorus|pre[- ]?(?:hook|chorus)|bridge|outro)(?:\s+(\d+))?\s*$/i;
 const split=text=>String(text??'').replace(/\r\n?/g,'\n').split('\n');
 const id=()=>globalThis.crypto?.randomUUID?.().replaceAll('-','')??('line'+Date.now().toString(36)+Math.random().toString(36).slice(2));
 const copy=line=>({id:id(),syllables:line?.syllables??null,rhymeGroup:line?.rhymeGroup??null,finished:!!line?.finished,alternatives:[...(line?.alternatives??[])]});
 function parseSection(line){const m=String(line).match(sectionPattern);if(!m)return null;const raw=m[1].replace(/[- ]/g,' ').replace(/\b\w/g,x=>x.toUpperCase());return {type:raw,title:raw+(m[2]?' '+m[2]:''),number:m[2]?Number(m[2]):null,bars:m[3]?Number(m[3]):null};}
 function defaultBars(type){return /verse/i.test(type)?16:/intro|outro/i.test(type)?4:8;}
 function header(type,title,bars){return `# ${title} [${Math.max(1,Math.min(64,Math.round(bars||defaultBars(type))))} bars]`;}
 function slash(line,document){const m=String(line).match(slashPattern);if(!m)return null;const type=m[1].replace(/[- ]/g,' ').replace(/\b\w/g,x=>x.toUpperCase());const existing=split(document).map(parseSection).filter(x=>x&&x.type===type).length;const numbered=/^Verse$/i.test(type);const title=type+(numbered?' '+(existing+1):'');return header(type,title,m[2]?Number(m[2]):defaultBars(type));}
 function sectionRange(text,index){const rows=split(text);if(!parseSection(rows[index]))return null;let end=index+1;while(end<rows.length&&!parseSection(rows[end]))end++;return {start:index,end};}
 function endWord(line){const words=[...String(line).matchAll(/[\p{L}\p{M}]+(?:['’\-][\p{L}\p{M}]+)*/gu)];return words.at(-1)?.[0]??'';}
 function normalizeMeta(text,lines=[]){return split(text).map((_,i)=>{const line=lines[i]??{};return {id:line.id||id(),syllables:Number.isInteger(line.syllables)&&line.syllables>=1&&line.syllables<=20?line.syllables:null,rhymeGroup:/^[A-H]$/.test(line.rhymeGroup??'')?line.rhymeGroup:null,finished:!!line.finished,alternatives:[...(line.alternatives??[])].filter(x=>String(x).trim()).slice(0,20)};});}
 function edit(text,lines,index,action){
  const rows=split(text),meta=normalizeMeta(text,lines);if(index<0||index>=rows.length)return {text:rows.join('\n'),lines:meta,index};
  const range=sectionRange(text,index);
  if(range&&action.startsWith('section-')){
   const chunk=rows.slice(range.start,range.end),details=meta.slice(range.start,range.end);
   if(action==='section-delete'){rows.splice(range.start,range.end-range.start);meta.splice(range.start,range.end-range.start);return {text:rows.join('\n'),lines:meta,index:Math.min(range.start,rows.length-1)};}
   if(action==='section-duplicate'){const cloned=details.map(copy);rows.splice(range.end,0,...chunk);meta.splice(range.end,0,...cloned);return {text:rows.join('\n'),lines:meta,index:range.end};}
   const sections=rows.map((x,i)=>parseSection(x)?i:-1).filter(i=>i>=0),position=sections.indexOf(index),direction=action==='section-up'?-1:1,targetPosition=position+direction;
   if(targetPosition<0||targetPosition>=sections.length)return {text:rows.join('\n'),lines:meta,index};
   const target=sectionRange(rows.join('\n'),sections[targetPosition]);
   if(direction<0){const beforeRows=rows.slice(target.start,target.end),beforeMeta=meta.slice(target.start,target.end);rows.splice(target.start,range.end-target.start,...chunk,...beforeRows);meta.splice(target.start,range.end-target.start,...details,...beforeMeta);return {text:rows.join('\n'),lines:meta,index:target.start};}
   const afterRows=rows.slice(target.start,target.end),afterMeta=meta.slice(target.start,target.end);rows.splice(range.start,target.end-range.start,...afterRows,...chunk);meta.splice(range.start,target.end-range.start,...afterMeta,...details);return {text:rows.join('\n'),lines:meta,index:range.start+afterRows.length};
  }
  if(parseSection(rows[index]))return {text:rows.join('\n'),lines:meta,index};
  if(action==='duplicate'){rows.splice(index+1,0,rows[index]);meta.splice(index+1,0,copy(meta[index]));index++;}
  else if(action==='delete'){rows.splice(index,1);meta.splice(index,1);index=Math.min(index,rows.length-1);}
  else if(action==='up'&&index>0&&!parseSection(rows[index-1])){[rows[index-1],rows[index]]=[rows[index],rows[index-1]];[meta[index-1],meta[index]]=[meta[index],meta[index-1]];index--;}
  else if(action==='down'&&index<rows.length-1&&!parseSection(rows[index+1])){[rows[index+1],rows[index]]=[rows[index],rows[index+1]];[meta[index+1],meta[index]]=[meta[index],meta[index+1]];index++;}
  return {text:rows.join('\n'),lines:meta,index};
 }
 function insertSection(text,lines,index,type){const rows=split(text),meta=normalizeMeta(text,lines),existing=rows.map(parseSection).filter(x=>x&&x.type===type).length,title=type+(/^Verse$/i.test(type)?' '+(existing+1):'');const at=Math.max(0,Math.min(rows.length,index));rows.splice(at,0,header(type,title,defaultBars(type)),'');meta.splice(at,0,copy(),copy());return {text:rows.join('\n'),lines:meta,index:at+1};}
 function rhymeFamilies(words,results,max=8){
  const values=words.map(x=>String(x).toLowerCase()),parent=values.map((_,i)=>i),root=i=>parent[i]===i?i:(parent[i]=root(parent[i])),join=(a,b)=>{a=root(a);b=root(b);if(a!==b)parent[b]=a;};
  for(let i=0;i<values.length;i++){const related=new Set([...(results[i]?.perfect??[]),...(results[i]?.near??[])].map(x=>String(x.word??x).toLowerCase()));for(let j=0;j<values.length;j++)if(i!==j&&related.has(values[j]))join(i,j);}
  const groups=new Map();for(let i=0;i<values.length;i++){const key=root(i),items=groups.get(key)??[];items.push(values[i]);groups.set(key,items);}
  return [...groups.values()].filter(x=>x.length>1).slice(0,Math.max(0,max));
 }
 function sortRhymes(items=[]){return [...items].map((item,index)=>({...item,word:String(item?.word??item??''),syllables:Number.isInteger(Number(item?.syllables))&&Number(item.syllables)>0?Number(item.syllables):null,_index:index})).filter(item=>item.word.trim()).sort((a,b)=>(a.syllables??Number.MAX_SAFE_INTEGER)-(b.syllables??Number.MAX_SAFE_INTEGER)||a.word.localeCompare(b.word,undefined,{sensitivity:'base'})||a._index-b._index).map(({_index,...item})=>item);}
 const clone=value=>value==null?value:JSON.parse(JSON.stringify(value));
 const historyValue=value=>JSON.stringify({title:String(value?.title??''),text:String(value?.text??''),lines:value?.lines??[],syllables:value?.syllables??[]});
 class History {
  constructor(limit=200,mergeMs=850){this.limit=Math.max(1,limit);this.mergeMs=Math.max(0,mergeMs);this.documents=new Map();}
  state(id){let value=this.documents.get(id);if(!value){value={past:[],future:[],group:null,at:0};this.documents.set(id,value);}return value;}
  record(id,before,after,options={}){
   if(!id||!before||!after||historyValue(before)===historyValue(after))return false;
   const value=this.state(id),now=Number.isFinite(options.now)?options.now:Date.now(),group=options.group??null,merge=!!group&&value.group===group&&now-value.at<=this.mergeMs&&value.future.length===0;
   if(!merge){value.past.push(clone(before));if(value.past.length>this.limit)value.past.splice(0,value.past.length-this.limit);}
   value.future=[];value.group=group;value.at=now;return true;
  }
  undo(id,current){const value=this.state(id);if(!value.past.length)return null;const target=value.past.pop();value.future.push(clone(current));this.seal(id);return clone(target);}
  redo(id,current){const value=this.state(id);if(!value.future.length)return null;const target=value.future.pop();value.past.push(clone(current));if(value.past.length>this.limit)value.past.shift();this.seal(id);return clone(target);}
  canUndo(id){return !!id&&this.state(id).past.length>0;}
  canRedo(id){return !!id&&this.state(id).future.length>0;}
  seal(id){if(!id)return;const value=this.state(id);value.group=null;value.at=0;}
  clear(id){if(id)this.documents.delete(id);else this.documents.clear();}
 }
 const api={split,parseSection,slash,header,defaultBars,sectionRange,endWord,normalizeMeta,edit,insertSection,rhymeFamilies,sortRhymes,History};
 if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.WritingDocument=api;
})(typeof globalThis!=='undefined'?globalThis:this);
