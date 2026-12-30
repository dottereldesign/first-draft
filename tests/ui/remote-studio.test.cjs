'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.join(__dirname,'../../src/windows');
const html=fs.readFileSync(path.join(root,'../remote','index.html'),'utf8');
const js=fs.readFileSync(path.join(root,'../remote','app.js'),'utf8');
const desktop=fs.readFileSync(path.join(root,'ui','creative-hubs.js'),'utf8');
const desktopHtml=fs.readFileSync(path.join(root,'ui','index.html'),'utf8');
const nativeWindow=fs.readFileSync(path.join(root,'Shell/MainWindow.cs'),'utf8');
const nativeMedia=fs.readFileSync(path.join(root,'Shell/MainWindow.CreativeHub.cs'),'utf8');
const manifest=JSON.parse(fs.readFileSync(path.join(root,'../remote','manifest.webmanifest'),'utf8'));

test('phone studio follows the compact performance order',()=>{
 const lyric=html.indexOf('id="lyrics"'),stems=html.indexOf('class="mixer"'),transport=html.indexOf('class="transport"'),record=html.indexOf('id="record"');
 assert.ok(lyric>=0&&lyric<stems&&stems<transport&&transport<record);
 for(const name of ['vocals','drums','bass','melody'])assert.match(html,new RegExp(`data-stem="${name}"`));
 assert.match(html,/id="wave"/);assert.equal((html.match(/<canvas/g)||[]).length,1);
});

test('phone studio is installable across iPhone and Android browsers',()=>{
 assert.match(html,/width=device-width/);assert.match(html,/apple-mobile-web-app-capable/);
 assert.equal(manifest.display,'standalone');assert.equal(manifest.start_url,'./');
 assert.ok(manifest.icons.some(icon=>icon.sizes==='any'&&icon.purpose.includes('maskable')));
});

test('phone recording uses permission, echo control and upload backpressure',()=>{
 assert.match(js,/getUserMedia/);assert.match(js,/echoCancellation:true/);assert.match(js,/recordStart/);
 assert.match(js,/bufferedAmountLowThreshold/);assert.match(js,/waitForChannelSpace/);assert.match(js,/takeError/);
});

test('quick capture dock loops the exact phone take after tap-to-stop',()=>{
 const dock=html.indexOf('aria-label="Quick capture dock"'),loop=html.indexOf('id="loop"'),record=html.indexOf('id="record"');
 assert.ok(dock>=0&&dock<loop&&loop<record);assert.match(html,/Tap again to stop and save/);assert.match(js,/onpointerup=toggleRecord/);assert.match(js,/contextmenu','selectstart','dragstart/);
 assert.match(desktop,/inspoSelection=\{start:result\.start,end:Math\.min\(song\.audioDuration,result\.start\+result\.duration\)\}/);
 assert.match(desktop,/inspoLooping=true/);assert.match(js,/Take saved · looping it through the phone mix/);
});

test('desktop exposes secure pairing and maps detailed stems into four phone controls',()=>{
 assert.match(desktopHtml,/id="remoteStudioButton"/);assert.match(desktopHtml,/id="remoteStudioDialog"/);
 assert.match(desktop,/\['vocals','drums','bass','melody'\]/);
 assert.match(desktop,/name==='melody'\?\!\['vocals','drums','bass'\]\.includes/);
 for(const command of ['remoteStart','remoteOffer','remoteTakeBegin','remoteTakeChunk','remoteTakeFinish'])assert.ok(desktop.includes(`'${command}'`));
});

test('First Draft Pocket follows all five suit themes and their waveform palette',()=>{
 const css=fs.readFileSync(path.join(root,'../remote','style.css'),'utf8');
 for(const id of ['colony-vanguard','crimson-ace','verdant-siege','psycho-prism','celestial-wing'])assert.ok(css.includes(`[data-theme=${id}]`));
 assert.match(desktop,/spectrumPalette:appearance\.theme\.spectrum/);assert.match(js,/document\.documentElement\.dataset\.theme/);assert.match(js,/wavePalette/);
});

test('reopening First Draft Pocket reuses its live private URL instead of invalidating the first QR',()=>{
 const native=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.match(native,/remoteStudio\?\.IsRunning==true&&remoteStudioTargetKind==kind&&remoteStudioTargetId==targetId/);
 assert.match(native,/RemoteShare\(remoteStudio,name,kind\)/);
 assert.match(desktop,/removeAttribute\('src'\)/);
});

test('Record prepares a compact native-app QR on demand and retries visible failures',()=>{
 assert.match(desktopHtml,/id="recordRemoteDock"/);assert.match(desktopHtml,/id="recordRemoteMiniQr"/);assert.match(desktopHtml,/FIRST DRAFT POCKET · ANDROID APP/);
 const dock=desktop.slice(desktop.indexOf('function renderRecordRemoteDock()'),desktop.indexOf('function scheduleRecordRemoteRetry'));
 assert.match(dock,/state\.project\.phonePaired&&!remoteNativeShare/);
 assert.match(dock,/prepareRecordRemote\(id,false,false,true\)/);
 assert.match(desktop,/renderRecordRemoteDock\(\)/);assert.match(desktop,/prepareRecordRemote\(state\.project\?\.id,false\)/);assert.match(desktop,/scheduleRecordRemoteRetry/);
 assert.match(desktop,/if\(kind==='record'\)\{await prepareRecordRemote/);assert.match(desktopHtml,/Open connection logs/);
});

test('native pairing starts on direct Wi-Fi and missing optional artwork cannot block it',()=>{
 const window=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8'),server=fs.readFileSync(path.join(root,'Sync/RemoteStudioServer.cs'),'utf8');
 assert.match(window,/OptionalLibraryFile\(project\.Metadata\?\.CoverFile,"project cover"\)/);assert.match(window,/if\(string\.IsNullOrWhiteSpace\(relative\)\)return ""/);
 assert.match(window,/_=OpenRemoteInternetFallback/);assert.match(server,/Url=LocalNetworkUrls\.FirstOrDefault\(\)\?\?LocalUrl/);
 assert.match(server,/manifest trace=/);assert.match(window,/pocket-api:/);assert.match(window,/type="remoteStatus"/);
});

test('Record mode streams only the instrumental and imports phone audio as a normal take',()=>{
 const native=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.match(desktopHtml,/id="recordRemoteButton"/);assert.match(desktop,/openRemoteStudio\('record'\)/);
 assert.match(desktop,/remoteTargetKind==='record'\)return \[recordRemoteAudio\]/);assert.match(desktop,/recordRemoteAudio\.src=item\.audioUrl/);
 assert.match(desktop,/capabilities:\{stems:false,latestTake:false,recordToProject:true\}/);assert.doesNotMatch(desktop,/Mix\(.*"song".*remote/i);
 assert.match(native,/playKind=="remote-song"/);assert.match(native,/playback\.Play\(Mix\(project,"song"\),position,project\.Duration\)/);assert.match(native,/Math\.Abs\(playback\.Position-position\)>\.35/);
 assert.match(native,/RecordingTake\.Create\(project,writing,upload\.Words\?\?writing\?\.Text\)/);assert.match(native,/store\.Journal\(project,take\);[\s\S]*store\.CommitTake\(project,take,audio,takeWaveform,createDraft:!upload.LoopTake/);
 assert.match(native,/TakeLyrics\.Select\(store\.Data,project,take\)/);assert.match(native,/take\.TimingWarning=!upload\.TimingReliable/);
});

test('Record phone remote is project-bound and exposes upload progress',()=>{
 const native=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.match(native,/remoteStudioTargetKind!="record"\|\|remoteStudioTargetId!=project\.Id/);
 assert.match(native,/StopRemoteStudioIfChanged/);assert.match(nativeWindow,/await LoadAudioAsync\(destination\.BeatFile\);\s*engine\.Stop\(\);StopRemoteStudioIfChanged\(mode,destination\.Id\)/);
 assert.match(js,/Saving phone take… \$\{Math\.min\(99/);assert.match(js,/Saving phone take… 100%/);
 assert.match(js,/message\.mode==='record'/);assert.match(js,/Tap once to record · tap again to add it to Takes/);
});

test('closing the Record remote cannot send a stale control or race the next session',()=>{
 const start=desktop.indexOf('async function closeRemotePeer'),end=desktop.indexOf('async function openRemoteStudio',start),close=desktop.slice(start,end);
 assert.ok(start>=0&&end>start);
 assert.ok(close.indexOf("remoteTargetKind=remoteTargetId=''")<close.indexOf('routeRemoteOutput()'));
 assert.doesNotMatch(close,/send\('remoteStop'\)/);
 assert.match(close,/await request\('remoteStop'\)/);
 assert.match(desktop,/if\(remoteTargetKind&&\(remoteTargetKind!==kind\|\|remoteTargetId!==target\.id\)\)await closeRemotePeer\(true\)/);
});

test('First Draft Pocket receives one live mixed WebRTC track and can choose its output',()=>{
 assert.match(html,/id="remoteAudio" autoplay playsinline/);assert.match(html,/data-output="phone"/);assert.match(html,/data-output="pc"/);assert.match(html,/data-output="both"/);
 assert.match(desktop,/peer\.addTrack\(track,destination\.stream\)/);assert.match(desktop,/track\.contentHint='music'/);assert.match(desktop,/maxBitrate=192000/);assert.match(desktop,/source\.connect\(remoteDestination\)/);assert.match(desktop,/source\.connect\(remoteAudioContext\.destination\)/);
 assert.match(desktop,/message\.type==='output'/);assert.match(js,/peer\.ontrack/);assert.match(js,/audio\.srcObject=stream/);assert.match(js,/async function unlockAudio/);assert.match(js,/if\(!audio\.srcObject\)return primeAudio\(\)/);
});

test('phone playback unlocks Windows audio before the slow pairing request',()=>{
 const handler=desktop.slice(desktop.indexOf('async function openRemoteStudio'));
 assert.ok(handler.indexOf('unlockRemoteAudio()')<handler.indexOf("request('remoteStart'"));
 assert.match(nativeWindow,/--autoplay-policy=no-user-gesture-required/);
 assert.match(desktop,/senderAudioState:remoteAudioContext\?\.state/);
 assert.match(js,/Windows mixer paused/);assert.match(js,/No audio packets/);
});

test('private stem media is CORS-enabled before Web Audio captures it',()=>{
 const stemCreation=desktop.slice(desktop.indexOf("document.createElement('audio')"));
 assert.ok(stemCreation.indexOf("audio.crossOrigin='anonymous'")<stemCreation.indexOf('audio.src=stem.url'));
 assert.match(desktopHtml,/id="inspoAudio"[^>]+crossorigin="anonymous"/);
 assert.match(desktopHtml,/id="inspoPhoneTake"[^>]+crossorigin="anonymous"/);
 assert.match(nativeMedia,/Access-Control-Allow-Origin: https:\/\/musiclab\.local/);
 assert.match(js,/totalAudioEnergy/);assert.match(js,/Silent stream/);assert.match(js,/dataset\.audioEnergy/);
});

test('phone clock stays lightweight and corrects the playhead with WebRTC playout stats',()=>{
 assert.match(desktop,/type:full\?'state':'clock'/);assert.match(desktop,/setInterval\(sendRemoteState,250\)/);
 assert.match(js,/message\.type==='clock'/);assert.match(js,/function scheduleDraw\(\)/);assert.match(js,/waveDirty/);
 assert.match(js,/jitterBufferTargetDelay/);assert.match(js,/currentRoundTripTime/);assert.match(js,/live-playoutDelay/);assert.match(html,/id="diagnostics"/);
 assert.doesNotMatch(js,/if\(current\.playing\)requestAnimationFrame\(draw\)/);
});

test('phone and desktop rebuild failed peer connections without losing Windows playback',()=>{
 assert.match(desktop,/peer\.connectionState/);assert.match(desktop,/startRemotePeer\(\)\.catch/);assert.match(desktop,/remoteSession\?remoteOutputMode:'pc'/);
 assert.match(js,/function scheduleReconnect\(/);assert.match(js,/function graceReconnect\(/);assert.match(js,/candidate!==lastOffer/);assert.match(js,/if\(automatic\)scheduleReconnect\(\)/);
});

test('browser capture runs off the main thread when AudioWorklet is available',()=>{
 const worklet=fs.readFileSync(path.join(root,'../remote','capture-worklet.js'),'utf8');
 assert.match(js,/audioWorklet\.addModule\('capture-worklet\.js'\)/);assert.match(js,/new AudioWorkletNode/);
 assert.match(worklet,/class PocketCaptureProcessor extends AudioWorkletProcessor/);assert.match(worklet,/registerProcessor\('pocket-capture'/);
});

test('First Draft Pocket uses local cached playback and resumable HTTP take uploads',()=>{
 const native=fs.readFileSync(path.join(root,'Sync/RemoteStudioServer.cs'),'utf8');
 const client=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','SessionClient.java'),'utf8');
 const service=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','StudioService.java'),'utf8');
 assert.match(native,/api\/manifest/);assert.match(native,/api\/instrumental/);assert.match(native,/Accept-Ranges: bytes/);
 assert.match(client,/instrumentalSha256/);assert.match(client,/Range/);assert.match(client,/offset/);assert.match(client,/resume/);
 assert.match(service,/instrumental\.cache/);assert.match(service,/RecordingJournal\.save\(activeMeta,metadata\)/);assert.match(service,/recordings\.publish\(meta\)/);assert.match(service,/retryPending/);
 assert.match(native,/localUrls=LocalNetworkUrls/);assert.match(native,/api\/control/);assert.match(client,/privateHttp/);assert.match(client,/fallbackUrl/);
 assert.match(client,/retryAfterSeconds/);assert.match(service,/scheduleRetry/);assert.match(service,/uploadsInFlight/);assert.match(service,/mirrorTransport/);
 assert.match(native,/api\/transport/);assert.match(client,/fetchTransport/);assert.match(service,/exchangeTransport/);assert.match(service,/lastDesktopTransportRevision/);
 assert.match(fs.readFileSync(path.join(root,'Shell/MainWindow.cs'),'utf8'),/SendRemoteDesktopTransport\(p,"seek",jump\)/);
 assert.match(service,/lastNotificationText/);assert.match(service,/notice\.equals\(lastNotificationText\)/);
});

test('First Draft Pocket scans desktop QR codes and installs verified private-session updates',()=>{
 const activity=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','MainActivity.java'),'utf8');
 const client=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','SessionClient.java'),'utf8');
 const service=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','StudioService.java'),'utf8');
 const manifest=fs.readFileSync(path.join(root,'../android','app','src','main','AndroidManifest.xml'),'utf8');
 const gradle=fs.readFileSync(path.join(root,'../android','app','build.gradle.kts'),'utf8');
 assert.match(activity,/Scan desktop QR/);assert.match(activity,/ScanContract/);assert.match(activity,/ActivityResultLauncher/);assert.match(activity,/ACTION_INSTALL_PACKAGE/);assert.match(activity,/canRequestPackageInstalls/);
 assert.match(activity,/pairExpanded\|\|!s\.ready\?View\.VISIBLE:View\.GONE/);
 assert.match(client,/pocketAppSha256/);assert.match(client,/downloadApp/);assert.match(service,/appVersionCode>BuildConfig\.VERSION_CODE/);assert.match(service,/updateReady/);
 assert.ok(manifest.includes('android:label="First Draft Pocket"'));
 assert.ok(manifest.includes('android:scheme="firstdraft"')&&js.includes('firstdraft://pair?url='));
 assert.ok(desktopHtml.includes('<strong>First Draft Pocket</strong>'));
 assert.match(manifest,/android\.permission\.CAMERA/);assert.match(manifest,/REQUEST_INSTALL_PACKAGES/);assert.match(manifest,/FileProvider/);
 assert.match(gradle,/zxing-android-embedded:4\.3\.0/);assert.doesNotMatch(gradle,/play-services-nearby|credentials-play-services-auth/);assert.doesNotMatch(manifest,/BLUETOOTH_SCAN|ACCESS_FINE_LOCATION/);
 const code=gradle.match(/versionCode = (\d+)/)[1],version=gradle.match(/versionName = "([^"]+)"/)[1];
 const host=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.ok(Number(code)>0);assert.ok(host.includes('RemoteStudioNativeApp(pocketPath,'+code+',"'+version+'")'),'Windows advertises the exact Android update version it bundles');
 assert.match(desktopHtml,/id="remoteStudioCopy"/);assert.match(desktop,/Pairing link copied/);
});

test('Returning to phone pairing after the browser remote restores the library access warning',()=>{
 const hints=Array.from(desktopHtml.matchAll(/data-pair-help="([^"]+)"[^>]*>([^<]+)/g),m=>({dataset:{pairHelp:m[1]},text:m[2]}));
 const dialog={open:false,querySelectorAll:()=>hints};
 const context={$:()=>dialog,show:()=>{dialog.open=true;}};
 require('node:vm').runInNewContext(desktop.slice(desktop.indexOf('function showRemoteDialog('),desktop.indexOf('async function prepareRecordRemote(')),context);
 const visible=()=>hints.filter(h=>!h.hidden).map(h=>h.text).join(' ');
 context.showRemoteDialog('guest');
 assert.match(visible(),/practice track/);
 assert.doesNotMatch(visible(),/First Draft Pocket/);
 context.showRemoteDialog('pocket');
 assert.match(visible(),/First Draft Pocket/);
 assert.match(visible(),/beats, lyrics, takes and Stash/);
 assert.doesNotMatch(visible(),/practice track/);
});

test('The QR landing page offers the bundled APK via the same private session',()=>{
 assert.match(html,/id="downloadApp" hidden href="api\/pocket-app" download="FirstDraftPocket.apk"/);
 assert.match(js,/fetch\('api\/app-update'/);
 assert.match(js,/link\.hidden=false/);
});

test('First Draft Pocket keeps recording and mixer controls without community screens',()=>{
 const activity=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','MainActivity.java'),'utf8');
 const service=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','StudioService.java'),'utf8');
 assert.match(activity,/first_draft_23/);assert.match(activity,/"Mixer"/);
 assert.doesNotMatch(activity,/showProfile|collabPage|cypherPage|mpcPage|BattlePanel/);
 assert.match(activity,/TAP TO RECORD/);assert.match(activity,/Beat only/);assert.match(activity,/TakeTimelineView/);
 assert.match(service,/prepareLatest/);assert.match(service,/takeMode==1/);assert.match(service,/toggleMixerMute/);assert.match(service,/toggleMixerSolo/);
 assert.match(activity,/Copy connection report/);assert.match(activity,/s\.desktopOnline/);assert.match(service,/PocketLog\.write/);assert.match(service,/auto-reconnect/);assert.match(service,/desktop-reconnected/);
 assert.match(activity,/Speaker · reduce beat spill/);assert.match(activity,/Headphones/);assert.match(activity,/Original recording/);assert.match(service,/setRecordingMode/);assert.match(service,/cleanQuality/);
 const capture=fs.readFileSync(path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket','AudioCapture.java'),'utf8');
 assert.doesNotMatch(capture,/MediaRecorder\.AudioSource\.VOICE_COMMUNICATION/);assert.doesNotMatch(capture,/echoCanceler\.setEnabled\(true\)/);assert.match(capture,/automaticGain\.setEnabled\(false\)/);
 assert.match(capture,/mode\.equals\("raw"\)\?MediaRecorder\.AudioSource\.UNPROCESSED:MediaRecorder\.AudioSource\.MIC/);
});


test('phone take naming, performer filtering and the compact QR remain practical',()=>{
 const app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),html=fs.readFileSync(path.join(root,'ui','index.html'),'utf8'),css=fs.readFileSync(path.join(root,'ui','style.css'),'utf8'),desktop=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8'),models=fs.readFileSync(path.join(root,'Library/Models.cs'),'utf8');
 assert.match(desktop,/take\.Name=\$"\{take\.Performer\} \{sequence:D2\}"/);assert.match(models,/public string Performer/);assert.match(models,/public static int Number/);
 assert.match(html,/id="takePerformerFilter"/);assert.match(app,/renderPerformerFilter/);assert.match(app,/project\.performerFilter/);assert.match(app,/Desktop \/ unnamed/);
 assert.match(css,/\.recordRemoteQr\{width:112px;height:112px/);assert.match(css,/\.recordRemoteQr img\{width:104px;height:104px/);
});

test('take song membership is an unambiguous green tick or red cross',()=>{
 const app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),css=fs.readFileSync(path.join(root,'ui','style.css'),'utf8');
 assert.match(app,/include=el\('button','takeInclude '\+\(included\?'included':'excluded'\),included\?'✓':'×'\)/);
 assert.match(app,/Included in song · click to exclude/);assert.match(app,/Excluded from song · click to include/);
 assert.match(css,/\.takeMeta \.takeInclude\.included\{color:#72ffa5/);assert.match(css,/\.takeMeta \.takeInclude\.excluded\{color:#ff7b86/);
});

test('First Draft Pocket keeps recording reachable while separating optional studio tools',()=>{
 const folder=path.join(root,'../android','app','src','main','java','design','dotterel','firstdraft','pocket');
 const activity=fs.readFileSync(path.join(folder,'MainActivity.java'),'utf8'),timeline=fs.readFileSync(path.join(folder,'TakeTimelineView.java'),'utf8');
 assert.match(activity,/names=\{"Studio","Lyrics","Session"\}/);
 assert.match(activity,/recording\|\|studioTab<2/);assert.match(activity,/STOP & SAVE/);
 assert.match(activity,/if\(saved==null\)\{readDeepLink\(getIntent\(\)\)/);
 const coldStart=activity.slice(activity.indexOf('void onCreate'),activity.indexOf('protected void onNewIntent'));
 assert.doesNotMatch(coldStart,/openExplore/);
 const drag=timeline.slice(timeline.indexOf('case MotionEvent.ACTION_DOWN'),timeline.indexOf('case MotionEvent.ACTION_UP'));
 assert.doesNotMatch(drag,/listener\.seek/);assert.match(timeline,/if\(!isEnabled\(\)/);
});

test('Studio sync follows only linked pages and remembers the selected writing on upload',()=>{
 const folder=path.join(root,'../android/app/src/main/java/design/dotterel/firstdraft/pocket');
 const client=fs.readFileSync(path.join(folder,'SessionClient.java'),'utf8');
 const activity=fs.readFileSync(path.join(folder,'MainActivity.java'),'utf8');
 const service=fs.readFileSync(path.join(folder,'StudioService.java'),'utf8');
 const native=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.match(client,/api\/studio/);assert.match(client,/integrity check/);
 assert.match(native,/remoteStudioState/);assert.match(fs.readFileSync(path.join(root,'Sync/StudioSync.cs'),'utf8'),/alternatives=l.Alternatives/);
 assert.match(activity,/optJSONArray\("alternatives"\)/);
 assert.match(service,/refreshSharedTakes\(mix\)/);assert.match(service,/asset\.id\.equals\(latestTakeId\)/);
 assert.match(service,/put\("writingId",selectedWriting\)/);
 assert.match(service,/metadata\.put\("words",page\.optString\("text"\)\)/);
 assert.match(client,/"writingId","start".*"words"/);assert.match(client,/begin\.put\(key,saved\.get\(key\)\)/);
 assert.match(native,/if\(linked\)take.AssignedWritingId/);
});

test('a paired Studio follows the last song opened while a previous request finishes',async()=>{
 const opened=[];
 let finish;
 const context={
  state:{mode:'record',project:{id:'first',phonePaired:true}},
  $:()=>({}),remoteTargetKind:'',remoteNativeShare:null,setRecordRemoteDock(){},
  remoteNativePreparing:new Promise(resolve=>{finish=resolve}),
  prepareRecordRemote:(id,dialog,force,automatic)=>opened.push([id,dialog,automatic])
 };
 require('node:vm').runInNewContext(desktop.slice(desktop.indexOf('let restoredPhoneProject'),desktop.indexOf('function scheduleRecordRemoteRetry')),context);
 context.renderRecordRemoteDock();
 context.state.project={id:'second',phonePaired:true};
 context.renderRecordRemoteDock();
 context.renderRecordRemoteDock();
 finish();
 await new Promise(resolve=>setImmediate(resolve));
 assert.deepEqual(opened,[['second',false,true]]);
 context.state.project={id:'third',phonePaired:false};
 context.renderRecordRemoteDock();
 await Promise.resolve();
 assert.equal(opened.length,1);
});

test('a phone instrumental request flushes the current writing before changing Windows songs',async()=>{
 const app=fs.readFileSync(path.join(root,'ui/app.js'),'utf8');
 const code=app.slice(app.indexOf(" if(m.type==='phoneSong'"),app.indexOf(" if(m.type==='remoteStatus'"));
 const actions=[];
 const context={m:{type:'phoneSong',from:'A',id:'B'},state:{mode:'record'},project:{id:'A'},
   flushWriting:async()=>actions.push('save'),request:(name,data)=>actions.push([name,data.from,data.id])};
 require('node:vm').runInNewContext(code,context);
 await new Promise(resolve=>setImmediate(resolve));
 assert.deepEqual(actions,['save',['selectProject','A','B']]);
 context.project.id='C';
 require('node:vm').runInNewContext(code,context);
 await new Promise(resolve=>setImmediate(resolve));
 assert.equal(actions.length,2);
});
