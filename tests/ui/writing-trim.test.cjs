const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');

// Exercise the shipped UI handlers without a browser, audio device, or real mouse input.
function setup(){
 const nodes=new Map(),messages=[],windowEvents=new Map(),documentEvents=new Map();let receive,autoReply=true;
 function node(id){
  if(nodes.has(id))return nodes.get(id);
  const listeners=new Map();let captured=false;
  const n={style:{},dataset:{},textContent:'',value:'',hidden:false,clientWidth:1000,children:[],replaceChildren(...items){this.children=items;},append(...items){this.children.push(...items);},prepend(...items){this.children.unshift(...items);},insertBefore(item){this.children.push(item);},before(){},after(){},
   closest(selector){return selector==='.level'?node(id+'Level'):null;},
   setAttribute(){},addEventListener(type,fn){if(!listeners.has(type))listeners.set(type,new Set());listeners.get(type).add(fn);},
   removeEventListener(type,fn){listeners.get(type)?.delete(fn);},
   emit(type,event={}){if(type==='lostpointercapture')captured=false;for(const fn of [...(listeners.get(type)??[])])fn(event);},
   setPointerCapture(){captured=true;},hasPointerCapture(){return captured;},releasePointerCapture(){captured=false;n.emit('lostpointercapture');},
   parentElement:{after(){},addEventListener(){}},classList:{toggle(){},add(){},remove(){}},querySelector(){return null;}};
  n.style.setProperty=(name,value)=>{n.style[name]=value;};
  if(id==='beatGain'||id==='vocalGain')n.max=id==='beatGain'?'1.5':'2';
  nodes.set(id,n);return n;
 }
 const window={addEventListener:(type,fn)=>windowEvents.set(type,fn),chrome:{webview:{
  addEventListener:(_,fn)=>receive=fn,
  postMessage:m=>{messages.push(m);if(autoReply)receive({data:{type:'result',id:m.id}});}
 }}};
 class MarginWritingEditor{constructor(parent,callbacks){this.callbacks=callbacks;}setNote(note){node('writingText').value=note?.text??'';}getValue(){return node('writingText').value;}getSelection(){return {start:0,end:0,text:''};}setSelection(){}replaceSelection(){}focus(){}currentLine(){return 0;}setCursorLine(){}undo(){}redo(){}toggleFold(){}toggleAlternatives(){}}
 const localStorage={data:new Map(),getItem(key){return this.data.get(key)??null;},setItem(key,value){this.data.set(key,String(value));}};
 const context=vm.createContext({window,localStorage,document:{body:{append(){},classList:{contains(){return false;},toggle(){},remove(){}}},getElementById:node,createElement:tag=>node(tag+nodes.size),querySelectorAll:()=>[],addEventListener:(type,fn)=>documentEvents.set(type,fn),querySelector:()=>null},
  LyricUI:class{constructor(){this.editing=null;}close(){}renderEditor(note){this.editing=note;}renderReading(){return false;}},MarginWritingEditor,WritingDocument:require('../../src/windows/ui/writing-model.js'),LyricLines:require('../../src/windows/ui/lyrics-model.js'),SpaceGesture:require('../../src/windows/ui/space-gesture.js'),TimelineView:require('../../src/windows/ui/timeline-view.js'),
  ResizeObserver:class{observe(){}},requestAnimationFrame:fn=>fn(),setTimeout:()=>1,clearTimeout(){},performance:{now:()=>0}});

 vm.runInContext(fs.readFileSync(require.resolve('../../src/windows/ui/record-timeline.js'),'utf8'),context);
 vm.runInContext(fs.readFileSync(require.resolve('../../src/windows/ui/app.js'),'utf8'),context);
 const run=code=>vm.runInContext(code,context);
 run(`state={mode:'record',writingTakeId:'kept',writingWithBeat:true,writingLoop:true,writings:[]};
 project={id:'project',name:'Test beat',duration:10,zoom:1,viewStart:0,anchor:4,takes:[{id:'kept',name:'Take 01',start:2,duration:4,trimStart:1,trimEnd:3,peaks:[.1,.2,.3,.4]}]};
 drawTimeline=()=>{};setPlayIcon=()=>{};`);
 messages.length=0;
 return {node,messages,run,context,windowEvents,documentEvents,setAutoReply:value=>autoReply=value,receive:data=>receive({data}),reply:m=>receive({data:{type:'result',id:m.id}}),
  begin(){context.handle=node('handle');context.clip={};context.lane={clientWidth:1000};context.event={button:0,clientX:100,pointerId:1,currentTarget:context.handle,preventDefault(){},stopPropagation(){}};run("beginTrim(event,project.takes[0],'left',clip,lane)");return context.handle;}};
}

test('Write waveform, displayed interval and progress use the current trim, including after undo replaces the take',()=>{
 const s=setup(),draws=[];s.context.recordDraw=(...args)=>draws.push(args);
 s.run("drawWave=(canvas,peaks,from,to)=>recordDraw(from,to);renderWritingPlayer();transport={playing:true,playKind:'writing',playingTakeId:'kept',position:4};renderWritingProgress()");
 assert.deepEqual(draws[0],[.25,.75]);assert.match(s.node('writingTakeRange').textContent,/0:03\.00 — 0:05\.00/);
 assert.equal(s.node('writingTime').textContent,'0:01.00 / 0:02.00');assert.equal(s.node('writingProgress').style.width,'50%');
 s.run("project.takes[0]={...project.takes[0],trimStart:0,trimEnd:4};renderWritingPlayer()");
 assert.deepEqual(draws.at(-1),[0,1]);assert.match(s.node('writingTakeRange').textContent,/0:02\.00 — 0:06\.00/);
});

test('opening Studio requires no sign-in or profile request',()=>{
 const s=setup();
 assert.equal(s.run('typeof googleProfile'),'undefined');
 assert.equal(s.messages.some(m=>/^profile/i.test(m.command)),false);
});

test('ending or interrupting a trim saves once and releases its pointer capture and drag guard',()=>{
 for(const end of ['pointerup','pointercancel','lostpointercapture','blur']){
  const s=setup(),handle=s.begin();handle.emit('pointermove',{clientX:150});
  if(end==='blur')s.windowEvents.get('blur')();else handle.emit(end);
  handle.emit('pointerup');handle.emit('lostpointercapture');handle.emit('pointermove',{clientX:400});
  const saved=s.messages.filter(m=>m.command==='take');
  assert.equal(saved.length,1,end);assert.equal(saved[0].args.trimStart,1.5,end);assert.equal(saved[0].args.trimEnd,3,end);
  assert.equal(handle.hasPointerCapture(),false,end);assert.equal(s.run('trimDragging'),false,end);assert.equal(s.run('project.takes[0].trimStart'),1.5,end);
 }
});

test('switching to Write during a drag waits for the final trimmed bounds to be saved first',async()=>{
 const s=setup(),handle=s.begin();handle.emit('pointermove',{clientX:200});s.setAutoReply(false);
 const switching=s.run("switchMode('write')");
 assert.deepEqual(s.messages.map(m=>m.command),['take']);assert.equal(s.messages[0].args.trimStart,2);
 s.reply(s.messages[0]);await new Promise(resolve=>setImmediate(resolve));
 assert.deepEqual(s.messages.map(m=>m.command),['take','mode']);assert.equal(s.messages[1].args.mode,'write');
 s.reply(s.messages[1]);await switching;assert.equal(handle.hasPointerCapture(),false);
});

test('dragging a start-of-song trim follows the visible edge without moving source timing',()=>{
 const s=setup();s.run('project.anchor=0;project.takes[0].start=-.0442237;project.takes[0].trimStart=0');
 const handle=s.begin();handle.emit('pointermove',{clientX:150});handle.emit('pointerup');
 const saved=s.messages.find(m=>m.command==='take');
 assert.ok(Math.abs(saved.args.trimStart-.5442237)<1e-10);
 assert.ok(Math.abs(s.run('project.takes[0].start+project.takes[0].trimStart')-.5)<1e-10);
 assert.equal(s.run('project.takes[0].start'),-.0442237);assert.equal(s.run('project.anchor'),0);
});

test('holding during playback requests a live punch without using the stale UI position',async()=>{
 const s=setup();s.run('transport.playing=true;transport.position=6.12');
 await s.run('startRecording()');
 const begin=s.messages.find(m=>m.command==='recordBegin');assert.equal(begin.args.fromPlayback,true);
 assert.equal('position' in begin.args,false);assert.equal('anchor' in begin.args,false);
 assert.equal(s.run('project.anchor'),4); // Native capture will supply the actual audio-clock position.
});

test('holding while stopped retains anchor recording; Write mode still cannot start a take',async()=>{
 const s=setup();await s.run('startRecording()');
 assert.equal(s.messages.find(m=>m.command==='recordBegin').args.fromPlayback,false);
 const writing=setup();writing.run("state.mode='write'");await writing.run('startRecording()');
 assert.equal(writing.messages.length,0);
});

test('playback ending while lyrics save cannot silently turn a live punch into an anchor restart',async()=>{
 const s=setup();s.run('transport.playing=true;flushWriting=async()=>{transport.playing=false;}');
 await s.run('startRecording()');
 assert.equal(s.messages.find(m=>m.command==='recordBegin').args.fromPlayback,true);
});

test('release while a punch is being prepared cannot leave recording running',async()=>{
 const s=setup();let finishSave;s.context.waitForSave=()=>new Promise(resolve=>finishSave=resolve);
 s.run('transport.playing=true;flushWriting=waitForSave');const starting=s.run('startRecording()');
 s.run('endRecording()');finishSave();await starting;
 assert.equal(s.messages.filter(m=>m.command==='recordBegin').length,0);
 assert.equal(s.run('held'),false);
});

test('native live capture moves the visible retry marker to its exact anchor and exits rehearsal looping',()=>{
 const s=setup();s.run('project.loop=true;renderTakes=()=>{};renderTransport=()=>{}');
 s.receive({type:'capture',punchedIn:true,take:{id:'new-take',anchor:6.23789}});
 assert.equal(s.run('project.anchor'),6.23789);assert.equal(s.run('project.loop'),false);
 assert.equal(s.run('recordingTake.anchor'),6.23789);assert.equal(s.run('transport.recording'),true);
});

test('the Space hold remembers that playback was running when pressed, even if it ends before hold recognition',async()=>{
 const s=setup();s.run('transport.playing=true');
 s.documentEvents.get('keydown')({code:'Space',key:' ',repeat:false,preventDefault(){}});
 s.run('transport.playing=false');
 await new Promise(resolve=>setTimeout(resolve,s.run('spaceGesture.delay')+50));
 assert.equal(s.messages.find(m=>m.command==='recordBegin')?.args.fromPlayback,true);
 s.documentEvents.get('keyup')({code:'Space',key:' ',preventDefault(){}});
 assert.equal(s.messages.filter(m=>m.command==='recordEnd').length,1);
});

test('an unrelated bridge error cannot swallow Space release and leave the microphone recording',async()=>{
 const s=setup();await s.run('startRecording()');s.run('transport.recording=true');
 s.receive({type:'error',id:'wave-detail-failure',message:'Waveform unavailable'});
 assert.equal(s.run('held'),true);await s.run('endRecording()');
 assert.equal(s.messages.filter(m=>m.command==='recordEnd').length,1);
});

test('a released hold cannot come back to life when a second hold starts during a slow lyric save',async()=>{
 const s=setup(),saves=[];s.context.waitForSave=()=>new Promise(resolve=>saves.push(resolve));s.run('flushWriting=waitForSave');
 const first=s.run('startRecording()');await s.run('endRecording()');const second=s.run('startRecording()');
 saves[0]();await first;assert.equal(s.messages.filter(m=>m.command==='recordBegin').length,0);
 saves[1]();await second;assert.equal(s.messages.filter(m=>m.command==='recordBegin').length,1);
});

test('overlapping autosaves share one queue and save the latest draft rather than a stale snapshot',async()=>{
 const s=setup();s.setAutoReply(false);
 s.run("writingDrafts.set('a',{id:'a',text:'first'});writingDrafts.set('b',{id:'b',text:'old'});");
 const first=s.run('flushWriting()');s.run("writingDrafts.set('b',{id:'b',text:'newest'});");const second=s.run('flushWriting()');
 assert.equal(first,second);assert.equal(s.messages.length,1);
 s.reply(s.messages[0]);await new Promise(resolve=>setImmediate(resolve));
 assert.equal(s.messages.length,2);assert.equal(s.messages[1].args.text,'newest');
 s.reply(s.messages[1]);await Promise.all([first,second]);assert.equal(s.run('writingDrafts.size'),0);
});

test('a failed lyric save keeps the draft available for retry',async()=>{
 const s=setup();s.setAutoReply(false);s.run("writingDrafts.set('a',{id:'a',text:'do not lose me'});");
 const saving=s.run('flushWriting()');s.receive({type:'error',id:s.messages[0].id,message:'Disk full'});
 await assert.rejects(saving,/Disk full/);assert.equal(s.run("writingDrafts.get('a').text"),'do not lose me');
 s.setAutoReply(true);await s.run('flushWriting()');assert.equal(s.run('writingDrafts.size'),0);
});

test('closing exposes every unsaved note, including the current editor and manual syllable targets',()=>{
 const s=setup();s.run("writingId=project.writingId=recordWritingEditor.noteId='current';state.writings=[{id:'current',text:'earlier text',syllables:[9]}];writingDrafts.set('other',{id:'other',text:'another draft',syllables:[7]});");
 s.node('writingText').value='active draft';s.node('writingTitle').value='Active';s.run('lyricUI.editing={syllables:[9]}');
 const drafts=s.context.window.musicLabDrafts();assert.equal(drafts.length,2);
 assert.equal(drafts.find(d=>d.id==='other').text,'another draft');assert.equal(drafts.find(d=>d.id==='current').syllables[0],9);
});

test('native capture ending clears a failed or unfinished recording row',()=>{
 const s=setup();let renders=0;s.context.recordRender=()=>renders++;
 s.run("transport.recording=true;recordingTake={id:'unfinished'};renderTakes=recordRender;renderTransport=()=>{}");
 s.receive({type:'transport',recording:false,playing:false,position:4});assert.equal(s.run('recordingTake'),null);assert.equal(renders,1);
});

test('idle native audio ticks do not repaint hidden creative workspaces',()=>{
 const s=setup();let renders=0,meters=0;s.context.countRender=()=>renders++;s.context.countMeter=()=>meters++;
 s.run("state.mode='inspo';renderTransport=countRender;renderMeter=countMeter;transport={playing:false,recording:false,position:4,inputReady:true,outputReady:true,monitor:false}");
 s.receive({type:'transport',playing:false,recording:false,position:4,meter:.1,inputReady:true,outputReady:true,monitor:false});
 assert.equal(renders,0);assert.equal(meters,0);
 s.receive({type:'transport',playing:false,recording:false,position:4,meter:.1,inputReady:false,outputReady:true,monitor:false});
 assert.equal(renders,1);
 s.run("state.mode='record'");
 s.receive({type:'transport',playing:false,recording:false,position:4,meter:.2,inputReady:false,outputReady:true,monitor:false});
 assert.equal(renders,1);assert.equal(meters,1);
 s.receive({type:'transport',playing:true,recording:false,position:4.05,meter:.2,inputReady:false,outputReady:true,monitor:false});
 assert.equal(renders,2);
});

test('Write waveform and elapsed time exclude audio lying outside the instrumental',()=>{
 const s=setup(),draws=[];s.context.recordDraw=(...args)=>draws.push(args);
 s.run("project.takes[0]={...project.takes[0],start:-.1,duration:.5,trimStart:0,trimEnd:.5};drawWave=(canvas,peaks,from,to)=>recordDraw(from,to);renderWritingPlayer();transport={playing:true,playKind:'writing',playingTakeId:'kept',position:.2};renderWritingProgress()");
 assert.deepEqual(draws[0],[.2,1]);assert.equal(s.node('writingProgress').style.width,'50%');assert.equal(s.node('writingTime').textContent,'0:00.20 / 0:00.40');
});

test('reordering releases capture and discards an interrupted drop without duplicate commands',()=>{
 for(const ending of ['pointercancel','lostpointercapture','blur','pointerup']){
  const s=setup(),grip=s.node('grip'),row=s.node('row'),destination=s.node('destination');destination.dataset.id='target';destination.closest=()=>destination;
  s.context.grip=grip;s.context.row=row;s.context.document.elementFromPoint=()=>destination;
  s.run('wireReorder(grip,row,project.takes[0])');grip.onpointerdown({button:0,pointerId:1,preventDefault(){}});grip.emit('pointermove',{clientX:1,clientY:1});
  if(ending==='blur')s.windowEvents.get('blur')();else grip.emit(ending);
  grip.emit('pointerup');grip.emit('lostpointercapture');
  assert.equal(grip.hasPointerCapture(),false,ending);assert.equal(s.run('reorderDragging'),false,ending);
  assert.equal(s.messages.filter(m=>m.command==='reorder').length,ending==='pointerup'?1:0,ending);
 }
});

test('a delayed project patch retains its original owner instead of mutating the newly selected beat',async()=>{
 const s=setup();await s.run("patch({anchor:7},'previous-project')");
 assert.equal(s.run('project.anchor'),4);assert.equal(s.messages[0].args.projectId,'previous-project');
});

// New workflow controls use the same real request bridge and isolated event harness.
function features(){
 const s=setup();s.context.WorkflowChoices=require('../../src/windows/ui/workflow-model.js');
 vm.runInContext(fs.readFileSync(require.resolve('../../src/windows/ui/features.js'),'utf8'),s.context);
 s.run("effectsTarget={id:'kept',projectId:'project'};effectsDraft={preset:'clean',amount:.65,bypassed:false};");return s;
}
test('effects saves retain the take and project they were opened for',async()=>{
 const s=features();s.run("project.id='different'");await s.run('saveEffects({amount:.4})');
 const m=s.messages.find(m=>m.command==='effects');assert.equal(m.args.id,'kept');assert.equal(m.args.projectId,'project');assert.equal(m.args.amount,.4);
});
test('failed preset saves do not report Saved, and a retry clears the error',async()=>{
 const s=features();s.setAutoReply(false);const saving=s.run('saveEffects({amount:.8})');
 s.receive({type:'error',id:s.messages.at(-1).id,message:'Disk full'});await assert.rejects(saving,/Disk full/);
 assert.match(s.node('effectSaveStatus').textContent,/Could not save/);s.setAutoReply(true);await s.run('saveEffects({amount:.8})');assert.equal(s.node('effectSaveStatus').textContent,'Saved');
});
test('rapid preset changes send ordered snapshots with all latest settings',async()=>{
 const s=features();s.setAutoReply(false);const first=s.run("saveEffects({preset:'punchy'})"),second=s.run('saveEffects({amount:.3,bypassed:true})');
 const messages=s.messages.filter(m=>m.command==='effects');assert.equal(messages.length,2);assert.equal(messages[1].args.preset,'punchy');assert.equal(messages[1].args.amount,.3);assert.equal(messages[1].args.bypassed,true);
 s.reply(messages[0]);s.reply(messages[1]);await Promise.all([first,second]);assert.equal(s.run('effectsPending'),0);
});
test('closing effects queues the stop after any submitted preset change',async()=>{
 const s=features();const saving=s.run('saveEffects({amount:.2})');s.node('effectsDialog').emit('close');await saving;
 assert.deepEqual(s.messages.map(m=>m.command),['effects','endEffects']);
});
test('changing preview beat while paused does not issue a playback request',()=>{
 const s=features();s.node('effectBeat').checked=false;s.node('effectBeat').onchange();assert.equal(s.messages[0].command,'effectsPlayback');assert.equal(s.messages[0].args.withBeat,false);
});
test('comparison does not include or edit takes and can switch sides at the native playhead',async()=>{
 const s=features();s.node('compareSelectA').value='kept';s.node('compareSelectB').value='other';s.node('compareBeat').checked=true;s.node('compareMatch').checked=true;
 await s.run("playComparison('B')");assert.deepEqual(s.messages.map(m=>m.command),['compare']);assert.equal(s.messages[0].args.side,'B');assert.equal('position' in s.messages[0].args,false);assert.equal(s.messages[0].args.match,true);
});
test('paused comparison preferences do not start audio; closing stops only comparison',()=>{
 const s=features();s.node('compareMatch').onchange();assert.equal(s.messages.length,0);s.node('compareDialog').emit('close');assert.equal(s.messages[0].command,'endCompare');
});
test('writing duration includes the native effect tail but never exceeds the beat',()=>{
 const s=features();s.run("drawWave=()=>{};state.effectTails={kept:2};renderWritingPlayer()");assert.match(s.node('writingTakeRange').textContent,/0:03\.00 — 0:07\.00/);
 s.run("state.effectTails={kept:20};renderWritingPlayer()");assert.match(s.node('writingTakeRange').textContent,/0:03\.00 — 0:10\.00/);
});
test('Amount slider and numeric value share the same persisted control',async()=>{
 const s=features();s.node('effectAmount').value='37';s.node('effectAmount').oninput();await s.node('effectAmount').onchange();
 assert.equal(s.node('effectAmountValue').value,'37');assert.equal(s.messages.at(-1).args.amount,.37);
 s.node('effectAmountValue').value='125';s.node('effectAmountValue').onchange();assert.equal(s.messages.at(-1).args.amount,1);
});

test('Space on a focused library, theme or device trigger does not arm recording',()=>{
 for(const id of ['libraryButton','themesButton','devicesButton']){
  const s=setup(),target={closest:selector=>selector.split(',').includes('#'+id)?target:null};let prevented=false;
  s.documentEvents.get('keydown')({code:'Space',key:' ',target,repeat:false,preventDefault(){prevented=true;}});
  assert.equal(s.run('spaceGesture.phase'),'idle');assert.equal(prevented,false);assert.deepEqual(s.messages,[]);
 }
});
test('repeated section submits create only one marker while the first save is pending',async()=>{
 const s=features();s.setAutoReply(false);s.run("sectionTarget={id:'',projectId:'project'}");s.node('sectionName').value='Hook';s.node('sectionPosition').value='4';
 const first=s.node('sectionForm').onsubmit({preventDefault(){}});const second=s.node('sectionForm').onsubmit({preventDefault(){}});
 assert.equal(s.messages.filter(m=>m.command==='markerSave').length,1);s.node('sectionDialog').close=()=>{};s.reply(s.messages[0]);await Promise.all([first,second]);assert.equal(s.node('sectionSave').disabled,false);
});
test('an Amount edit is retained when switching bypass before blur, and closing commits an unfinished edit',async()=>{
 const s=features();s.node('effectAmountValue').value='35';s.node('effectAmountValue').oninput();await s.run('saveEffects({bypassed:true})');assert.equal(s.messages.at(-1).args.amount,.35);
 s.node('effectAmountValue').value='42';s.node('effectAmountValue').oninput();s.node('effectsDialog').emit('close');assert.equal(s.messages.at(-2).command,'effects');assert.equal(s.messages.at(-2).args.amount,.42);assert.equal(s.messages.at(-1).command,'endEffects');
});
test('Send to phone opens the returned QR, reports transfer progress and stops the private share',async()=>{
 const s=features(),dialog=s.node('phoneShareDialog');s.node('exportDialog').close=()=>{};dialog.showModal=()=>{dialog.open=true;};dialog.close=()=>{dialog.open=false;dialog.emit('close');};s.setAutoReply(false);
 const opening=s.node('exportPhone').onclick();const start=s.messages.at(-1);assert.equal(start.command,'phoneShare');assert.equal(start.args.projectId,'project');
 s.receive({type:'result',id:start.id,result:{url:'http://studio.test:54321/token/',qr:'data:image/png;base64,test'}});await opening;
 assert.equal(s.node('phoneShareQr').src,'data:image/png;base64,test');assert.equal(s.node('phoneShareUrl').value,'http://studio.test:54321/token/');assert.equal(dialog.open,true);
 s.run("updatePhoneShare('connected')");assert.match(s.node('phoneShareStatus').textContent,/Phone connected/);s.run("updatePhoneShare('downloaded')");assert.match(s.node('phoneShareStatus').textContent,/Downloaded/);
 s.node('phoneShareStop').onclick();assert.equal(s.messages.at(-1).command,'phoneShareStop');assert.equal(s.run('phoneShareActive'),false);
});

test('closing or hot reload cannot attach stale hidden text to the selected lyric',()=>{
 const s=setup();
 s.run("writingId='active';state.writings=[{id:'active',text:'keep this lyric'}];writingEditor.noteId='different';recordWritingEditor.noteId='different';");
 for(const mode of ['studioHome','library','inspo','write','record']){
  s.run("state.mode='"+mode+"'");assert.equal(s.context.window.musicLabDrafts().length,0);
 }
 s.run("recordWritingEditor.noteId='active';project.writingId=null");
 assert.equal(s.context.window.musicLabDrafts().length,0,'a project without a linked lyric has no active draft');
 s.run("project.writingId='active';writingDrafts.set('active',{id:'active',text:'newest pending edit'})");
 assert.equal(s.context.window.musicLabDrafts()[0].text,'newest pending edit','the pending draft wins over stale editor state');
});

test('a transport update for the last take cannot cancel a fast second hold',async()=>{
 const s=setup();
 s.run("renderTakes=()=>{};renderTransport=()=>{};transport.recording=true;transport.playing=true;activeCaptureAttempt=1;recordingAttempt=2;savingTake=2");
 await s.run('startRecording()');
 assert.equal(s.messages[0].args.retry,true);
 assert.equal(s.messages[0].args.fromPlayback,false);
 s.receive({type:'transport',recording:false,playing:false,position:4});
 assert.equal(s.run('held'),true);
 s.receive({type:'capture',attempt:3,take:{id:'second',anchor:4}});
 await s.run('endRecording()');
 assert.equal(s.messages.filter(m=>m.command==='recordEnd').length,1);
});
test('loss of the microphone ends the matching gesture and can be retried',async()=>{
 const s=setup();s.run("renderTakes=()=>{};renderTransport=()=>{}");
 await s.run('startRecording()');s.receive({type:'capture',attempt:1,take:{id:'first',anchor:4}});
 s.receive({type:'transport',recording:false,playing:false,inputReady:false,position:4});
 assert.equal(s.run('held'),false);
 await s.run('startRecording()');assert.equal(s.messages.length,1,'do not arm a disconnected mic');
 s.run('transport.inputReady=true');await s.run('startRecording()');assert.equal(s.messages[1].command,'recordBegin');
});


test('live Space waits for a hold with a matching, cancellable memory-only punch',async()=>{
 const s=setup();
 s.run('transport.playing=transport.inputReady=transport.outputReady=true;state.settings={recordHoldMs:120}');
 const key={code:'Space',key:' ',repeat:false,preventDefault(){}};
 const down=()=>s.documentEvents.get('keydown')(key),up=()=>s.documentEvents.get('keyup')(key);
 down();assert.equal(s.messages[0].command,'preparePunch');const token=s.messages[0].args.token;
 up();assert.equal(s.messages.find(m=>m.command==='cancelPunch').args.token,token);
 assert.equal(s.messages.some(m=>m.command==='recordBegin'),false);
 down();await new Promise(resolve=>setTimeout(resolve,180));
 const next=s.messages.filter(m=>m.command==='preparePunch').at(-1).args.token;
 assert.ok(next>token);
 assert.equal(s.messages.find(m=>m.command==='recordBegin').args.pressToken,next);
 up();assert.equal(s.messages.filter(m=>m.command==='recordEnd').length,1);
});

test('a focus change during hold recognition cancels provisional audio without a recording',()=>{
 const s=setup();s.run('transport.playing=transport.inputReady=transport.outputReady=true');
 s.documentEvents.get('keydown')({code:'Space',key:' ',repeat:false,preventDefault(){}});
 s.windowEvents.get('blur')();
 assert.deepEqual(s.messages.filter(m=>m.command.endsWith('Punch')).map(m=>m.command),['preparePunch','cancelPunch']);
 assert.equal(s.run('punchToken'),0);
 assert.equal(s.messages.some(m=>m.command==='recordBegin'),false);
});
