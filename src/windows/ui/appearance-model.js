'use strict';
const AppearanceModel=(()=>{
 const themes=[
  {id:'charcoal',name:'Studio Charcoal',description:'Neutral blacks · silver & sage',wave:'solid',swatches:['#121314','#a6c7b4','#d5dddf']},
  {id:'midnight',name:'Midnight Blue',description:'Deep navy · ice-blue bars',wave:'bars',swatches:['#101726','#78c7f4','#c6e9fc']},
  {id:'neon',name:'Neon Violet',description:'Dark plum · luminous outlines',wave:'outline',swatches:['#191122','#d1a2ff','#72e2df']},
  {id:'forest',name:'Forest Green',description:'Pine shadows · fresh green waves',wave:'solid',swatches:['#111b17','#93d6ad','#d7ebd8']},
  {id:'amber',name:'Amber Tape',description:'Warm charcoal · amber bars',wave:'bars',swatches:['#211a14','#edbd72','#f4dec0']},
  {id:'paper',name:'Paper White',description:'Warm white · ink-blue waves',wave:'solid',swatches:['#f4f3ef','#365f89','#273548']},
  {id:'colony-vanguard',name:'Colony Vanguard',description:'Armor white · core blue · beam red',wave:'bars',glow:true,swatches:['#090D14','#F4F6FA','#246BFD','#FF4057','#FFD84D'],spectrum:['#FF4057','#FFD84D','#F4F6FA','#246BFD','#36DDFF']},
  {id:'crimson-ace',name:'Crimson Ace',description:'Crimson armor · hot orange · gold',wave:'solid',glow:true,swatches:['#17181D','#64182A','#E82F48','#FF7043','#F5C451'],spectrum:['#64182A','#E82F48','#FF7043','#F5C451','#FFF3D6']},
  {id:'verdant-siege',name:'Verdant Siege',description:'Tactical black · reactor lime · warning pink',wave:'bars',swatches:['#080C0A','#315C42','#9CDD65','#FF4E91','#A7B1AA'],spectrum:['#FF4E91','#315C42','#9CDD65','#A7B1AA','#E8FFF0']},
  {id:'psycho-prism',name:'Psycho Prism',description:'Magenta frame · violet · plasma cyan',wave:'outline',glow:true,swatches:['#0B0716','#FF2E9A','#8155FF','#36DDFF','#5BFFC0'],spectrum:['#FF2E9A','#FF4057','#8155FF','#36DDFF','#5BFFC0']},
  {id:'celestial-wing',name:'Celestial Wing',description:'Deep navy · pearl · celestial blue',wave:'solid',glow:true,swatches:['#071321','#F6F3EA','#3978FF','#25D6C5','#FFB51B'],spectrum:['#FFB51B','#F6F3EA','#3978FF','#25D6C5','#B5FFF8']}
 ];
 const waveforms=['theme','solid','bars','outline'];
 function resolve(settings={}){const theme=themes.find(t=>t.id===settings.theme)??themes[0];const waveform=waveforms.includes(settings.waveform)?settings.waveform:'theme';return {theme,waveform,style:waveform==='theme'?theme.wave:waveform};}
 class DeviceDraft {
  constructor(){this.inputId='';this.outputId='';this.dirty=false;}
  reset(settings={}){this.inputId=settings.inputId??'';this.outputId=settings.outputId??'';this.dirty=false;}
  sync(settings={}){if(!this.dirty)this.reset(settings);}
  choose(key,id){if(key!=='inputId'&&key!=='outputId')return;this[key]=id;this.dirty=true;}
  valid(devices={}){return !!devices.inputs?.some(d=>d.id===this.inputId)&&!!devices.outputs?.some(d=>d.id===this.outputId);}
  values(){return {inputId:this.inputId,outputId:this.outputId};}
 }
 return {themes,waveforms,resolve,DeviceDraft};
})();
if(typeof module!=='undefined')module.exports=AppearanceModel;else window.AppearanceModel=AppearanceModel;
