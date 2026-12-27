// Optional interaction tests. Run with Playwright on NODE_PATH and Chrome installed.
// Entirely synthetic beats, takes, lyrics, playback and edits. No real library access.
'use strict';
const assert=require('node:assert/strict');
const path=require('node:path');
const fs=require('node:fs');
const {spawn}=require('node:child_process');
const {chromium}=require('playwright');
const layouts=require('../../src/windows/ui/library-model.js').layouts;
const server=spawn(process.execPath,[path.join(__dirname,'ui-preview.mjs')],{
 windowsHide:true,env:{...process.env,FIRST_DRAFT_PREVIEW_PORT:'0'}
});
const pictures=process.env.FIRST_DRAFT_LIBRARY_PREVIEWS;
const fixture=String.raw`
const verse="We left the keys on a diner seat\nTwo cups cold by the time it hit three\nOne night bus at the end of the street\nYou wrote the chorus on the last receipt\n\nLeave the porch light on\nLet the long way home run long\n\nI still tap it on the steering wheel\nEvery time I hit a red\nThe way you sang the last line twice\nSo it would stick inside my head";
const names=['Last Receipt','Last Receipt','Window Seat','Sidewalk Radio','Figure Eight','Day Shift','Satellite Town','Slow Motion','Heat Haze','Before Dawn','Running Late','The Westbound','City in Reverse','Brake Lights','No Reply','Mercury'];
const artists=['River North','River North','June Atlas','Stereo Field','Iris Park','Dusk Club','River North','June Atlas','Stereo Field','Iris Park'];
const count=Number(new URLSearchParams(location.search).get('songs')||'8');
const libraryProjects=Array.from({length:count},(_,i)=>{
 const title=names[i%names.length]+(i>=names.length?' '+(i+1):'');
 const artist=artists[i%artists.length],id='project'+(i+1);
 const bpm=[70.4,140.8,69,92.1,84,108.5,96.5,128][i%8],notes=[2,0,1,0,1,0,0,1][i%8],takes=[6,0,2,1,0,0,3,5][i%8];
 return {id,name:artist+' - '+title,metadata:{title,album:['After Hours','After Hours','Morning Loop','The B Side'][i%4],artist,tags:i===2?['night drive']:[],source:'Manual edit'},
  duration:[103,103,139,176,203,164,126,155][i%8],bpm,takes,included:[6,0,2,0,0,0,1,0][i%8],key:['G#','G#','E','D','A','C#','A#','B'][i%8],
  library:{scale:i%3===2?'major':'minor',latest:takes?'Take '+takes:'',notes,title:notes?i===0?'Night bus':'Verse ideas':'',tempo:notes?bpm:0,
  favourites:i===2?1:0,recent:'2026-12-'+(23-i%10),excerpt:notes?(i===0?verse.slice(0,235):'I found the address in the pocket of my jeans\nOne street over from the house in my dreams'):''}};
});
const references=Array.from({length:count>1?2:0},(_,i)=>({id:'ref'+i,artist:i?'Blueline':'Salt Lake',album:'Offcuts',title:i?'Into The Clear':'Night Market',audioUrl:'sample',audioDuration:i?221:171,hasLyrics:i===1}));
let libraryUndo=[];
window.libraryLog=[];
function libraryState(snapshot){
 if(snapshot.mode!=='library')return;
 snapshot.projects=libraryProjects;snapshot.project=null;snapshot.writings=[];snapshot.inspirations=references;snapshot.linkedTakes=[];
 snapshot.undo=libraryUndo.length>0;
}
function libraryCommand(m){
 const a=m.args;
 window.libraryLog.push({command:m.command,...a});
 function finish(result,refresh=false){
  if(refresh)push();receive({data:{type:'result',id:m.id,result}});return true;
 }
 const found=(kind,id)=>(kind==='project'?libraryProjects:references).find(x=>x.id===id);
 if(m.command==='libraryWaves')return finish(a.tracks.map(({id,kind})=>{
  const seed=id.split('').reduce((n,c)=>n+c.charCodeAt(0),0);
  const data=Array.from({length:1600},(_,i)=>(.16+.26*Math.abs(Math.sin(i*(.021+.005*(seed%9))+seed))+.45*(i%(49+seed%18)<13?1:.23)+.09*Math.sin(i*.31))*Math.min(1,(1600-i)/110)*(i<120?.45:i>(320+seed%57*11)&&i<(484+seed%57*11)?.35:1));
  const spectrum=data.flatMap((value,i)=>[210,Math.round(55+50*Math.sin(i*.11+seed)),Math.round(5+Math.abs(Math.sin(i*.009+seed))*75)]);
  const enc=array=>btoa(String.fromCharCode(...array));
  return {kind,id,peaks:enc(data.map(x=>Math.round(x*255))),spectrum:enc(spectrum)};
 }));
 if(m.command==='libraryLyrics'){
  const song=found(a.kind,a.id);
  const entries=song?.hasLyrics?[{id:a.id,title:'Lyrics',text:'Inspo writing',source:'Inspo'}]:
   Array.from({length:song?.library?.notes||0},(_,i)=>({id:'note'+i,title:i?'Bridge':song.library.title,source:i?'Take 6':'Song',tempo:i?91.2:song.bpm,text:i?'The long way home':a.id==='project1'?verse:song.library.excerpt}));
  return finish(entries);
 }
 if(m.command==='libraryPlay'){
  const item=found(a.kind,a.id),same=state.libraryPlayer?.id===a.id;
  if(same&&playing&&a.position==null){pausedAt=position;playing=false;}
  else{position=a.position??(same?pausedAt:0)??0;playing=true;pausedAt=null;lastTick=Date.now();}
  playKind='library';state.libraryPlayer={id:a.id,kind:a.kind,duration:item.duration||item.audioDuration};
  receive({data:{type:'libraryPlayer',player:state.libraryPlayer}});return finish();
 }
 if(m.command==='libraryPreviewMix')return finish();
 if(m.command==='libraryStop'||m.command==='mode'&&state.mode==='library'){
  playing=false;position=0;pausedAt=null;state.libraryPlayer=null;playKind='song';
  if(m.command==='libraryStop'){receive({data:{type:'libraryPlayer',player:null}});return finish();}
 }
 if(m.command==='libraryDelete'){
  libraryUndo.push([[...libraryProjects],[...references]]);
  for(const {kind,id} of a.tracks){const collection=kind==='project'?libraryProjects:references;collection.splice(collection.findIndex(x=>x.id===id),1);}
  state.libraryPlayer=null;playing=false;
  return finish(null,true);
 }
 if(m.command==='undo'&&libraryUndo.length){
  const [before,refs]=libraryUndo.pop();
  libraryProjects.splice(0,libraryProjects.length,...before);references.splice(0,references.length,...refs);
  return finish(null,true);
 }
 if(m.command==='selectProject'&&state.mode==='library'){state.currentProjectId=a.id;return finish(null,true);}
 if(m.command==='libraryMetadataDetail')return finish(found(a.kind,a.id).metadata);
}
`;
async function check(){
 const address=await new Promise((resolve,reject)=>{
  server.stdout.once('data',d=>resolve(String(d).match(/http:\/\/localhost:\d+/)[0]));
  server.once('error',reject);
  server.once('exit',code=>reject(new Error('Preview exited '+code)));
 });
 const browser=await chromium.launch({channel:process.env.FIRST_DRAFT_BROWSER||'chrome',headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1420,height:910}});
  const errors=[];
  page.on('pageerror',error=>{errors.push(error.message);console.error(error.stack);});
  page.setDefaultTimeout(5000);
  await page.route('**/fixture.js',async route=>{
   const response=await route.fetch();
   const body=(await response.text()).replace('const phoneQr=',fixture+'\nconst phoneQr=')
    .replace('receive?.({data:snapshot})','libraryState(snapshot);receive?.({data:snapshot})')
    .replace('const a=m.args;let result;', 'const a=m.args;let result;if(libraryCommand(m))return;')
    .replace("if((!playing&&pausedAt==null)", "if(playing&&playKind==='library'&&position>=state.libraryPlayer.duration){position=state.libraryPlayer.duration;playing=false;}if((!playing&&pausedAt==null)");
   await route.fulfill({response,body});
  });
  const click=selector=>page.locator(selector).first().click();
  const wait=condition=>page.waitForFunction(condition);
  const value=code=>page.evaluate(code);
  const keys=page.keyboard;
  const track=id=>'.libTrack[data-key="project:project'+id+'"]';
  const layout=async id=>{await click('#layoutChoose');await click('button[data-layout="'+id+'"]');};
  async function open(count=8){
   await page.goto(address+'/?songs='+count);
   await wait(()=>state?.mode==='record');
   await click('#libraryMode');
   await wait(()=>state.mode==='library'&&!!$('musicLibraryList').firstChild);
   await page.evaluate(()=>document.fonts.ready);
  }
  async function screenshot(name){
   if(!pictures)return;
   fs.mkdirSync(pictures,{recursive:true});
   await page.mouse.move(0,0);
   await page.waitForTimeout(185);
   await page.screenshot({path:path.join(pictures,name+'.png')});
  }
  await open();
  await wait(()=>document.querySelector('.lbDeskRow .libWave svg[data-size] path'));
  const firstInk=await value(()=>document.querySelector('.lbDeskRow .libWave svg path').getAttribute('stroke'));
  await value(()=>document.documentElement.dataset.theme='paper');
  await page.waitForFunction(color=>document.querySelector('.lbDeskRow .libWave svg path').getAttribute('stroke')!==color,firstInk);
  await value(()=>document.documentElement.dataset.theme='charcoal');
  assert.equal(await value(()=>$('musicLibraryList').dataset.layout),'desk');
  await click('#layoutPrev');
  assert.equal(await value(()=>$('musicLibraryList').dataset.layout),'shelves');
  await click('#layoutNext');
  for(const [i,[id]] of layouts.entries()){
   assert.equal(await value(()=>$('musicLibraryList').dataset.layout),id);
   if(id==='book')await wait(()=>document.querySelector('.lbPoem'));
   console.log(id,await value(()=>[document.querySelectorAll('.libTrack').length,$('musicLibraryList').clientHeight]));
   await screenshot((i+1).toString().padStart(2,'0')+'-'+id);
   await click('#layoutNext');
  }
  await click('#layoutChoose');await screenshot('picker');await keys.press('Escape');

  const lastCommand=name=>page.evaluate(n=>libraryLog.filter(x=>x.command===n).at(-1),name);
  const count=()=>page.locator('.libTrack').count();
  const playing=()=>wait(()=>$('libraryPlayPause').dataset.icon==='pause');
  const stopped=()=>wait(()=>$('libraryPlayPause').dataset.icon==='play');
  const nowPlaying=id=>page.waitForFunction(id=>state.libraryPlayer?.id===id,id);
  await click(track(1)+' .lbPlay');await playing();
  await click('#libraryMode');assert.equal(await value(()=>$('libraryPlayPause').dataset.icon),'pause');
  await click('#libraryBeatOnly');
  await wait(()=>libraryLog.some(x=>x.command==='libraryPreviewMix'&&x.beatOnly===true));
  await click('#layoutNext');
  await click('#layoutNext');
  assert.equal(await value(()=>libraryLog.filter(x=>x.command==='libraryPlay').length),1);
  assert.equal(await value(()=>$('libraryPlayPause').dataset.icon),'pause');
  await click('#libraryPlayPause');await stopped();
  await click('#libraryPlayPause');await playing();
  await click('#libraryNext');await nowPlaying('project2');
  assert.equal((await lastCommand('libraryPlay')).beatOnly,true);
  await click('#libraryPrevious');await nowPlaying('project1');
  await layout('waves');
  const seek=await page.locator(track(3)+' .libWave').boundingBox();
  await page.mouse.click(seek.x+seek.width*.5,seek.y+5);
  await nowPlaying('project3');await playing();
  assert.ok(Math.abs((await lastCommand('libraryPlay')).position-139/2)<1);
  await wait(()=>parseFloat(document.querySelector('#librarySeek .libWave').style.getPropertyValue('--elapsed'))>49);
  await click('#libraryRepeat');
  await value(()=>window.chrome.webview.postMessage({command:'libraryPlay',args:{kind:'project',id:'project3',position:138.8}}));
  await wait(()=>libraryLog.some(m=>m.command==='libraryPlay'&&m.id==='project3'&&m.position===0));
  await click('#libraryRepeat');
  await value(()=>window.chrome.webview.postMessage({command:'libraryPlay',args:{kind:'project',id:'project3',position:138.8}}));
  await nowPlaying('project4');
  await click('#libraryStop');await stopped();
  assert.equal(await value(()=>$('libraryNowTime').textContent),'0:00');
  await click(track(2)+' .lbTitle');
  await keys.press('Space');await playing();await nowPlaying('project2');
  await keys.press('Space');await stopped();
  await keys.press('Escape');
  await wait(()=>!state.libraryPlayer);
  console.log('Play, pause, resume, exact seek, next, previous, repeat, auto-advance, beat-only and stop passed.');

  await click(track(2)+' .lbPin');
  await click('#libraryPins');assert.equal(await count(),1);
  assert.equal(await page.locator('.libTrack').getAttribute('data-key'),'project:project2');
  await click('#libraryPins');
  await click('#libraryLyrics');assert.equal(await count(),5);
  await click('[data-library-filter=inspo]');assert.equal(await count(),1);
  await click('#libraryReset');
  await keys.press('j');assert.equal(await value(()=>document.activeElement.id),'librarySearch');
  await keys.type('drive night');assert.equal(await count(),1);
  await click('#libraryReset');
  await click('#libraryFilterButton');
  await page.fill('#libraryBpm','70.4');
  await click('#libraryFilterDone');
  assert.equal(await count(),3);
  await click('#libraryFilterButton');await click('#libraryFold');await click('#libraryFilterDone');
  assert.equal(await count(),2);
  await click('#libraryReset');
  await layout('tempo');
  await page.locator('.lbTarget input').fill('70.4');await keys.press('Enter');
  assert.equal(await page.locator('.lbCompare').first().textContent(),'Exact match');
  assert.ok((await page.locator(track(2)+' .lbTiming').textContent()).includes('½× = 70.4'));
  await click('.lbFold input');assert.equal(await page.locator(track(2)+' .lbCompare').textContent(),'+70.4 BPM');
  await click('.lbFold input');
  await layout('columns');
  await page.locator('.lbColumn').first().getByRole('button',{name:'River North',exact:true}).click();
  assert.equal(await count(),3);
  await click('#libraryReset');assert.equal(await count(),10);
  await layout('board');
  assert.equal(await page.locator('.lbBoardCol').count(),5);
  await click(track(1)+' .lbTitle');
  await layout('book');
  await wait(()=>document.querySelector('.lbPoem')?.textContent.includes('keys on a diner seat'));
  await click('.lbTextTab:nth-child(2)');
  assert.equal(await value(()=>document.querySelector('.lbPoem').textContent),'The long way home');
  await click('.lbBookMatch');
  assert.equal(await page.locator('.lbTarget input').inputValue(),'91.2');
  await layout('book');
  await wait(()=>document.querySelector('.lbPoem')?.textContent==='The long way home');
  await click(track(2)+' .lbTitle');assert.equal(await page.locator('.lbBlankPage').count(),1);
  await click('.libTrack[data-key="inspo:ref1"] .lbTitle');
  await wait(()=>document.querySelector('.lbPoem')?.textContent==='Inspo writing');
  await click(track(1)+' .lbTitle');
  await layout('flow');
  await click('.lbDeckNext');
  assert.equal(await page.locator('.lbRecord.focused').getAttribute('data-key'),'project:project2');
  await click('.lbDeckPrev');
  await layout('sleeves');
  await page.locator('.lbSize input').focus();await keys.press('ArrowRight');
  await layout('crates');
  await click('button.lbCol-bpm');
  assert.equal(await page.locator('.libTrack').first().getAttribute('data-key'),'project:project3');
  await click('button.lbCol-bpm');assert.equal(await page.locator('.libTrack').first().getAttribute('data-key'),'project:project2');
  await page.selectOption('#librarySort','added');
  console.log('Search, tempo filters, all stages, lyric tabs, tempo from writing, columns, cover flow, sort and cover size passed.');

  await click(track(1)+' .lbCol-title');
  await page.locator(track(3)+' .lbCol-title').click({modifiers:['Shift']});
  assert.equal(await page.locator('.libTrack[aria-selected=true]').count(),3);
  await click('#libraryAddCrate');
  await page.fill('#libraryCrateName','Late set');await keys.press('Enter');
  await wait(()=>document.querySelector('.lbCrate[aria-pressed=true]')?.title==='Late set');
  assert.equal(await count(),3);
  await click('#libraryMetadata');
  await wait(()=>$('metadataStudio').open);
  await click('#metadataStudio [data-metadata-close]');
  await click('#libraryDone');
  await open();
  assert.equal(await value(()=>$('musicLibraryList').dataset.layout),'crates');
  await click('button.lbCrate[title="Late set"]');assert.equal(await count(),3);
  await click(track(3)+' .lbCol-title');
  await click('.lbTablePane .lbHeading .lbLink');
  assert.equal(await count(),2);
  page.once('dialog',dialog=>dialog.accept());
  await click('.lbTablePane .lbHeading .lbDots');
  assert.equal(await count(),10);
  await click('#libraryPins');assert.equal(await count(),1);
  await click('#libraryPins');
  await layout('sleeves');
  assert.equal(await page.locator('.lbSize input').inputValue(),'210');
  await layout('desk');
  await page.locator(track(2)+' .lbTitle').click({button:'right'});
  await click('[data-lib-action=edit]');
  await wait(()=>$('metadataStudio').open);await keys.press('Escape');
  await click('#libraryMulti');await click('#selectTracks');
  assert.equal(await page.locator('.libTrack[aria-selected=true]').count(),10);
  await click('#selectTracks');
  await click(track(2)+' .lbCheck');await click(track(3)+' .lbCheck');
  page.once('dialog',dialog=>dialog.dismiss());await click('#deleteTracks');
  assert.equal(await count(),10);
  page.once('dialog',dialog=>dialog.accept());await click('#deleteTracks');
  await wait(()=>document.querySelectorAll('.libTrack').length===8);
  await keys.press('Control+z');await wait(()=>document.querySelectorAll('.libTrack').length===10);
  assert.equal((await lastCommand('libraryDelete')).tracks.length,2);
  await click(track(3)+' .lbTitle');await click('.lbInspector .lbOpen');
  await wait(()=>state.mode==='record'&&state.currentProjectId==='project3');
  assert.equal(await value(()=>$('musicLibraryList').childElementCount),0);
  console.log('Multi-select, crates, remembered view and pins, tag editor, deletion and undo, and Studio navigation passed.');


  await open();await layout('book');await click('.lbTextTab:nth-child(2)');await click('.lbBookHead .lbOpen');
  await wait(()=>state.mode==='record');
  assert.equal((await lastCommand('selectProject')).libraryWritingId,'note1');
  await open(0);
  for(const [id] of layouts){
   await layout(id);assert.equal(await page.locator('.lbEmpty').count(),1);
   assert.equal(await page.locator('#libraryPlayPause').isDisabled(),true);
   assert.equal(await page.locator('#libraryJump').isDisabled(),true);
  }
  await open(1);await layout('flow');
  assert.equal(await page.locator('.lbDeckNext').isDisabled(),true);
  await layout('desk');
  await open(120);
  await wait(()=>document.querySelector('.lbDeskRow .libWave svg[data-size]'));
  assert.ok(await value(()=>libraryLog.filter(m=>m.command==='libraryWaves').every(m=>m.tracks.length<=16)));
  assert.ok(await value(()=>libraryLog.filter(m=>m.command==='libraryWaves').flatMap(m=>m.tracks).length<32));
  assert.equal(await value(()=>libraryLog.filter(m=>m.command==='libraryLyrics').length),0);
  await click(track(1)+' .lbTitle');
  await keys.press('End');await wait(()=>document.querySelector('.libTrack.focused').dataset.key==='inspo:ref1');
  await wait(()=>document.querySelector('.libTrack.focused .libWave svg[data-size]'));
  await layout('flow');assert.equal(await count(),5);
  console.log('Empty, single song, large library, lazy waveform batches and keyboard navigation passed.');
  await open(3);
  for(const size of [{width:944,height:601},{width:1220,height:768},{width:2200,height:1160}]){
   await page.setViewportSize(size);
   if(size.width===1220)await value(()=>document.documentElement.dataset.theme='paper');
   if(size.width===2200)await value(()=>document.documentElement.dataset.theme='charcoal');
   await layout('desk');
   for(const [i,[id]] of layouts.entries()){
    if(id==='book')await wait(()=>document.querySelector('.lbPoem'));
    const issues=await value(()=>{
     const warnings=[];
     const check=(sel,allowX=false,allowY=false)=>{
      for(const n of document.querySelectorAll(sel)){
       if(!n.offsetWidth||!n.offsetHeight)continue;
       if(!allowX&&n.scrollWidth>n.clientWidth+2)warnings.push((n.id||n.className)+' clipped horizontally by '+(n.scrollWidth-n.clientWidth));
       if(!allowY&&n.scrollHeight>n.clientHeight+2)warnings.push((n.id||n.className)+' clipped vertically by '+(n.scrollHeight-n.clientHeight));
      }
     };
     check('.libHeader,.libBar,.libPlayer,.libProgress,.libTransport,.lbInspector>.lbIntro,.lbTablePane,.lbFlowInfo,.lbDesk,.lbBookHead,.lbStats,.lbFeatureButtons,.lbMatch,.lbPlain,.lbDataRow,.lbLane,.lbDeskRow,.lbHero,.lbCard,.lbTab,.lbSpine,.lbTempo,.lbTarget,#musicLibraryList');
     check('.lbDeskList,.lbInspector,.lbTempoControl,.lbTable,.lbReading,.lbColumnList,.lbWallWrap,.lbCards,.lbShelves,.lbMatches,.lbCrateNav',false,true);
     for(const id of ['layoutPrev','layoutNext','libraryPlayPause','libraryJump','libraryManage']){
      const b=$(id).getBoundingClientRect();
      if(b.x<0||b.y<0||b.right>innerWidth||b.bottom>innerHeight)warnings.push(id+' outside screen');
     }
     return [...new Set(warnings)];
    });
    assert.deepEqual(issues,[],size.width+'px · '+id+' · '+issues.join(', '));
    if(size.width===944||size.width===1220&&i%2===0)await screenshot(size.width+'-'+id);
    await click('#layoutNext');
   }
  }

  assert.deepEqual(errors,[]);
  console.log('Library view smoke checks passed.');
 }finally{await browser.close();}
}
check().catch(err=>{console.error(err);process.exitCode=1;}).finally(()=>server.kill());
