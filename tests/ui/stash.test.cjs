'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const {capture,insert,filter}=require('../../src/windows/ui/stash-model.js');
const note={text:'One\ntwo\nthree',lines:[{id:'a',syllables:4},{id:'b',syllables:5,alternatives:['other']},{id:'c',syllables:6}]};
const range=(start,end)=>({start,end,text:note.text.slice(start,end)});
test('Right click takes the logical line or only an explicit selection under the pointer',()=>{
 assert.deepEqual(capture(note,{line:1,pos:6,range:range(0,2)}),{text:'two',syllables:[5],label:'Stash line'});
 assert.deepEqual(capture(note,{line:1,pos:5,range:range(1,8)}),{text:'ne\ntwo',syllables:[null,5],label:'Stash 2 lines'});
 assert.deepEqual(capture(note,{line:2,pos:10,range:range(9,11)}),{text:'hr',syllables:[null],label:'Stash selection'});
});
test('Stashing an ALT copies only the alternative and leaves its syllables estimated',()=>{
 const info={line:1,pos:5,range:range(0,8),altText:note.lines[1].alternatives[0]};
 assert.deepEqual(capture(note,info),{text:'other',syllables:[null],label:'Stash ALT line'});
 assert.equal(capture(note,{...info,altText:'  '}),null);
});
test('Insert reuses a blank line and keeps the other metadata and source unchanged',()=>{
 const original={text:'One\n\nthree'},meta=[note.lines[0],{},note.lines[2]];
 const entry={text:'A\nB',syllables:[7,null]};
 const edit=insert(original,meta,entry,4);
 assert.equal(edit.text,'One\nA\nB\nthree');
 assert.deepEqual(edit.lines,[meta[0],{syllables:7},{syllables:null},meta[2]]);
 assert.equal(edit.last,2);assert.equal(meta.length,3);
 const at=insert(note,note.lines,entry,4);
 assert.equal(at.text,'One\ntwo\nA\nB\nthree');assert.equal(at.lines[1].alternatives[0],'other');
});
test('Stash finds matching beats and pinned passages across songs',()=>{
 const first={text:'One',title:'Verse',song:'Drums',bpm:74,pinned:false};
 const second={text:'One two',title:'Bridge',song:'Keys',bpm:64,pinned:true};
 const entries=[first,second,{text:'Unknown',bpm:0},{text:'Fast',bpm:74.1}];
 assert.deepEqual(filter(entries,'One',69),[second,first]);
 assert.deepEqual(filter(entries,'',69),[second,first]);
 assert.deepEqual(filter(entries,'drums 74',0),[first]);
 assert.equal(filter(entries,'',0).length,4);
});
