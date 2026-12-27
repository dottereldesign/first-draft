'use strict';
(function(root){
 const lines=text=>String(text??'').replace(/\r\n?/g,'\n').split('\n');
 function normalize(text,counts=[]){return lines(text).map((line,i)=>line.trim()&&Number.isInteger(counts?.[i])&&counts[i]>=1&&counts[i]<=20?counts[i]:null);}
 function lineData(text,counts=[],details=[]){return lines(text).map((line,i)=>{const saved=details?.[i]??{};return {id:saved.id||(globalThis.crypto?.randomUUID?.().replaceAll('-','')??('line'+Date.now().toString(36)+Math.random().toString(36).slice(2))),syllables:line.trim()&&(saved.syllables??counts?.[i])>=1&&(saved.syllables??counts?.[i])<=20?saved.syllables??counts[i]:null,rhymeGroup:/^[A-H]$/.test(saved.rhymeGroup??'')?saved.rhymeGroup:null,finished:!!saved.finished,alternatives:[...(saved.alternatives??[])].filter(x=>String(x).trim()).slice(0,20)};});}
 function reconcileLines(before,after,details,counts,hint){
  const old=lines(before),next=lines(after),saved=lineData(before,counts,details),result=next.map(()=>null);let first=0,lastOld=old.length-1,lastNext=next.length-1;
  let prefixLimit=old.length;if(hint){prefixLimit=0;let end=0;for(const line of old){end+=line.length;if(end>hint.start)break;prefixLimit++;end++;}}
  while(first<prefixLimit&&first<=lastOld&&first<=lastNext&&old[first]===next[first]){result[first]=saved[first];first++;}
  while(lastOld>=first&&lastNext>=first&&old[lastOld]===next[lastNext]){result[lastNext--]=saved[lastOld--];}
  let j=first;for(let i=first;i<=lastOld&&j<=lastNext;i++){while(j<=lastNext&&result[j])j++;if(j<=lastNext)result[j++]=saved[i];}
  return lineData(after,[],result);
 }
 function reconcile(before,after,counts,hint){
  const old=lines(before),next=lines(after),saved=normalize(before,counts),result=next.map(()=>null);
  let first=0,lastOld=old.length-1,lastNext=next.length-1;
  let prefixLimit=old.length;
  if(hint){prefixLimit=0;let end=0;for(const line of old){end+=line.length;if(end>hint.start)break;prefixLimit++;end++;}}
  while(first<prefixLimit&&first<=lastOld&&first<=lastNext&&old[first]===next[first]){result[first]=saved[first];first++;}
  while(lastOld>=first&&lastNext>=first&&old[lastOld]===next[lastNext]){result[lastNext--]=saved[lastOld--];}
  // Keep the target with the first surviving fragment on a split/merge. New lines stay unset.
  let j=first;
  for(let i=first;i<=lastOld&&j<=lastNext;i++){
   if(!old[i].trim())continue;
   while(j<=lastNext&&!next[j].trim())j++;
   if(j<=lastNext)result[j++]=saved[i];
  }
  return normalize(after,result);
 }
 function words(text){return [...String(text).matchAll(/[\p{L}\p{M}]+(?:['’\-][\p{L}\p{M}]+)*/gu)].map(m=>({word:m[0],start:m.index,end:m.index+m[0].length}));}
 class History{
  constructor(){this.notes=new Map();}
  remember(id,text,counts){let history=this.notes.get(id);if(!history){history=new Map();this.notes.set(id,history);}history.delete(text);history.set(text,[...counts]);if(history.size>200)history.delete(history.keys().next().value);}
  edit(id,before,after,counts,hint){this.remember(id,before,counts);const next=this.notes.get(id)?.get(after)??reconcile(before,after,counts,hint);this.remember(id,after,next);return [...next];}
 }
 const api={lines,normalize,lineData,reconcileLines,reconcile,words,History};
 if(typeof module!=='undefined'&&module.exports)module.exports=api;else root.LyricLines=api;
})(typeof globalThis!=='undefined'?globalThis:this);
