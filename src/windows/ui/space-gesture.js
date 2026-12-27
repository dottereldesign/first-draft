'use strict';
// A tap must never create a tiny take; a hold starts and ends once, even after key repeat.
class SpaceGesture {
 constructor({tap,hold,release,cancelled=()=>{},delay=300,now=()=>performance.now(),schedule=(fn,ms)=>setTimeout(fn,ms),clear=id=>clearTimeout(id)}) {
  Object.assign(this,{tap,hold,release,cancelled,delay,now,schedule,clear});this.phase='idle';this.timer=null;
 }
 press() {
  if(this.phase!=='idle')return;
  this.phase='pending';this.started=this.now();
  this.timer=this.schedule(()=>{if(this.phase==='pending'){this.phase='holding';this.hold();}},this.delay);
 }
 lift() {
  const phase=this.phase;if(phase==='idle')return;
  this.clear(this.timer);this.phase='idle';
  if(phase==='holding')this.release();
  else if(this.now()-this.started>=this.delay){this.hold();this.release();}
  else this.tap();
 }
 cancel() {this.clear(this.timer);this.phase='idle';this.cancelled();}
}
if(typeof module!=='undefined')module.exports=SpaceGesture;else window.SpaceGesture=SpaceGesture;
