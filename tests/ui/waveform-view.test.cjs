'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const WaveformView=require('../../src/windows/ui/waveform-view.js');

test('RMS detail distinguishes equal peaks and weights cropped bins by duration',()=>{
 const rms=Float32Array.of(0,1,0,1),source=rms.slice();
 const combined=WaveformView.energyEnvelope(rms,0,1,2);
 assert.ok(combined.every(x=>Math.abs(x-Math.SQRT1_2)<1e-6));
 assert.ok(Math.abs(WaveformView.energyEnvelope(rms,.125,.5,1)[0]-Math.sqrt(2/3))<1e-6);
 assert.deepEqual([...WaveformView.energyEnvelope(rms,0,.5,4)],[0,0,1,1]);
 assert.deepEqual(rms,source);
});

test('frequency colours preserve Serato-style bass, mid and treble meaning',()=>{
 const encoded=Buffer.from([255,20,10,255,220,15,20,255,25,210,35,255]).toString('base64');
 const colours=WaveformView.colourEnvelope(encoded,0,1,4);
 assert.ok(colours[0]>colours[1]&&colours[0]>colours[2],'bass is red');
 assert.ok(colours[3]>200&&colours[4]>170&&colours[5]<80,'bass plus mids becomes orange/yellow');
 assert.ok(colours[7]>colours[6]&&colours[7]>colours[8],'mids are green');
 assert.ok(colours[11]>colours[9]&&colours[11]>colours[10],'treble is blue');
});

test('custom frequency stops separate bass-heavy colours and retain the high endpoint',()=>{
 const palette=[[30,60,240],[0,255,100],[255,10,80]],stops=[0,.125,1];
 const bands=[255,0,0,255,85,0,0,0,255];
 assert.deepEqual([0,1,2].map(i=>WaveformView.heatRgb(bands,i,palette,stops)),palette);
 assert.deepEqual(WaveformView.heatRgb([0,0,0],0,palette,stops),[0,0,0]);
});

test('cropped colour envelopes stay aligned to the same waveform interval',()=>{
 const encoded=Buffer.from([255,0,0,0,255,0,0,0,255]).toString('base64');
 const cropped=WaveformView.colourEnvelope(encoded,1/3,1,2);
 assert.deepEqual([...cropped],[0,255,0,0,0,255]);
});

test('rendering is device-pixel sharp and unchanged static waveforms are cached',()=>{
 let clears=0;const context={setTransform(){},clearRect(){clears++;},save(){},restore(){},beginPath(){},moveTo(){},lineTo(){},stroke(){},roundRect(){},fill(){}};
 const canvas={width:0,height:0,getBoundingClientRect:()=>({width:100.25,height:40}),getContext:()=>context},peaks=Float32Array.from([.1,.6,1,.4]);
 assert.equal(WaveformView.render(canvas,peaks,0,1,{style:'bars',ratio:2}),true);
 assert.equal(canvas.width,201);assert.equal(canvas.height,80);assert.equal(clears,1);
 assert.equal(WaveformView.render(canvas,peaks,0,1,{style:'bars',ratio:2}),false);assert.equal(clears,1,'static waveform is not repainted');
 assert.equal(WaveformView.render(canvas,peaks,.1,1,{style:'bars',ratio:2}),true);assert.equal(clears,2,'changing the visible range repaints');
 WaveformView.invalidate(canvas);assert.equal(WaveformView.render(canvas,peaks,.1,1,{style:'bars',ratio:2}),true);assert.equal(clears,3);
});
