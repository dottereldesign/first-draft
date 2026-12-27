const test=require('node:test');
const assert=require('node:assert/strict');
const {pair}=require('../../src/windows/ui/workflow-model.js');
const takes=[{id:'first',start:2,trimStart:1},{id:'distant',start:7,trimStart:0},{id:'near',start:2.2,trimStart:1},{id:'trash',deleted:true,start:2,trimStart:1}];
test('comparison defaults to the nearest live take, excluding itself and Trash',()=>assert.deepEqual(pair(takes,'first'),{a:'first',b:'near'}));
test('explicit different candidates are preserved',()=>assert.deepEqual(pair(takes,'first','distant'),{a:'first',b:'distant'}));
test('stale or identical candidates fall back safely',()=>assert.deepEqual(pair(takes,'missing','first'),{a:'first',b:'near'}));
test('empty and one-take libraries cannot invent a comparison partner',()=>{assert.deepEqual(pair([]),{a:'',b:''});assert.deepEqual(pair(takes.slice(0,1)),{a:'first',b:''});});
