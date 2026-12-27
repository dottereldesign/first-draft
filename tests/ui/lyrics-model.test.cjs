const {test}=require('node:test');
const assert=require('node:assert/strict');
const L=require('../../src/windows/ui/lyrics-model.js');

test('targets are manual, 1–20, and absent on blank lines',()=>{
 assert.deepEqual(L.normalize('a\r\n \nthree\nfour\nfive',[1,9,20,0,21]),[1,null,20,null,null]);
 assert.deepEqual(L.normalize('A lot of words in this line'),[null]);
});
test('inserting and deleting whole lines keeps other targets attached',()=>{
 assert.deepEqual(L.reconcile('verse\nhook','intro\nverse\nhook',[8,12]),[null,8,12]);
 assert.deepEqual(L.reconcile('intro\nverse\nhook','verse\nhook',[4,8,12]),[8,12]);
});
test('editing words preserves the manual target without calculating anything',()=>{
 assert.deepEqual(L.reconcile('old wording\nhook','completely different words\nhook',[9,12]),[9,12]);
});
test('splitting and joining keep one target, not a duplicate or sum',()=>{
 assert.deepEqual(L.reconcile('first second\nhook','first\nsecond\nhook',[8,12]),[8,null,12]);
 assert.deepEqual(L.reconcile('first\nsecond\nhook','first second\nhook',[8,6,12]),[8,12]);
});
test('an edit location disambiguates repeated lyric lines',()=>{
 assert.deepEqual(L.reconcile('hook\nhook','hook',[8,12],{start:0}),[12]);
 assert.deepEqual(L.reconcile('hook\nhook','hook',[8,12],{start:4}),[8]);
});
test('clearing a line hides its target and undo brings it back',()=>{
 const h=new L.History();
 const cleared=h.edit('one','verse\nhook','\nhook',[8,12]);
 assert.deepEqual(cleared,[null,12]);
 assert.deepEqual(h.edit('one','\nhook','verse\nhook',cleared),[8,12]);
});
test('undo snapshots and manual counts are independent for each writing',()=>{
 const h=new L.History();h.remember('a','same',[8]);h.remember('b','same',[12]);
 assert.deepEqual(h.edit('a','changed','same',[6]),[8]);
 assert.deepEqual(h.edit('b','changed','same',[6]),[12]);
});
test('lookup selects whole words, handles apostrophes and accents, and excludes punctuation',()=>{
 const text='“Don’t” stop, café! Night-time.';
 const words=L.words(text);
 assert.deepEqual(words.map(w=>w.word),['Don’t','stop','café','Night-time']);
 for(const w of words)assert.equal(text.slice(w.start,w.end),w.word);
 assert.deepEqual(L.words(' ... 123 '),[]);
});
