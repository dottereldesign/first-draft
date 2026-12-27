'use strict';
let appearanceDraft=null,appearanceRevision=0,appearancePending=0,appearanceKey='',deviceBusy=false,deviceMessage='',deviceError=false;
const deviceDraft=new AppearanceModel.DeviceDraft();
const quickPanels=[['libraryDialog','libraryButton','below-left'],['themesPopover','themesButton','below'],['devicesPopover','devicesButton','above'],['recordLyricsSettingsPopover','recordLyricsSettings','below']];
function activeAppearance(){return AppearanceModel.resolve(appearanceDraft??state?.settings);}
function positionQuickPopover(id){
 const item=quickPanels.find(p=>p[0]===id);if(!item)return;
 const panel=$(id),anchor=$(item[1]).getBoundingClientRect(),width=panel.offsetWidth,height=panel.offsetHeight,margin=12;
 panel.style.left=Math.max(margin,Math.min(innerWidth-width-margin,item[2]==='below-left'?anchor.left:anchor.right-width))+'px';
 panel.style.top=Math.max(margin,Math.min(innerHeight-height-margin,item[2]==='above'?anchor.top-height-12:anchor.bottom+12))+'px';
}
function closeQuickPopovers(){for(const [id] of quickPanels)if($(id).matches(':popover-open'))$(id).hidePopover();}
for(const [id,trigger] of quickPanels){
 // Let the trigger toggle once; outside dismissal is handled below, after activation.
 $(id).addEventListener('beforetoggle',e=>{
  if(e.newState!=='open')return;
  if(transport.recording||held){e.preventDefault();return;}
  cancelRecordingGesture();lyricUI.close();closeTakeMenu();closeQuickPopovers();
  if(id==='devicesPopover')beginDeviceChoice();
  if(id==='libraryDialog')flushWriting();
 });
 $(id).addEventListener('toggle',e=>{
  $(trigger).setAttribute('aria-expanded',String(e.newState==='open'));
  if(e.newState==='open'){
   positionQuickPopover(id);
   $(id).querySelector(id==='themesPopover'?'[aria-checked=true]':id==='libraryDialog'?'.projectItem, #importButton':'select')?.focus({preventScroll:true});
  }
 });
 $(id).querySelector('[data-popover-close]').onclick=()=>{$(id).hidePopover();$(trigger).focus({preventScroll:true});};
 $(id).addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();$(id).hidePopover();$(trigger).focus({preventScroll:true});}});
}
document.addEventListener('click',e=>{
 for(const [id,trigger] of quickPanels){
  const panel=$(id);if(panel.matches(':popover-open')&&!panel.contains(e.target)&&!$(trigger).contains(e.target))panel.hidePopover();
 }
});
document.addEventListener('keydown',e=>{
 if(e.key!=='Escape')return;
 const active=quickPanels.find(([id])=>$(id).matches(':popover-open'));
 if(active){e.preventDefault();$(active[0]).hidePopover();$(active[1]).focus({preventScroll:true});}
});
window.addEventListener('resize',()=>{for(const [id] of quickPanels)if($(id).matches(':popover-open'))positionQuickPopover(id);});
for(const theme of AppearanceModel.themes){
 const button=el('button','themeOption');button.type='button';button.dataset.theme=theme.id;button.setAttribute('role','radio');button.setAttribute('aria-checked','false');
 const swatches=el('span','themeSwatches');swatches.setAttribute('aria-hidden','true');
 for(const color of theme.swatches){const dot=el('i');dot.style.background=color;swatches.append(dot);}
 const words=el('span','themeWords');words.append(el('strong',null,theme.name),el('small',null,theme.description));
 const check=el('span','themeCheck','✓');check.setAttribute('aria-hidden','true');button.append(swatches,words,check);
 button.onclick=()=>saveAppearance({theme:theme.id});$('themeChoices').append(button);
}
$('themeChoices').onkeydown=e=>{
 if(!['ArrowUp','ArrowDown','Home','End'].includes(e.key))return;e.preventDefault();
 const options=[...$('themeChoices').querySelectorAll('button')],index=options.indexOf(document.activeElement);
 const next=e.key==='Home'?0:e.key==='End'?options.length-1:(index+(e.key==='ArrowDown'?1:-1)+options.length)%options.length;
 options[next].focus();saveAppearance({theme:options[next].dataset.theme});
};
$('waveformStyle').onchange=()=>saveAppearance({waveform:$('waveformStyle').value});
function renderAppearance(){
 const current=activeAppearance(),key=current.theme.id+'|'+current.waveform;
 document.documentElement.dataset.theme=current.theme.id;
 for(const button of $('themeChoices').querySelectorAll('button')){const selected=button.dataset.theme===current.theme.id;button.setAttribute('aria-checked',String(selected));button.tabIndex=selected?0:-1;button.querySelector('.themeCheck').style.visibility=selected?'visible':'hidden';}
 $('waveformStyle').value=current.waveform;$('themesButton').title=current.theme.name;
 if(key!==appearanceKey){appearanceKey=key;requestAnimationFrame(()=>{drawTimeline();if(state)renderWritingPlayer();if(state?.mode==='inspo')renderInspoHub();if(typeof sendRemoteState==='function')sendRemoteState(true);});}
}
async function saveAppearance(values){
 const current=activeAppearance();appearanceDraft={theme:current.theme.id,waveform:current.waveform,...values};
 const args={...appearanceDraft},revision=++appearanceRevision;appearancePending++;renderAppearance();text('appearanceStatus','Saving…');$('appearanceStatus').classList.remove('error');
 try{await request('appearance',args);if(revision===appearanceRevision)text('appearanceStatus','Saved on this computer.');}
 catch(e){if(revision===appearanceRevision){text('appearanceStatus',e.message);$('appearanceStatus').classList.add('error');}}
 finally{appearancePending--;if(revision===appearanceRevision){appearanceDraft=null;renderAppearance();}}
}
function beginDeviceChoice(){if(deviceBusy)return;deviceDraft.reset(state?.settings);deviceMessage='';deviceError=false;renderDeviceControls();}
function renderDeviceControls(){
 if(!state)return;deviceDraft.sync(state.settings);
 for(const [ids,list,chosen] of [ [['inputDevice','quickInputDevice'],state.devices?.inputs,deviceDraft.inputId],[['outputDevice','quickOutputDevice'],state.devices?.outputs,deviceDraft.outputId] ]){
  for(const id of ids){const control=$(id),signature=JSON.stringify([list,chosen]);
   if(control.dataset.options!==signature){control.replaceChildren();for(const d of list??[])control.append(option(d.id,d.name));
    if(!(list??[]).some(d=>d.id===chosen)){const unavailable=option(chosen,chosen?'Selected device unavailable':'No device selected');unavailable.disabled=true;control.append(unavailable);}
    control.value=chosen;control.dataset.options=signature;
   }
   control.disabled=deviceBusy||transport.recording||held;
  }
 }
 renderDeviceStatus();renderQuickControls();
}
function renderDeviceStatus(){
 const fallback=deviceDraft.valid(state?.devices)?'Use headphones to keep the beat out of your mic.':'Choose an available microphone and playback device to connect.';
 for(const id of ['quickDeviceStatus','settingsDeviceStatus']){text(id,deviceMessage||fallback);$(id).classList.toggle('error',deviceError);}
}
function renderQuickControls(){
 window.renderTimingDevices?.();
 for(const [,id] of quickPanels)$(id).disabled=!!transport.recording||held;
 for(const id of ['refreshDevices','quickRefreshDevices'])$(id).disabled=deviceBusy||transport.recording||held;
}
for(const [id,key] of [['inputDevice','inputId'],['quickInputDevice','inputId'],['outputDevice','outputId'],['quickOutputDevice','outputId']]){
 $(id).onchange=()=>{deviceDraft.choose(key,$(id).value);connectSelectedDevices();};
}
function connectSelectedDevices(){
 deviceMessage='';deviceError=false;
 const unchanged=deviceDraft.inputId===state.settings.inputId&&deviceDraft.outputId===state.settings.outputId;
 if(unchanged&&transport.inputReady&&transport.outputReady)deviceDraft.reset(state.settings);
 renderDeviceControls();
 const offline=transport.inputReady===false||transport.outputReady===false;
 if((deviceDraft.dirty||offline)&&deviceDraft.valid(state.devices))return changeDevices();
}
async function changeDevices(refresh=false){
 if(deviceBusy||transport.recording||held||(!refresh&&!deviceDraft.valid(state?.devices)))return false;
 deviceBusy=true;deviceError=false;deviceMessage=refresh?'Refreshing devices…':'Connecting your devices…';renderDeviceControls();
 try{
  await request(refresh?'refreshDevices':'devices',refresh?{}:deviceDraft.values());
  if(refresh)deviceMessage='';else{deviceDraft.reset(state.settings);deviceMessage='Audio devices updated.';}
  return true;
 }catch(e){
  if(!refresh)deviceDraft.reset(state.settings);
  deviceError=true;deviceMessage=e.message;return false;
 }
 finally{deviceBusy=false;renderDeviceControls();}
}
for(const id of ['refreshDevices','quickRefreshDevices'])$(id).onclick=async()=>{
 if(await changeDevices(true))await connectSelectedDevices();
};
renderAppearance();if(state)renderDeviceControls();
