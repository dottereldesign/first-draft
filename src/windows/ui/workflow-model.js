(function(root){
 'use strict';
 const names={dry:'Original',clean:'Clean Rap',punchy:'Punchy',spacey:'Spacey Adlib',slap:'50s Slapback',disco:'80s Double',hard_tune:'Hard Tune',robot:'Robot',helium:'Helium'};
 function pair(takes,a,b){
  const available=takes.filter(t=>!t.deleted),first=available.find(t=>t.id===a)??available[0];
  const alternatives=available.filter(t=>t!==first).sort((x,y)=>Math.abs((x.start+x.trimStart)-(first.start+first.trimStart))-Math.abs((y.start+y.trimStart)-(first.start+first.trimStart)));
  const second=alternatives.find(t=>t.id===b)??alternatives[0];
  return {a:first?.id??'',b:second?.id??''};
 }
 const api={names,pair};if(typeof module==='object'&&module.exports)module.exports=api;else root.WorkflowChoices=api;
})(typeof window!=='undefined'?window:globalThis);
