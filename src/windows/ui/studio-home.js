'use strict';
(function(){
 const home=el('section','studioHomeWorkspace');home.id='studioHomeWorkspace';home.hidden=true;home.setAttribute('aria-labelledby','studioHomeHeading');
 const content=el('div','studioHomeContent'),intro=el('div','studioHomeIntro'),heading=el('h1',null,'Your next idea starts here.');heading.id='studioHomeHeading';
 intro.append(el('span','caps','FIRST DRAFT · HOME'),heading,el('p','muted','Choose a beat or open Studio to write and record.'));
 const routes=el('nav','studioHomeRoutes');routes.setAttribute('aria-label','Start creating');
 const go=mode=>switchMode(mode).catch(error=>toast(error.message,true));
 for(const [mode,label,description] of [['library','Library','Find an instrumental or reference.'],['record','Studio','Write lyrics, record a take and play it back.']]){
  const card=el('button','studioHomeRoute');card.type='button';card.dataset.studioHomeRoute=mode;
  const icon=$(mode+'Mode').querySelector('svg').cloneNode(true),copy=el('span','studioHomeRouteCopy'),arrow=el('span','studioHomeArrow','↗');arrow.setAttribute('aria-hidden','true');
  copy.append(el('strong',null,label),el('span','muted',description));card.append(icon,copy,arrow);card.onclick=()=>go(mode);routes.append(card);
 }
 const current=el('section','studioHomeCurrent'),currentTitle=el('h2',null,'Pick up where you left off'),items=el('div','studioHomeCurrentItems');currentTitle.id='studioHomeCurrentHeading';current.setAttribute('aria-labelledby',currentTitle.id);current.append(currentTitle,items);
 content.append(intro,routes,current);home.append(content);$('libraryWorkspace').before(home);
 let currentKey='';
 window.renderStudioHome=function(mode){
  const on=mode==='studioHome';home.hidden=!on;document.body.classList.toggle('studioHomeMode',on);if(!on)return;
  const project=(state?.projects??[]).find(p=>p.id===state.currentProjectId);
  const key=JSON.stringify([project?.id,project?.name,project?.takes]);if(key===currentKey)return;currentKey=key;
  items.replaceChildren();
  if(project){
   const button=el('button','studioHomeResume');button.type='button';button.dataset.studioHomeResume='record';
   button.append(el('span','caps','CURRENT PROJECT'),el('strong',null,project.name||'Untitled'),el('span','muted',project.takes+(project.takes===1?' take':' takes')));
   button.onclick=()=>go('record');items.append(button);
  }
  current.hidden=items.childElementCount===0;
 };
})();
