'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const model=require('../../src/windows/ui/library-model.js');
const data={
 currentProjectId:'b',projects:[
  {id:'a',name:'North - After - Dark',duration:121,bpm:70.4,metadata:{artist:'Nórth',tags:['red','slow']}},
  {id:'b',name:'North - After - Dark',duration:103,bpm:140.8,key:'G#',included:2,takes:3,library:{scale:'minor',notes:2,title:'Bridge',tempo:71,excerpt:'A line from the notebook',favourites:1}},
  {id:'c',name:'Quiet 20',duration:102,bpm:69,takes:2,library:{recent:'2026-09-03'}},
  {id:'d',name:'Quiet 2',duration:120,bpm:106,library:{notes:1,recent:'2026-12-10'}}
 ],inspirations:[
  {id:'b',title:'Reference',artist:'Kite',audioUrl:'song',audioDuration:191,hasLyrics:true},
  {id:'e',title:'No audio'}
 ]
};
const tracks=model.items(data);
const ids=list=>list.map(x=>x.uid);
const filter=options=>ids(tracks.filter(x=>model.matches(x,{source:'all',terms:[],...options})));
test('keys distinguish duplicated titles, references with the same ID and linked lyrics',()=>{
 assert.deepEqual(ids(tracks),['project:a','project:b','project:c','project:d','inspo:b']);
 assert.equal(tracks[0].title,'After - Dark');
 assert.equal(tracks[1].current,true);
 assert.equal(tracks[1].key,'G#m');
 assert.equal(tracks[1].noteTempo,71);
 assert.deepEqual(filter({lyrics:true}),['project:b','project:d','inspo:b']);
 assert.deepEqual(filter({pinned:true,pins:new Set(['inspo:b'])}),['inspo:b']);
 assert.deepEqual(filter({source:'project',stage:'bare'}),['project:a','project:d']);
 assert.deepEqual(filter({stage:'favourites'}),['project:b']);
});
test('search combines normalised tag, artist, key, tempo and writing terms',()=>{
 assert.deepEqual(filter({terms:['north','slow']}),['project:a']);
 assert.deepEqual(filter({terms:['g#m','140.8','notebook','bridge']}),['project:b']);
 assert.deepEqual(filter({terms:['reference'],source:'project'}),[]);
 assert.deepEqual(filter({terms:[model.normal(' NÓRTH ')]}),['project:a','project:b']);
});
test('folding is optional, unknown tempo is excluded and the original count is retained',()=>{
 assert.deepEqual(model.tempo(140.8,70.4,true),{delta:0,value:70.4,ratio:.5});
 assert.deepEqual(model.tempo(70.4,140.8,true),{delta:0,value:140.8,ratio:2});
 assert.equal(model.tempo(92.1,92,true).delta,.1);
 assert.equal(model.tempo(70.4,140.8,false).delta,-70.4);
 assert.equal(model.tempo(0,70,true).delta,Infinity);
 assert.deepEqual(filter({target:70.4,tolerance:1.4,fold:true}),['project:a','project:b','project:c']);
 assert.deepEqual(filter({target:70.4,tolerance:1.4,fold:false}),['project:a','project:c']);
 assert.equal(tracks[1].bpm,140.8);
});
test('sort keeps unknown tempos last and uses natural order without modifying the library',()=>{
 const original=ids(tracks);
 assert.deepEqual(ids(model.sorted(tracks,'bpm',true)),['project:b','project:d','project:a','project:c','inspo:b']);
 assert.equal(model.sorted(tracks,'bpm').at(-1).kind,'inspo');
 assert.equal(model.sorted(tracks,'recent')[0].id,'d');
 assert.equal(model.sorted(tracks,'takes')[0].id,'b');
 assert.deepEqual(ids(model.sorted(tracks,'title')).slice(2,4),['project:d','project:c']);
 assert.deepEqual(ids(tracks),original);
});
test('every track appears once across board lanes and listening shelves, even when the Studio track is pinned',()=>{
 const lanes=model.lanes(tracks),shelves=model.shelves(tracks,null,new Set(['project:b','project:c']));
 assert.deepEqual(lanes.map(x=>x[0]),['Beats','Writing','Recorded','In song','Inspo']);
 assert.deepEqual(shelves.map(x=>x[0]),['In Studio','Pinned','More songs','Inspo audio']);
 assert.deepEqual(ids(shelves[1][1]),['project:c']);
 for(const groups of [shelves,lanes])assert.deepEqual(ids(groups.flatMap(([,items])=>items)).sort(),ids(tracks).sort());
 assert.deepEqual(model.shelves([],null,new Set()),[]);
 assert.deepEqual(model.lanes([]),[]);
});
