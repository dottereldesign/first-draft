// Playwright exercises the real CodeMirror editor with the isolated Studio fixture.
'use strict';
const assert=require('node:assert/strict');
const path=require('node:path');
const {spawn}=require('node:child_process');
const {chromium}=require('playwright');
const server=spawn(process.execPath,[path.join(__dirname,'ui-preview.mjs')],{
 windowsHide:true,env:{...process.env,FIRST_DRAFT_PREVIEW_PORT:'0'}
});
async function test(){
 const url=await new Promise((resolve,reject)=>{
  server.stdout.once('data',d=>resolve(String(d).match(/http:\/\/localhost:\d+/)[0]));
  server.once('exit',n=>reject(Error('Preview exited '+n)));
 });
 const browser=await chromium.launch({channel:process.env.FIRST_DRAFT_BROWSER||'chrome',headless:true});
 const page=await browser.newPage({viewport:{width:1580,height:985}}),errors=[];
 page.setDefaultTimeout(6000);
 page.on('pageerror',e=>{errors.push(e.message);console.warn(e.message);});
 const saveImage=async name=>{if(process.env.STASH_IMAGES)await page.screenshot({path:path.join(process.env.STASH_IMAGES,name+'.png')});};
 const read=fn=>page.evaluate(fn),click=s=>page.locator(s).first().click(),wait=fn=>page.waitForFunction(fn);
 const right=async (n,x=3)=>{
  const pt=await page.evaluate(([n,x])=>{
   const ed=editorForSurface(state.mode==='record'?'record':'editor').view;
   const rect=ed.coordsAtPos(ed.state.doc.line(n).from+x);
   return {x:rect.left,y:(rect.top+rect.bottom)/2};
  },[n,x]);
  await page.mouse.click(pt.x,pt.y,{button:'right'});
 };
 try{
  await page.goto(url);
  await wait(()=>state?.mode==='record'&&transport.inputReady);
  if(!await page.isVisible('#recordWritingSurface'))await click('#lyricsToggle');
  await click('.clip[data-take="take0"]');
  await wait(()=>transport.playing&&transport.takeLoop);
  await read(()=>request('writingTempo',{id:writingId,bpm:92.1}));
  await read(()=>{
   const view=recordWritingEditor.view;
   view.dispatch({changes:{from:0,to:view.state.doc.length,insert:'One two three\nA second line\nAnother line\n\nLast one'}});
  });
  await read(()=>{
   const w=activeWriting(),meta=WritingDocument.normalizeMeta(w.text,w.lines);
   meta[0].syllables=5;meta[1].syllables=7;meta[2].syllables=17;meta[2].alternatives=['An alternate line','Secondary sample'];
   applyWritingDraft(w.text,meta,null,'record');
   recordWritingEditor.focus();recordWritingEditor.setSelection(0,w.text.indexOf('Another'));
  });
  const original=await read(()=>activeWriting().text),passage=await read(()=>selectedWords);
  const alt=page.locator('#altList .altValue').nth(1);
  await alt.click({button:'right'});
  assert.equal(await page.innerText('#stashPassage'),'Stash ALT line');
  assert.equal(await page.locator('#wordMenu button:visible').count(),1);
  await saveImage('stash-alt-menu');
  await page.keyboard.press('Escape');
  assert.ok(!await page.isVisible('#wordMenu'));
  await click('#altList [aria-label="Edit alternative"]');
  await page.fill('#altInput','An unfinished edit');
  await alt.click({button:'right'});await click('#stashPassage');await wait(()=>state.stashCount===1);
  const savedAlt=await read(async()=> (await request('stash',{action:'list'})).entries[0]);
  assert.equal(savedAlt.text,'Secondary sample');
  assert.deepEqual(savedAlt.syllables,[null]);
  assert.equal(savedAlt.bpm,92.1);
  assert.equal(savedAlt.writingId,await read(()=>writingId));
  assert.equal(savedAlt.song,await read(()=>project.name));
  assert.equal(await page.inputValue('#altInput'),'An unfinished edit');
  await click('#altCancel');
  assert.equal(await read(()=>recordWritingEditor.getValue()),original);
  assert.deepEqual(await page.locator('#altList .altValue').allTextContents(),['An alternate line','Secondary sample']);
  assert.equal(await read(()=>selectedWords),passage);
  assert.ok(await read(()=>transport.playing&&transport.takeLoop));
  await click('#toast [aria-label="Undo this Stash change"]');await wait(()=>state.stashCount===0);
  console.log('PASS sidebar ALT right-click preserves selected words, alternatives, writing tempo and take loop');
  await right(2);
  assert.equal(await page.innerText('#stashPassage'),'Stash 2 lines');
  assert.ok(await page.isVisible('#lookupInside'));
  await saveImage('stash-menu');
  await click('#stashPassage');await wait(()=>state.stashCount===1);
  assert.equal(await read(()=>selectedWords),passage);
  assert.equal(await read(()=>recordWritingEditor.getValue()),original);
  await click('#recordStash');await wait(()=>document.querySelectorAll('.stashEntry').length===1);
  assert.ok(!await page.isVisible('#lineAlts'));
  assert.deepEqual(await page.locator('.stashNumber').allTextContents(),['5','7']);
  await saveImage('stash-drawer');
  await right(2);await click('#stashPassage');await wait(()=>$('toast').textContent.includes('Already stashed'));
  assert.equal(await read(()=>state.stashCount),1);
  await click('#toast button');await wait(()=>$('toast').textContent.includes('undone'));
  await read(()=>recordWritingEditor.setSelection(0));await right(3);
  assert.equal(await page.innerText('#stashPassage'),'Stash line');
  await click('#stashPassage');await wait(()=>state.stashCount===2);
  await click('.stashEntry [aria-label="Pin passage"]');await wait(()=>!!document.querySelector('.stashActions [aria-pressed=true]'));
  await page.fill('#stashSearch','second');
  assert.equal(await page.locator('.stashEntry').count(),1);
  await read(()=>recordWritingEditor.setCursorLine(3));await click('.stashInsert');
  assert.equal(await read(()=>activeWriting().text),'One two three\nA second line\nAnother line\nOne two three\nA second line\nLast one');
  assert.ok(await read(()=>activeWriting().lines[2].alternatives.length===2&&activeWriting().lines[4].syllables===7));
  await page.keyboard.press('Control+z');await wait(()=>activeWriting().text.includes('\n\n'));
  assert.equal(await read(()=>activeWriting().text),original);
  await page.keyboard.press('Escape');
  assert.ok(await page.isVisible('#lineAlts'));
  assert.ok(await read(()=>transport.playing&&transport.takeLoop));
  console.log('PASS right-click, selection, targets, loop, duplicate, pin, search, insert, ALT and one-step undo');
  await click('#recordStash');await page.fill('#stashSearch','');
  await click('#stashNear');assert.ok(await page.locator('.stashEntry').count()>0);await click('#stashNear');
  await click('#stashQuick');await page.fill('#stashIdea','Quick note\nLine two');
  await click('#stashForm button');await wait(()=>state.stashCount===3);
  await click('.stashActions [aria-label="Remove from Stash"]');await wait(()=>state.stashCount===2);
  await click('#toast button');await wait(()=>state.stashCount===3);
  await page.setViewportSize({width:960,height:640});await page.waitForTimeout(400);await saveImage('stash-small');
  assert.ok(await read(()=>['stashDrawer','lyricsPanel','recordWritingPaper'].every(id=>$(id).scrollWidth<=$(id).clientWidth+2)&&
    $('recordWritingSurface').clientHeight>=50&&document.querySelector('.stashInsert').getBoundingClientRect().bottom<=$('stashList').getBoundingClientRect().bottom));
  await page.setViewportSize({width:1440,height:920});
  await click('#stashClose');await click('#stopButton');await click('#editLyrics');
  await wait(()=>state?.mode==='write');
  await click('#editorStash');await wait(()=>!$('stashDrawer').hidden);
  assert.equal(await page.locator('.stashEntry').count(),3);
  await saveImage('stash-full');
  const editorFits=()=>$('writingCanvas').clientHeight>=124&&$('writingPaper').clientWidth>=245&&
   $('writingPaper').getBoundingClientRect().right<=$('stashDrawer').getBoundingClientRect().left&&
   $('stashList').clientHeight>=60;
  assert.ok(await read(editorFits));
  await page.setViewportSize({width:960,height:640});await page.waitForTimeout(320);await saveImage('stash-full-small');
  assert.ok(await read(editorFits));
  await page.setViewportSize({width:1440,height:920});
  const before=await read(()=>activeWriting().text);
  await click('#writingSurface .alternativeSummary');
  await page.locator('#writingSurface .alternativeRow button').first().click({button:'right'});
  assert.equal(await page.innerText('#stashPassage'),'Stash ALT line');
  await click('#stashPassage');await wait(()=>state.stashCount===4);
  const savedRow=page.locator('.stashEntry').filter({hasText:'An alternate line'});
  assert.equal(await savedRow.locator('.stashNumber').textContent(),String(await read(()=>altSyllables('An alternate line'))));
  assert.equal(await read(()=>activeWriting().text),before);
  assert.equal(await page.locator('#writingSurface .alternativeRow').count(),2);
  await saveImage('stash-alt-expanded');
  await click('#toast [aria-label="Undo this Stash change"]');await wait(()=>state.stashCount===3);
  await click('#writingSurface .alternativeSummary');
  console.log('PASS expanded editor Stash copies the ALT without promoting it or inheriting the main syllable count');
  await click('.stashInsert');
  assert.notEqual(await read(()=>activeWriting().text),before);
  assert.equal(await read(()=>lyricStash.acceptPhone({id:writingId})),false);
  await read(()=>flushWriting());
  await click('#stashClose');
  const prior=await read(()=>activeWriting().text);
  assert.equal(await read(()=>{
    const w=activeWriting(),lines=WritingDocument.normalizeMeta(w.text,w.lines);
    lines.splice(1,0,{id:'stable_phone_id',syllables:6});
    const rows=w.text.split('\n');rows.splice(1,0,'A line from my phone');
    return lyricStash.acceptPhone({id:writingId,original:w.text,text:rows.join('\n'),lines,at:1,count:1,filledBlank:false});
  }),true);
  assert.equal(await read(()=>activeWriting().lines[1].id),'stable_phone_id');
  await read(()=>writingEditor.focus());await page.keyboard.press('Control+z');
  assert.equal(await read(()=>activeWriting().text),prior);
  console.log('PASS phone insert defers while dirty, updates a clean editor and can be undone');
  await read(async()=>{
   await flushWriting();
   const saves=await Promise.all(Array.from({length:80},(_,i)=>request('stash',{action:'save',text:'Collection item-'+i+' end'})));
   const newest=saves.at(-1);
   lyricStash.changed({revision:newest.revision,count:newest.entries.length});
  });
  await click('#editorStash');await wait(()=>document.querySelectorAll('.stashEntry').length===32);
  await read(()=>{$('stashList').scrollTop=$('stashList').scrollHeight;});
  await wait(()=>document.querySelectorAll('.stashEntry').length>32);
  assert.equal(await page.locator('.stashEntry').filter({hasText:'Collection item-0 end'}).count(),0);
  await page.fill('#stashSearch','item-0');
  assert.equal(await page.locator('.stashEntry').count(),1);
  assert.equal(await page.locator('.stashEntry .stashLine span:last-child').textContent(),'Collection item-0 end');
  console.log('PASS scrolling loads additional rows and search includes passages outside the rendered list');
  assert.deepEqual(errors,[]);
  console.log('PASS tempo filter, quick save, remove and undo, small window and expanded editor');
 }catch(e){await saveImage('stash-failure');console.error(await read(()=>[state?.mode,$('toast')?.textContent,document.activeElement?.id,document.querySelectorAll('.stashEntry').length]));throw e;}
 finally{await browser.close();}
}
test().catch(e=>{console.error(e);process.exitCode=1;}).finally(()=>server.kill());
