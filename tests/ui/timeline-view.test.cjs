const test=require('node:test');
const assert=require('node:assert/strict');
const {zoomAt,followView,MotionClock,clipRange,rulerTime,timeAt,trimValue}=require('../../src/windows/ui/timeline-view.js');
test('waveform clicks map to song time at any zoom, including cropped recordings and overview',()=>{
 assert.equal(timeAt(500,200,800,18,2),18.75);
 assert.equal(timeAt(600,200,800,0,180),90);
 assert.equal(timeAt(100,200,800,18,2),18);
 assert.equal(timeAt(1200,200,800,18,2),20);
});
test('zoom keeps the time under the mouse fixed, independently of the recording anchor',()=>{
 for(const fraction of [.1,.35,.9]){const next=zoomAt(180,4,30,16,fraction);assert.ok(Math.abs(30+fraction*45-(next.viewStart+fraction*180/next.zoom))<1e-10);}
 const forward=zoomAt(180,4,30,8,.4),back=zoomAt(180,forward.zoom,forward.viewStart,4,.4);assert.ok(Math.abs(back.viewStart-30)<1e-10);
});
test('zoom limits and song boundaries never expose time outside the instrumental',()=>{
 assert.deepEqual(zoomAt(180,8,0,.1,.1),{zoom:1,viewStart:0});
 const end=zoomAt(180,8,157.5,4,1);assert.equal(end.viewStart,135);
 assert.equal(zoomAt(180,64,30,10000,.4).zoom,128);
});

test('follow centres the playhead at every zoom, including seeks and both song edges',()=>{
 for(const zoom of [1,1.47,16,128])for(const position of [0,.1,16,51,103]){
  const v=followView(103,zoom,position);
  assert.equal(v.duration,103/zoom);
  assert.ok(Math.abs(timeAt(600,200,800,v.start,v.duration)-position)<1e-9);
 }
});
test('display clock interpolates between samples, freezes on stalls and snaps to loop and source changes',()=>{
 const c=new MotionClock();c.sample(10,0,'song');assert.equal(c.at(25),10.025);
 c.sample(10.04,50,'song');assert.ok(c.at(50)>10.04&&c.at(50)<10.05);
 assert.equal(c.at(500),c.at(175));c.sample(2,550,'song');assert.equal(c.at(550),2);
 c.sample(2.02,600,'take');assert.equal(c.at(600),2.02);
 c.reset();c.sample(2.04,650,'take');assert.equal(c.at(650),2.04);
});
test('only visible audio is drawn and cropped viewport edges are not trim handles',()=>{
 const middle=clipRange(16,24,18,2);assert.equal(middle.left,0);assert.equal(middle.width,100);assert.equal(middle.leftHandle,false);assert.equal(middle.rightHandle,false);
 const edge=clipRange(16,24,15,2);assert.equal(edge.left,50);assert.equal(edge.width,50);assert.equal(edge.leftHandle,true);assert.equal(edge.rightHandle,false);
 assert.equal(clipRange(16,24,25,2).visible,false);
});
test('a recording extending slightly before zero still has a left trim handle at the song start',()=>{
 for(const start of [0,-.0442237])for(const span of [103,1]){
  const range=clipRange(start,2.9,0,span,103);
  assert.equal(range.visible,true);assert.equal(range.start,0);assert.equal(range.left,0);assert.equal(range.leftHandle,true);
 }
 assert.equal(clipRange(-.0442237,2.9,.5,1,103).leftHandle,false,'a genuine off-screen edge stays hidden when panned away');
});
test('the end of the instrumental remains trimmable without adding handles at cropped zoom boundaries',()=>{
 const end=clipRange(8,10.04,8,2,10);assert.equal(end.end,10);assert.equal(end.rightHandle,true);
 assert.equal(clipRange(8,10.04,8,1,10).rightHandle,false);
 assert.equal(clipRange(-1,-.01,0,10,10).visible,false);
 assert.equal(clipRange(10.01,11,0,10,10).visible,false);
});
test('trim adjustments begin at the visible song boundary and keep some audible audio',()=>{
 const take={start:-.0442237,duration:2,trimStart:0,trimEnd:2};
 assert.ok(Math.abs(take.start+trimValue(take,'left',.01,10)-.01)<1e-10,'the first keyboard step trims 10 ms from the audible start');
 assert.equal(trimValue(take,'left',-1,10),0,'dragging back can restore the original source trim');
 const tail={start:9,duration:2,trimStart:0,trimEnd:2};
 assert.ok(Math.abs(tail.start+trimValue(tail,'right',-.1,10)-9.9)<1e-10);
 assert.ok(Math.abs(tail.start+trimValue(tail,'left',10,10)-9.995)<1e-10,'cannot trim the whole audible section away');
 assert.ok(Math.abs(trimValue(take,'right',-10,10)+take.start-.005)<1e-10);
});
test('close zoom exposes milliseconds and rounded minute transitions remain correct',()=>{
 assert.equal(rulerTime(16.125,.8),'0:16.125');assert.equal(rulerTime(59.9998,.8),'1:00.000');assert.equal(rulerTime(16.12,10),'0:16.12');
});
