const test=require('node:test');
const assert=require('node:assert/strict');
const SpaceGesture=require('../../src/windows/ui/space-gesture.js');
function setup(){
 let now=0,nextId=0;const timers=new Map(),events=[];
 const gesture=new SpaceGesture({tap:()=>events.push('play'),hold:()=>events.push('record'),release:()=>events.push('save'),now:()=>now,schedule:(fn,ms)=>{timers.set(++nextId,{fn,at:now+ms});return nextId;},clear:id=>timers.delete(id)});
 return {gesture,events,advance(ms,run=true){now+=ms;if(run)for(const [id,t] of timers)if(t.at<=now){timers.delete(id);t.fn();}}};
}
test('quick Space tap toggles song without creating a take',()=>{const s=setup();s.gesture.press();s.advance(60);s.gesture.lift();s.advance(500);assert.deepEqual(s.events,['play']);});
test('slightly longer taps stay playback-only throughout the grace period',()=>{for(const duration of [180,250,299]){const s=setup();s.gesture.press();s.advance(duration);s.gesture.lift();s.advance(1000);assert.deepEqual(s.events,['play'],`${duration} ms must not record`);}});
test('holding for 300 ms and keyboard repeat produce one capture and one save',()=>{const s=setup();s.gesture.press();s.advance(299);assert.deepEqual(s.events,[]);s.advance(1);assert.deepEqual(s.events,['record']);for(let i=0;i<8;i++)s.gesture.press();s.advance(2000);s.gesture.lift();s.gesture.lift();assert.deepEqual(s.events,['record','save']);});
test('losing focus before hold threshold creates neither take nor playback',()=>{const s=setup();s.gesture.press();s.advance(40);s.gesture.cancel();s.advance(1000);s.gesture.lift();assert.deepEqual(s.events,[]);});
test('late UI timer still classifies a deliberate hold correctly',()=>{const s=setup();s.gesture.press();s.advance(400,false);s.gesture.lift();s.advance(1000);assert.deepEqual(s.events,['record','save']);});
test('successive taps and takes remain independent',()=>{const s=setup();s.gesture.press();s.advance(30);s.gesture.lift();s.gesture.press();s.advance(900);s.gesture.lift();s.gesture.press();s.advance(45);s.gesture.lift();assert.deepEqual(s.events,['play','record','save','play']);});
test('cancelling a hold prevents a stray save on later key release',()=>{const s=setup();s.gesture.press();s.advance(300);s.gesture.cancel();s.gesture.lift();assert.deepEqual(s.events,['record']);});
test('browser timer APIs are not called with the gesture as their receiver',()=>{
 const vm=require('node:vm'),fs=require('node:fs'),events=[];let scheduled;
 const context={module:{exports:{}},performance:{now:()=>0},setTimeout:function(fn){'use strict';assert.equal(this,undefined);scheduled=fn;return 1;},clearTimeout:function(){'use strict';assert.equal(this,undefined);}};
 vm.runInNewContext(fs.readFileSync(require.resolve('../../src/windows/ui/space-gesture.js'),'utf8'),context);
 const gesture=new context.module.exports({tap:()=>events.push('play'),hold:()=>events.push('record'),release:()=>events.push('save')});
 gesture.press();scheduled();gesture.lift();assert.deepEqual(events,['record','save']);
});
