const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const W=require('../../src/windows/ui/writing-model.js');
const L=require('../../src/windows/ui/lyrics-model.js');

test('slash commands create readable section headers with useful defaults',()=>{
 assert.equal(W.slash('/verse',''),'# Verse 1 [16 bars]');
 assert.equal(W.slash('/verse','# Verse 1 [16 bars]'),'# Verse 2 [16 bars]');
 assert.equal(W.slash('/hook 4',''),'# Hook [4 bars]');
 assert.deepEqual(W.parseSection('# Pre Hook [8 bars]'),{type:'Pre Hook',title:'Pre Hook',number:null,bars:8});
});

test('sections insert, duplicate, reorder and delete as complete lyric blocks',()=>{
 let value=W.insertSection('loose line',[{}],0,'Verse');
 assert.equal(value.text,'# Verse 1 [16 bars]\n\nloose line');
 value=W.insertSection(value.text,value.lines,3,'Hook');
 const hook=W.sectionRange(value.text,3);assert.deepEqual(hook,{start:3,end:5});
 value=W.edit(value.text,value.lines,0,'section-duplicate');
 assert.equal(W.split(value.text).filter(x=>x==='# Verse 1 [16 bars]').length,2);
 const ids=value.lines.map(x=>x.id);assert.equal(new Set(ids).size,ids.length);
 value=W.edit(value.text,value.lines,3,'section-down');assert.ok(value.text.indexOf('# Hook')<value.text.lastIndexOf('# Verse'));
 value=W.edit(value.text,value.lines,W.split(value.text).findIndex(x=>x.startsWith('# Hook')),'section-delete');assert.equal(value.text.includes('# Hook'),false);
});

test('line actions preserve metadata and keep alternatives independent when duplicating',()=>{
 const text='# Verse 1 [16 bars]\npressure close\nsecond line',lines=W.normalizeMeta(text,[{},{syllables:12,rhymeGroup:'A',finished:true,alternatives:['pressure froze']},{syllables:8}]);
 const duplicate=W.edit(text,lines,1,'duplicate');assert.equal(W.split(duplicate.text)[2],'pressure close');assert.notEqual(duplicate.lines[1].id,duplicate.lines[2].id);assert.deepEqual(duplicate.lines[2].alternatives,['pressure froze']);
 duplicate.lines[2].alternatives.push('new choice');assert.deepEqual(duplicate.lines[1].alternatives,['pressure froze']);
 const moved=W.edit(duplicate.text,duplicate.lines,2,'down');assert.equal(moved.lines[3].syllables,12);
 const removed=W.edit(moved.text,moved.lines,3,'delete');assert.equal(W.split(removed.text).includes('pressure close'),true);
});

test('line reconciliation retains structured details when words change or a new line is inserted',()=>{
 const before='glow\nflow',details=L.lineData(before,[8,9],[{id:'a',rhymeGroup:'A',alternatives:['show']},{id:'b',finished:true}]);
 const edited=L.reconcileLines(before,'new glow\nflow',details,[8,9]);assert.equal(edited[0].id,'a');assert.equal(edited[0].rhymeGroup,'A');assert.deepEqual(edited[0].alternatives,['show']);assert.equal(edited[1].finished,true);
 const inserted=L.reconcileLines('new glow\nflow','intro\nnew glow\nflow',edited,[]);assert.equal(inserted[1].id,'a');assert.equal(inserted[2].id,'b');
});

test('rhyme families join perfect and near matches in either direction and omit single lines',()=>{
 const words=['glow','flow','home','stone','alone'];
 const results=[{perfect:[],near:[]},{perfect:[{word:'glow'}],near:[]},{perfect:[{word:'stone'}],near:[]},{perfect:[],near:[]},{perfect:[],near:[]}];
 assert.deepEqual(W.rhymeFamilies(words,results),[['glow','flow'],['home','stone']]);
});

test('rhyme results are ordered from one syllable upward with unknown counts last',()=>{
 const sorted=W.sortRhymes([
  {word:'underground',syllables:3},
  {word:'flow',syllables:1},
  {word:'tomorrow',syllables:3},
  {word:'glowing',syllables:2},
  {word:'echo'},
  {word:'show',syllables:1}
 ]);
 assert.deepEqual(sorted.map(item=>[item.word,item.syllables]),[
  ['flow',1],['show',1],['glowing',2],['tomorrow',3],['underground',3],['echo',null]
 ]);
});

test('Record ships the full lyric editor, save dock, appearance controls and rhyme modal',()=>{
 const root=path.join(__dirname,'../../src/windows'),html=fs.readFileSync(path.join(root,'ui','index.html'),'utf8'),app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),css=fs.readFileSync(path.join(root,'ui','style.css'),'utf8');
 assert.match(html,/id="recordWritingSurface"/);assert.match(html,/id="recordLyricsSave"/);assert.match(html,/id="recordRhymeDialog"/);
 assert.equal((html.match(/<option value="(?:system|georgia|arial|calibri|cambria|consolas|courier|times|trebuchet|verdana)">/g)||[]).length,10);
 assert.match(app,/setTimeout\(\(\)=>flushWriting\(\)\.catch\(\(\)=>\{\}\),1200\)/);assert.match(app,/scheduleWritingSafetySave/);assert.match(app,/WritingDocument\.sortRhymes/);
 assert.match(css,/\.recordSaveDock\{[^}]*padding:8px/);assert.match(css,/\.recordLyricsSave\{[^}]*width:100%[^}]*border-radius/);assert.match(css,/\.lyricPaper\.ruled/);assert.match(css,/\.lyricPaper\.margin-guide/);
});

test('lyric rules track editor metrics and the gutter keeps only syllable targets',()=>{
 const root=path.join(__dirname,'../../src/windows'),source=fs.readFileSync(path.join(root,'ui','writing-editor-source.js'),'utf8'),app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),css=fs.readFileSync(path.join(root,'ui','style.css'),'utf8');
 assert.match(source,/row\.append\(count\)/);assert.doesNotMatch(source,/writerLineNumber|writerLinePlay|writerLineState/);
 assert.match(source,/left:coords\.left/);assert.match(source,/right:coords\.right/);
 assert.match(app,/row=size\*settings\.writingLineHeight/);assert.match(app,/--lyric-row/);assert.match(app,/--lyric-rule-offset/);
 const ruledLayers=[...css.matchAll(/\.lyricPaper\.ruled[^,{]*\{[^}]*background-image\s*:repeating-linear-gradient/g)];
 assert.equal(ruledLayers.length,1,'ruled lyrics must have one background layer so rules do not double');
 assert.match(css,/\.lyricPaper\.ruled \.cm-scroller\{[^}]*var\(--lyric-rule-offset/,'ruled background belongs to the scrolling editor and follows its dynamic offset');
 assert.match(css,/\.lyricPaper\.ruled \.cm-scroller/);assert.match(css,/background-attachment:local/);assert.match(css,/var\(--lyric-row/);
});

test('line actions sit over the hovered text and Record has a persistent accessible split',()=>{
 const root=path.join(__dirname,'../../src/windows'),app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),css=fs.readFileSync(path.join(root,'ui','style.css'),'utf8'),models=fs.readFileSync(path.join(root,'Library/Models.cs'),'utf8'),native=fs.readFileSync(path.join(root,'Shell/MainWindow.cs'),'utf8');
 assert.match(app,/Math\.min\(info\.left\?\?/);assert.match(app,/\(info\.top\?\?paper\.top\)-height-6/);
 assert.match(app,/recordSplitHandle\.setAttribute\('role','separator'\)/);assert.match(app,/onpointermove/);assert.match(app,/ArrowLeft','ArrowRight','Home','End/);
 assert.match(css,/#recordWorkspace\{--record-lyrics-width:480px;grid-template-columns:minmax\(0,1fr\) 8px/);assert.match(models,/RecordLyricsWidth \{ get; set; \} = 480/);assert.match(native,/case "recordLayout"/);
});

test('writing history undoes and redoes the full writing including title and line metadata',()=>{
 const history=new W.History(),before={title:'First name',text:'cold line',lines:[{id:'a',syllables:8,rhymeGroup:null,finished:false,alternatives:[]}],syllables:[8],focus:{surface:'editor',start:4,end:4}},after={title:'Track name',text:'cold line',lines:[{id:'a',syllables:8,rhymeGroup:'A',finished:true,alternatives:['old line']}],syllables:[8],focus:{surface:'title',start:10,end:10}};
 assert.equal(history.record('one',before,after),true);assert.equal(history.canUndo('one'),true);assert.equal(history.canRedo('one'),false);
 assert.deepEqual(history.undo('one',after),before);assert.equal(history.canRedo('one'),true);
 assert.deepEqual(history.redo('one',before),after);assert.equal(history.canRedo('one'),false);
});

test('writing history coalesces typing, separates documents and clears redo after a new edit',()=>{
 const history=new W.History(200,850),value=(text,title='Song')=>({title,text,lines:[],syllables:[]});
 history.record('a',value(''),value('h'),{group:'editor-type',now:100});history.record('a',value('h'),value('hi'),{group:'editor-type',now:300});
 history.record('b',value(''),value('x'),{group:'editor-type',now:300});
 assert.deepEqual(history.undo('a',value('hi')),value(''));assert.equal(history.canUndo('a'),false);assert.equal(history.canUndo('b'),true);
 history.record('a',value(''),value('new'),{group:'editor-type',now:2000});assert.equal(history.canRedo('a'),false);
});

test('writing history bounds old entries and preserves the first snapshot of each typing burst',()=>{
 const history=new W.History(2,100),value=text=>({title:'Song',text,lines:[],syllables:[]});
 history.record('a',value('0'),value('1'),{now:0});history.record('a',value('1'),value('2'),{now:200});history.record('a',value('2'),value('3'),{now:400});
 assert.deepEqual(history.undo('a',value('3')),value('2'));assert.deepEqual(history.undo('a',value('2')),value('1'));assert.equal(history.undo('a',value('1')),null);
});
