const test=require('node:test'),assert=require('node:assert/strict');
const Appearance=require('../../src/windows/ui/appearance-model.js'),Waveform=require('../../src/windows/ui/waveform-view.js');
test('older or unknown appearance settings fall back to the original dark theme',()=>{
 for(const settings of [{},{theme:'unknown',waveform:'unknown'}]){const r=Appearance.resolve(settings);assert.equal(r.theme.id,'charcoal');assert.equal(r.style,'solid');}
});
test('all themes have unique names and a working waveform default',()=>{
 assert.equal(Appearance.themes.length,11);assert.equal(new Set(Appearance.themes.map(t=>t.name)).size,11);
 for(const t of Appearance.themes)assert.ok(['solid','bars','outline'].includes(Appearance.resolve({theme:t.id,waveform:'theme'}).style));
 assert.equal(Appearance.resolve({theme:'neon',waveform:'bars'}).style,'bars');
});
test('five suit themes expose complete frequency palettes',()=>{
 const ids=['colony-vanguard','crimson-ace','verdant-siege','psycho-prism','celestial-wing'];
 for(const id of ids){const theme=Appearance.themes.find(item=>item.id===id);assert.ok(theme);assert.equal(theme.swatches.length,5);assert.equal(theme.spectrum.length,5);assert.ok(theme.spectrum.every(value=>/^#[0-9a-f]{6}$/i.test(value)));}
 const palette=Appearance.themes.find(item=>item.id==='psycho-prism').spectrum;
 const low=Waveform.heatRgb(Uint8ClampedArray.from([255,0,0]),0,palette),mid=Waveform.heatRgb(Uint8ClampedArray.from([0,255,0]),0,palette),high=Waveform.heatRgb(Uint8ClampedArray.from([0,0,255]),0,palette);
 assert.notDeepEqual(low,mid);assert.notDeepEqual(mid,high);assert.notDeepEqual(low,high);
});
test('refreshing devices preserves pending microphone and playback choices',()=>{
 const d=new Appearance.DeviceDraft();d.reset({inputId:'old-mic',outputId:'old-out'});d.choose('inputId','new-mic');d.choose('outputId','new-out');d.sync({inputId:'old-mic',outputId:'old-out'});
 assert.deepEqual(d.values(),{inputId:'new-mic',outputId:'new-out'});assert.equal(d.dirty,true);
});
test('disconnected device choices stay visible but cannot be applied',()=>{
 const d=new Appearance.DeviceDraft();d.reset({inputId:'mic',outputId:'out'});
 assert.equal(d.valid({inputs:[{id:'mic'}],outputs:[{id:'out'}]}),true);
 assert.equal(d.valid({inputs:[],outputs:[{id:'out'}]}),false);assert.equal(d.inputId,'mic');
});
test('opening a fresh device picker uses the actual saved selection',()=>{
 const d=new Appearance.DeviceDraft();d.choose('inputId','discarded');d.reset({inputId:'saved',outputId:'speaker'});assert.equal(d.dirty,false);assert.equal(d.inputId,'saved');
});
test('waveform buckets retain brief transients instead of averaging them away',()=>{
 assert.deepEqual([...Waveform.envelope([0,0,1,0,0,0,0,0],0,1,2)],[1,0]);
});
test('waveform crops exclude removed audio and keep effect-tail space silent',()=>{
 assert.deepEqual([...Waveform.envelope([1,0,0,1],.25,.75,2)],[0,0]);
 assert.deepEqual([...Waveform.envelope([.5,.5],0,2,4)],[.5,.5,0,0]);
});
test('empty, invalid and clipped peaks cannot produce invalid drawing coordinates',()=>{
 assert.deepEqual([...Waveform.envelope([],0,1,3)],[0,0,0]);
 assert.deepEqual([...Waveform.envelope([NaN,Infinity,-2,0],0,1,4)],[0,0,1,0]);
 assert.ok([...Waveform.envelope([1],NaN,1,4)].every(v=>v===0));
});
test('all waveform styles preserve source peaks and render within the canvas',()=>{
 const peaks=Object.freeze([0,.1,.8,1,.2,0]),calls=[];
 const ctx=new Proxy({save(){},restore(){},clearRect(){},beginPath(){},closePath(){},fill(){},stroke(){}},{get(target,key){return target[key]??((...args)=>calls.push([key,...args]));}});
 const canvas={width:0,height:0,getBoundingClientRect:()=>({width:240,height:50}),getContext:()=>ctx};
 for(const style of ['solid','bars','outline']){Waveform.render(canvas,peaks,0,1,{style,ratio:2});assert.equal(canvas.width,480);assert.equal(canvas.height,100);}
 assert.ok(calls.flatMap(c=>c.slice(1)).every(Number.isFinite));assert.deepEqual(peaks,[0,.1,.8,1,.2,0]);
});
