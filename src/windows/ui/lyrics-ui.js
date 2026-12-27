'use strict';
class LyricUI {
 constructor({onTargets,onLookup,canEdit,editor}){
  this.onTargets=onTargets;this.onLookup=onLookup;this.canEdit=canEdit;
  this.editor=editor;this.editors={editor};this.editings={editor:null};
  this.article=document.getElementById('lyricsText');this.picker=document.getElementById('syllablePicker');this.menu=document.getElementById('wordMenu');
  this.readingGutter=document.getElementById('readingGutter');
  this.article.addEventListener('contextmenu',e=>this.wordMenu(e,'reading'));
  new ResizeObserver(()=>this.layoutReading()).observe(this.article);
  document.fonts.ready.then(()=>this.layoutReading());
  document.addEventListener('pointerdown',e=>{if(!e.target.closest('.lyricPopup,.wordMenu,.syllableButton'))this.close();});
  document.addEventListener('scroll',e=>{if(!this.picker.contains(e.target))this.close();},true);
  window.addEventListener('resize',()=>this.close());
  window.addEventListener('blur',()=>this.close());
  document.addEventListener('keydown',e=>{
   if(e.key==='Escape'&&(!this.picker.hidden||!this.menu.hidden)){e.preventDefault();e.stopImmediatePropagation();this.close(true);}
  },true);
  const choices=document.getElementById('syllableChoices');
  for(let n=1;n<=20;n++){
   const b=document.createElement('button');b.textContent=n;b.dataset.count=n;b.setAttribute('aria-label',n+(n===1?' syllable':' syllables'));
   b.onclick=()=>this.choose(n);choices.append(b);
  }
  choices.onkeydown=e=>{
   const step={ArrowLeft:-1,ArrowRight:1,ArrowUp:-5,ArrowDown:5}[e.key];if(!step)return;e.preventDefault();
   const index=Number(document.activeElement.dataset.count)-1;if(index>=0)choices.children[(index+step+20)%20].focus();
  };
  document.getElementById('clearSyllables').onclick=()=>this.choose(null);
  document.getElementById('lookupInside').onclick=()=>{const word=this.lookupWord,origin=this.wordOrigin;this.close();if(word)this.onLookup(word,'inside',origin);};
  this.menu.querySelectorAll('[data-rhyme-provider]').forEach(button=>{
   button.onclick=()=>{const word=this.lookupWord,provider=button.dataset.rhymeProvider,origin=this.wordOrigin;this.close();if(word)this.onLookup(word,provider,origin);};
  });
  this.menu.onkeydown=e=>{
   const buttons=[...this.menu.querySelectorAll('button:not([hidden])')],index=buttons.indexOf(document.activeElement);
   let next;if(e.key==='ArrowDown')next=(index+1)%buttons.length;else if(e.key==='ArrowUp')next=(index+buttons.length-1)%buttons.length;else if(e.key==='Home')next=0;else if(e.key==='End')next=buttons.length-1;else return;
   e.preventDefault();buttons[next].focus({preventScroll:true});
  };
 }
 snapshot(note){return note?{id:note.id,title:note.title,originalBpm:note.originalBpm,text:LyricLines.lines(note.text).join('\n'),syllables:LyricLines.normalize(note.text,note.syllables),lines:LyricLines.lineData(note.text,note.syllables,note.lines),revisions:note.revisions??[]}:null;}
 registerEditor(surface,editor){this.editors[surface]=editor;this.editings[surface]=null;}
 renderEditor(note,surface='editor'){
  if(this.editings[surface]?.id!==note?.id)this.close();
  this.editings[surface]=this.snapshot(note);if(surface==='editor')this.editing=this.editings[surface];
  this.editors[surface]?.setNote(this.editings[surface]);
 }
 renderReading(note,placeholder){
  const content=(note?.text?LyricLines.lines(note.text).join('\n'):placeholder),changed=this.article.dataset.note!==(note?.id??'')||this.article.textContent!==content;
  if(changed){this.article.textContent=content;this.article.dataset.note=note?.id??'';}
  this.reading=this.snapshot(note);
  this.makeGutter(this.readingGutter,note?.text?this.reading:null,'reading');this.layoutReading();return changed;
 }
 makeGutter(gutter,note,surface){
  const signature=JSON.stringify([note?.id,note?.text,note?.syllables]);
  if(gutter.dataset.signature===signature)return;gutter.dataset.signature=signature;gutter.replaceChildren();
  if(!note)return;
  LyricLines.lines(note.text).forEach((line,i)=>{
   if(!line.trim())return;
   const b=document.createElement('button'),count=note.syllables[i];b.className='syllableButton'+(count?' hasTarget':'');b.dataset.line=i;
   b.setAttribute('aria-label','Line '+(i+1)+': '+(count?count+' syllables':'set syllables'));b.setAttribute('aria-haspopup','dialog');
   b.title=count?'Syllable target: '+count+' · Click to change':'Set a syllable target (1–20)';
   if(count)b.textContent=count;else{
    const svg=document.createElementNS('http://www.w3.org/2000/svg','svg');svg.setAttribute('viewBox','0 0 20 20');svg.setAttribute('aria-hidden','true');
    const path=document.createElementNS(svg.namespaceURI,'path');path.setAttribute('d','M4 8v4M10 5v10M16 8v4');svg.append(path);b.append(svg);
   }
   b.onclick=()=>this.openPicker(surface,i,b);gutter.append(b);
  });
 }
 layoutReading(){
  if(!this.article.clientWidth||!this.reading?.text)return;
  const text=this.article.firstChild;if(!text||text.nodeType!==Node.TEXT_NODE)return;
  const starts=[];let offset=0;
  for(const line of LyricLines.lines(this.reading.text)){starts.push(offset);offset+=line.length+1;}
  const top=this.article.getBoundingClientRect().top;
  for(const b of this.readingGutter.children){
   const start=starts[Number(b.dataset.line)],range=document.createRange();range.setStart(text,start);range.setEnd(text,Math.min(text.length,start+1));const rect=range.getClientRects()[0];
   if(rect)b.style.top=(rect.top-top+rect.height/2-13)+'px';
  }
 }
 position(popup,x,y){
  popup.hidden=false;popup.style.left=Math.max(8,Math.min(x,innerWidth-popup.offsetWidth-8))+'px';popup.style.top=Math.max(8,Math.min(y,innerHeight-popup.offsetHeight-8))+'px';
 }
 openPicker(surface,line,button){
  if(!this.canEdit())return;this.close();
  const editor=this.editors[surface],note=editor?this.editings[surface]:this.reading;if(!note)return;
  const selection=editor?.getSelection?.()??{start:0,end:0};this.target={id:note.id,line,text:note.text,surface,start:selection.start,end:selection.end};
  document.getElementById('syllableLine').textContent='Line '+(line+1);
  for(const b of document.getElementById('syllableChoices').children)b.setAttribute('aria-pressed',String(Number(b.dataset.count)===note.syllables[line]));
  const r=button.getBoundingClientRect();this.position(this.picker,r.left,r.bottom+6);
  document.querySelector('#syllableChoices button[aria-pressed="true"]')?.focus({preventScroll:true});
  if(!this.picker.contains(document.activeElement))document.getElementById('syllableChoices').firstElementChild.focus({preventScroll:true});
 }
 openEditorPicker(line,rect,surface='editor'){if(!this.editings[surface])return;const fake={getBoundingClientRect:()=>rect};this.openPicker(surface,line,fake);}
 choose(count){
  const target=this.target;if(!target||!this.canEdit())return;
  this.onTargets(target,count);this.close();this.restoreFocus(target);
 }
 restoreFocus(target){
  if(this.editors[target?.surface]&&this.editings[target.surface]?.id===target.id){this.editors[target.surface].focus();this.editors[target.surface].setSelection(target.start,target.end);}
  else if(target?.surface==='reading'){const element=target.line==null?this.article:this.readingGutter.querySelector('[data-line="'+target.line+'"]');element?.focus({preventScroll:true});}
 }
 close(restore=false){const target=this.target??this.wordOrigin?.selection??this.wordOrigin;this.wordOrigin=null;this.picker.hidden=true;this.menu.hidden=true;this.target=null;this.lookupWord=null;if(restore)this.restoreFocus(target);}
 wordAtPoint(e,surface){
  const note=this.editors[surface]?this.editings[surface]:this.reading;if(!note)return null;
  if(this.editors[surface])return null;
  const lines=LyricLines.lines(note.text);let base=0;
  for(let i=0;i<lines.length;i++){
   const node=this.article.firstChild;
   if(!node)continue;
   const row=this.article,r=row.getBoundingClientRect();
   if(e.clientY>=r.top-2&&e.clientY<=r.bottom+2){
    for(const word of LyricLines.words(lines[i])){
     const range=document.createRange(),offset=base;
     range.setStart(node,offset+word.start);range.setEnd(node,offset+word.end);
     for(const rect of range.getClientRects())if(e.clientX>=rect.left&&e.clientX<=rect.right&&e.clientY>=rect.top-2&&e.clientY<=rect.bottom+2)return {...word,start:base+word.start,end:base+word.end,line:i};
    }
   }
   base+=lines[i].length+1;
  }
  return null;
 }
 wordMenu(e,surface){
  e.preventDefault();this.close();if(!this.canEdit())return;
  const word=this.wordAtPoint(e,surface);if(!word||word.word.length>80)return;
  window.lyricStash?.prepareMenu(null);this.lookupWord=word.word;this.wordOrigin={surface,id:(this.editors[surface]?this.editings[surface]:this.reading).id,start:word.start,end:word.end,line:word.line};
  this.editors[surface]?.setSelection(word.start,word.end);
  document.getElementById('rhymeWord').textContent='“'+word.word+'”';
  const r=this.article.getBoundingClientRect();this.position(this.menu,e.clientX||r.left+35,e.clientY||r.top+35);
  document.getElementById('lookupInside').focus({preventScroll:true});
 }
 openEditorWord(info,surface='editor'){
  const note=this.editings[surface];this.close();if(!this.canEdit()||!note)return;this.lookupWord=info.word;this.wordOrigin={surface,id:note.id,start:info.start,end:info.end,line:info.line,selection:{surface,id:note.id,...info.range}};
  const stash=window.lyricStash?.prepareMenu(info,note,surface);if(!info.word&&!stash)return;
  document.getElementById('rhymeWord').textContent='“'+info.word+'”';this.position(this.menu,info.x,info.y);document.getElementById(stash?'stashPassage':'lookupInside').focus({preventScroll:true});
 }
}
