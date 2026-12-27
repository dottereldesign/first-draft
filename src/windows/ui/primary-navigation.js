'use strict';
(function(){
 const mark = $('brandHome');
 mark.title = 'First Draft home';
 mark.setAttribute('aria-label', mark.title);
 mark.innerHTML = '<img width="46" height="46" src="home/studio-mark.svg" alt=""><span>First Draft</span>';
 // Keep the home action separate from the header artwork controls.
 const original=[...mark.childNodes],key='firstdraft-header-lettering',first=23;
 const designs=[
  'Original','Vanilla Vinyl','Velocity','Miami Vice','Frequency','Obsidian','Block Party','Blueprint','Atlantic',
  'Dry Ink','Afterburn','Double Take','Studio Session','Satin','Playbook','Highlighter','Typewriter','Vector',
  'South Beach','Manuscript','Pulse','Sketchpad','Poster','Channel 8','Couture','Sidechain','First Press',
  'Crystal','Signature','Tape Deck','Lowrider','Bubblegum','Sundown','Editorial','Prism','Marker',
  'Control Room','Ocean Glass','Circuit','Midnight','Fast Lane','Ballpoint','Press Box','Bassline','Laser',
  'Carbon','Airbrush','Grand Hotel','Comic','Fine Print','Ultraviolet'
 ];
 const controls=el('div','logoControls');
 controls.setAttribute('role','group');controls.setAttribute('aria-label','Header logo');
 const prev=el('button',null,'\u2039'),next=el('button',null,'\u203a'),number=el('button','logoNumber');
 prev.id='logoPrev';next.id='logoNext';number.id='logoNumber';
 for(const [button,title] of [[prev,'Previous logo'],[next,'Next logo'],[number,'Restore original logo']]){
  button.title=title;button.setAttribute('aria-label',title);
 }
 controls.append(prev,number,next);mark.after(controls);
 let selected=first,revision=0;
 try{
  const saved=localStorage.getItem(key);
  if(designs[Number(saved)-first])selected=Number(saved);
 }catch{}
 function displayLogo(index){
  const position=(index-first+designs.length)%designs.length;
  selected=first+position;
  const request=++revision;
  const name=designs[position],tag=String(selected);
  number.textContent=tag;
  number.title=name+' · '+(position+1)+' of '+designs.length+' · Click to restore logo 23';
  number.setAttribute('aria-label',number.title);
  controls.setAttribute('aria-label','Header logo '+tag+' · '+name);
  mark.title='First Draft home '+String.fromCharCode(183)+' '+name;
  const img=new Image();
  img.className='headerArtwork';img.alt='First Draft';img.draggable=false;
  img.onload=()=>{
   if(request!==revision)return;
   mark.classList.add('customLogo');mark.replaceChildren(img);
  };
  img.onerror=()=>{
   if(request!==revision)return;
   if(selected!==first)return displayLogo(first);
   mark.classList.remove('customLogo');mark.replaceChildren(...original);
  };
  const tone=document.documentElement.dataset.theme==='paper'?'light':'dark';
  img.src='home/logos/'+tag+'-'+tone+'.svg';
 }
 function choose(index){
  displayLogo(index);
  try{localStorage.setItem(key,String(selected));}catch{}
 }
 prev.onclick=()=>choose(selected-1);next.onclick=()=>choose(selected+1);number.onclick=()=>choose(first);
 controls.onkeydown=e=>{
  if(e.key!=='ArrowLeft'&&e.key!=='ArrowRight')return;
  e.preventDefault();e.stopPropagation();choose(selected+(e.key==='ArrowRight'?1:-1));
 };
 let light=document.documentElement.dataset.theme==='paper';
 new MutationObserver(()=>{
  const nextLight=document.documentElement.dataset.theme==='paper';
  if(light!==nextLight){light=nextLight;displayLogo(selected);}
 }).observe(document.documentElement,{attributes:true,attributeFilter:['data-theme']});
 displayLogo(selected);
 const toolbar = el('nav','studioToolbar');
 toolbar.setAttribute('aria-label','First Draft tools');
 document.querySelector('body > header').after(toolbar);
 const tools = el('div','studioTools');
 tools.append($('inspoMode'), $('themesButton'));
 const add = el('div','studioAdd');
 const youtube = el('button','youtubeButton');
 youtube.id = 'youtubeButton';
 youtube.title = 'Import a beat from YouTube';
 youtube.setAttribute('aria-haspopup','dialog');
 youtube.setAttribute('aria-controls','youtubeDialog');
 youtube.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="1" y="4" width="22" height="16" rx="5"/><path d="M10 8.5 16 12l-6 3.5z"/></svg><span>YouTube</span>';
 add.append($('libraryButton'),youtube);
 toolbar.append(add, document.querySelector('.modeSwitch'), tools);

 const share = el('button','profileButton','QR codes ▾');
 share.id = 'shareCodes';
 const panel = el('div','sharePanel');
 panel.id = 'sharePanel';
 panel.setAttribute('popover','auto');
 share.setAttribute('popovertarget',panel.id);
 $('settingsButton').before(share);
 document.body.append(panel);
 const hint = el('p','muted','Open a project in Studio to pair your phone or share lyrics.');
 const noLyrics = el('p','muted','Add lyrics to this project to share them.');
 panel.append(hint,$('lyricsQrDock'),noLyrics,$('recordRemoteDock'));
 panel.addEventListener('beforetoggle',event=>{
  if(event.newState==='closed')return;
  if(held||transport.recording){event.preventDefault();return;}
  const rect=share.getBoundingClientRect();
  panel.style.top=(rect.bottom+6)+'px';
  panel.style.right=Math.max(8,innerWidth-rect.right)+'px';
  const ready=state?.mode==='record' && !!project;
  hint.hidden=!!ready;
  noLyrics.hidden=!ready || !$('lyricsQrDock').hidden;
  $('recordRemoteDock').hidden=!ready;
 });
 window.updatePrimaryNavigation=mode=>{
  window.renderStudioHome(mode);
  if(mode!=='record' && panel.matches(':popover-open'))panel.hidePopover();
 };
})();
