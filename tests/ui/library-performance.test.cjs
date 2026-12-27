'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.join(__dirname,'../../src/windows'),html=fs.readFileSync(path.join(root,'ui','index.html'),'utf8'),library=fs.readFileSync(path.join(root,'ui','library.js'),'utf8'),desktop=fs.readFileSync(path.join(root,'ui','creative-hubs.js'),'utf8'),app=fs.readFileSync(path.join(root,'ui','app.js'),'utf8'),native=fs.readFileSync(path.join(root,'Shell/MainWindow.cs'),'utf8'),nativeMetadata=fs.readFileSync(path.join(root,'Shell/MainWindow.Metadata.cs'),'utf8'),nativeMedia=fs.readFileSync(path.join(root,'Shell/MainWindow.CreativeHub.cs'),'utf8'),coverService=fs.readFileSync(path.join(root,'Library/CoverArtService.cs'),'utf8'),log=fs.readFileSync(path.join(root,'Infrastructure/AppLog.cs'),'utf8');

test('Library keeps a first-class player, search and selection across ten switchable views',()=>{
 const views=fs.readFileSync(path.join(root,'ui','library-views.js'),'utf8');
 const model=require('../../src/windows/ui/library-model.js');
 assert.ok(html.indexOf('id="libraryMode"')<html.indexOf('id="recordMode"'));
 assert.match(html,/id="musicLibraryList"[^>]+role="listbox"/);
 assert.equal(new Set(model.layouts.map(([id])=>id)).size,10);
 assert.equal(model.layouts[0][0],'desk');
 for(const [id] of model.layouts)assert.ok(views.includes('function '+id+'(c)'));
 for(const id of ['layoutPrev','layoutNext','layoutChoose','librarySearch','libraryPlayPause','libraryBeatOnly','libraryShuffle','libraryRepeat'])assert.ok(html.includes('id="'+id+'"'));
 assert.match(library,/localStorage\.setItem\(storage,JSON.stringify\(\{layout/);
 assert.match(views,/ondblclick=.*c\.open/);
 assert.match(library,/key==='f3'.*key==='j'/);
 for(const field of ['Title','Artist','Album','BPM','Key','Takes','Time'])assert.ok(views.includes("'"+field+"'"));
});

test('preview requests stay local, bounded and independent of phone mix commands',()=>{
 const art=fs.readFileSync(path.join(root,'ui','library-art.js'),'utf8'),nativeLibrary=fs.readFileSync(path.join(root,'Shell/MainWindow.Library.cs'),'utf8');
 const remote=fs.readFileSync(path.join(root,'Shell/MainWindow.Remote.cs'),'utf8');
 assert.match(art,/IntersectionObserver/);assert.match(art,/pending\.values\(\)\)\.slice\(0,16\)/);
 assert.match(nativeLibrary,/EnumerateArray\(\)\.Take\(16\)/);
 assert.match(nativeLibrary,/CompactPeaks\(project\.Peaks\)/);
 assert.doesNotMatch(nativeLibrary,/AudioData\.Load|File\.Read/);
 assert.match(native,/case "libraryPreviewMix"/);assert.match(remote,/case "libraryMix"/);
 assert.doesNotMatch(remote,/case "libraryPreviewMix"/);
});

test('Library metadata studio previews, batches and safely embeds reversible changes',()=>{
 assert.match(html,/Edit metadata/);assert.match(html,/Export tagged copy/);assert.match(html,/Missing metadata/);assert.match(html,/Needs review/);
 assert.match(library,/event\.shiftKey/);assert.match(library,/event\.ctrlKey/);assert.match(library,/Review changes/);assert.match(library,/metadataDiff/);
 for(const action of ['trim','case','featured','albumArtist','common','number'])assert.ok(library.includes(`data-meta-action="${action}"`));
 for(const command of ['libraryMetadataDetail','libraryMetadataSearch','libraryMetadataApply','libraryMetadataUndo','libraryMetadataExport'])assert.ok(nativeMetadata.includes(`"${command}"`));
 assert.match(nativeMetadata,/metadata-undo/);assert.match(nativeMetadata,/AudioData\.Load\(path\)/);assert.match(nativeMetadata,/File\.Copy\(item\.BackupFile/);
 const service=fs.readFileSync(path.join(root,'Library/AudioMetadataService.cs'),'utf8');assert.match(service,/api\.deezer\.com\/search\/track/);assert.match(service,/musicbrainz\.org\/ws\/2\/recording/);assert.doesNotMatch(service,/WritableExtensions[\s\S]{0,180}"\.m4a"/);
});

test('stem previews use transport controls without per-stem frequency canvases',()=>{
 assert.match(desktop,/dataset\.stemPreview/);assert.match(desktop,/toggleStemPreview/);assert.match(desktop,/stopStemPreview/);
 assert.doesNotMatch(desktop,/stemWave|drawStemWaves/);
 const projection=native.slice(native.indexOf('stemSets=x.StemSets'),native.indexOf('settings=store.Data.Settings,currentProjectId'));
 assert.doesNotMatch(projection,/stem\.Peaks|stem\.Spectrum/);
});

test('stem playback releases media and rate-limits drift correction instead of flooding WAV range requests',()=>{
 assert.match(desktop,/function releaseStemAudio/);assert.match(desktop,/audio\.removeAttribute\('src'\)/);assert.match(desktop,/remoteAudioSources\.delete\(audio\)/);
 assert.match(desktop,/audio\.preload='none'/);assert.match(desktop,/stemSyncAfter=now\+2000/);assert.match(desktop,/Math\.abs\(stem\.currentTime-audio\.currentTime\)>\.75/);
 assert.doesNotMatch(desktop,/Math\.abs\(stem\.currentTime-audio\.currentTime\)>\.07/);
});

test('large creative data is lazy and inactive workspaces do not rebuild',()=>{
 const inspirationProjection=native.slice(native.indexOf('inspirations='),native.indexOf('settings=store.Data.Settings,profile='));
 assert.doesNotMatch(inspirationProjection,/x\.Lyrics|x\.Notes|x\.AudioPeaks|x\.AudioSpectrum/);
 assert.match(nativeMedia,/case "inspoDetail"/);assert.match(desktop,/inspoDetailCache/);
 assert.match(native,/CompactPeaks/);assert.match(app,/hydrateProjectWaveforms/);
 assert.match(desktop,/if\(state\.mode==='inspo'\)renderInspoHub\(\);/);
 assert.match(app,/if\(state\.mode==='record'\).*else if\(state\.mode==='write'\).*else if\(state\.mode==='library'/);
 for(const command of ['inspoUploadChunk','remoteTakeChunk'])assert.ok(native.includes('"'+command+'"'));
});

test('inspiration covers use revision-safe files and cache-busted URLs',()=>{
 assert.match(native+nativeMetadata,/coverUrl=VersionedLibraryMediaUrl\((?:x\.CoverFile|m\.CoverFile)\)/);
 assert.match(nativeMedia,/cover-\{Guid\.NewGuid\(\):N\}/);
 assert.match(nativeMedia,/CommitCover\(song/);assert.match(nativeMedia,/store\.Save\(\);[\s\S]*File\.Delete\(store\.PathFor\(previous\)\)/);
 assert.match(desktop,/inspoCoverActions/);assert.match(desktop,/Find cover/);assert.match(desktop,/Choose image/);assert.match(desktop,/inspoCoverSearch/);assert.match(desktop,/inspoCoverSet/);
 assert.match(desktop,/startCoverSearchProgress/);assert.match(desktop,/aria-valuenow/);assert.match(desktop,/usually 3–15s/);assert.match(desktop,/taking longer than usual/);assert.match(desktop,/stopCoverSearchProgress/);
 assert.match(fs.readFileSync(path.join(root,'ui','style.css'),'utf8'),/coverFinderProgressTrack/);
 assert.match(coverService,/musicbrainz\.org\/ws\/2\/release-group/);assert.match(coverService,/coverartarchive\.org\/release-group/);assert.match(coverService,/MusicBrainz · Cover Art Archive/);
 assert.match(coverService,/api\.deezer\.com\/search\/album/);assert.match(coverService,/\.dzcdn\.net/);assert.match(coverService,/coverData, "Deezer"/);
 assert.match(coverService,/upgradeTrustedHttp: true/);assert.match(coverService,/Scheme = Uri\.UriSchemeHttps/);
 assert.match(desktop,/Cover search sends only the artist and album title to MusicBrainz and Deezer/);
});

test('copying inspiration lyrics excludes study controls and confirms the copy',()=>{
 assert.match(desktop,/selectedInspoText/);assert.match(desktop,/\.inspoLineCount,\.inspoLineNote/);assert.match(desktop,/clipboardData\.setData\('text\/plain',value\)/);
 assert.match(desktop,/Lyrics copied · study controls were left out\./);assert.match(desktop,/copyInspoLyrics/);
});

test('Studio has no profile controls and preserves legacy writing ownership data',()=>{
 const accounts=fs.readFileSync(path.join(root,'Community/ProfileAccounts.cs'),'utf8'),models=fs.readFileSync(path.join(root,'Library/Models.cs'),'utf8');
 assert.doesNotMatch(app,/profileButton\.id|profileCreate|profileLogin|profileClaimWritings/);
 assert.match(accounts,/Rfc2898DeriveBytes\.Pbkdf2/);assert.match(accounts,/HMACSHA256\.HashData/);assert.match(accounts,/CryptographicOperations\.FixedTimeEquals/);
 assert.match(accounts,/PhonePayload/);assert.doesNotMatch(accounts,/PasswordHash\s*=\s*password/);assert.match(models,/OwnerProfileId/);
});

test('diagnostics are bounded and exposed from Settings',()=>{
 assert.match(html,/id="openLogs"/);assert.match(native,/case "openLogs"/);assert.match(native,/ProcessFailed/);assert.match(native,/slow-command/);assert.match(native,/bridge-payload/);
 assert.match(log,/MaxBytes=2\*1024\*1024/);assert.match(log,/Pending\.Count>2000/);assert.match(log,/last-crash\.txt/);assert.match(log,/workingMB=/);
});
