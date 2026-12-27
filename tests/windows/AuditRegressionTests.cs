using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

public static class AuditRegressionTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var catalog=new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson"));
        string home=catalog.Areas.Single(a=>a.Name=="Woolston").Id;
        var store=new LibraryStore(Path.Combine(root,"audit-fixes"));DateTime now=DateTime.UtcNow;
        using var service=new TerritoryService(store,catalog,()=>now);
        JsonElement Request(string action,object? args=null,string token="")=>JsonSerializer.SerializeToElement(new{action,args=args??new{},token});
        JsonElement Call(string action,object? args=null,string token="")=>JsonSerializer.SerializeToElement(service.Dispatch(Request(action,args,token)));
        bool Fails(Action action){try{action();return false;}catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException){return true;}}
        void FailedSave(Action action)
        {
            string before=Json.Encode(store.Data);
            using(var file=new FileStream(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))check(Fails(action),"A real locked metadata file rejects the requested commit");
            check(Json.Encode(store.Data)==before,"Failed community commits leave live profiles and world exactly unchanged");
        }
        string Register(string name)=>Call("register",new{username=name,name,salt=Convert.ToBase64String(new byte[16]),verifier=Convert.ToBase64String(new byte[32])}).GetProperty("token").GetString()!;
        string alice=Register("fix_alice"),bob=Register("fix_bob");
        string aid=Call("me",token:alice).GetProperty("id").GetString()!,bid=Call("me",token:bob).GetProperty("id").GetString()!;
        string host=service.DesktopSession(aid);
        object Claim()=>new{country="NZ",city="Christchurch",homeTerritoryId=home,confirmPermanent=true};
        FailedSave(()=>Call("onboard",Claim(),alice));Call("onboard",Claim(),alice);Call("onboard",Claim(),bob);
        check(new LibraryStore(store.Root).Data.Profiles.Single(p=>p.Id==aid).HomeTerritoryId==home,"Permanent home can retry after a failed save and survives reopening");
        FailedSave(()=>Call("profile",new{name="Uncommitted name"},alice));
        FailedSave(()=>Register("unsaved_account"));
        string Begin(string title="Regression voice",string voice="dry")=>Call("beginRecording",new{territoryId=home,title,beatId="southside",voice},alice).GetProperty("uploadId").GetString()!;
        string micPath=Path.Combine(root,"audit-mic.wav");
        TerritoryAudio.Write(micPath,new AudioData(Enumerable.Range(0,24000*4).Select(i=>(float)(.1*Math.Sin(2*Math.PI*130*i/24000d))).ToArray(),24000,1));
        byte[] bytes=File.ReadAllBytes(micPath);string hash=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        void Upload(string id,byte[] audio)
        {
            Call("sealCapture",new{uploadId=id,bytes=audio.Length,sha256=Convert.ToHexString(SHA256.HashData(audio)).ToLowerInvariant()},alice);
            for(int offset=0;offset<audio.Length;offset+=196608)Call("uploadChunk",new{uploadId=id,offset,data=Convert.ToBase64String(audio.Skip(offset).Take(196608).ToArray())},alice);
        }
        FailedSave(()=>Begin());string upload=Begin();
        FailedSave(()=>Call("sealCapture",new{uploadId=upload,bytes=bytes.Length,sha256=hash},alice));
        now=now.AddDays(2);alice=service.DesktopSession(aid);bob=service.DesktopSession(bid);host=alice;
        check(!Call("uploadStatus",new{uploadId=upload},alice).GetProperty("sealedCapture").GetBoolean(),"Unsealed home drafts survive two days offline and a new authenticated session");
        Upload(upload,bytes);
        using var server=new RemoteStudioServer(Path.Combine(AppContext.BaseDirectory,"remote"),_=>{}){RequestReadTimeout=TimeSpan.FromMilliseconds(350)};
        object gate=new();
        server.ExploreApi=r=>{lock(gate)return Task.FromResult<object?>(service.Dispatch(r));};
        server.ReviewAuthorization=(id,token)=>{lock(gate)return Task.FromResult(Call("authorizePreview",new{id},token).GetBoolean());};
        service.SetMedia(server.AddReviewAsset,server.RemoveReviewAsset,server.AddPrivateReviewAsset);
        string preview=Call("previewRecording",new{uploadId=upload},alice).GetProperty("url").GetString()!;
        using var http=new HttpClient();
        HttpStatusCode Get(string url,string token="",string? range=null)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,server.LocalUrl+url);
            if(token.Length>0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
            if(range!=null)request.Headers.TryAddWithoutValidation("Range",range);
            using var response=http.Send(request);return response.StatusCode;
        }
        check(Get(preview)==HttpStatusCode.Forbidden&&Get(preview,bob)==HttpStatusCode.Forbidden&&Get(preview,alice)==HttpStatusCode.OK,"Private audio requires the artist session on every HTTP request");
        check(Get(preview,alice,"bytes=0-99")==HttpStatusCode.PartialContent&&Get(preview,bob,"bytes=0-99")==HttpStatusCode.Forbidden,"Range requests cannot bypass private preview ownership");
        check(Get(preview,alice,"bytes=999999999-")==HttpStatusCode.RequestedRangeNotSatisfiable&&Get(preview,alice,"bytes=9-2")==HttpStatusCode.RequestedRangeNotSatisfiable,"Invalid and unsatisfiable ranges return 416 instead of clamped audio");
        FailedSave(()=>Call("publishRecording",new{uploadId=upload},alice));
        check(Get("api/review/recording-"+upload)==HttpStatusCode.NotFound,"A failed publication never exposes its staged audio through a public media URL");
        check(!Call("uploadStatus",new{uploadId=upload},alice).GetProperty("completed").GetBoolean(),"A failed publish never produces a false completed upload receipt");
        string recording=Call("publishRecording",new{uploadId=upload},alice).GetProperty("id").GetString()!;
        Call("publishRecording",new{uploadId=upload},alice);
        var reopened=new LibraryStore(store.Root);
        check(reopened.Data.Territories.Recordings.Count==1&&File.ReadAllBytes(reopened.PathFor(reopened.Data.Territories.Recordings[0].OriginalFile)).SequenceEqual(bytes),"Retrying publication commits exactly once and preserves the original bytes after restart");
        FailedSave(()=>Call("report",new{recordingId=recording,reason="Test report"},bob));
        FailedSave(()=>Call("block",new{profileId=aid},bob));
        using var rsa=RSA.Create(2048);string publicKey=Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        string device=Call("enrolDevice",new{publicKey},bob).GetProperty("deviceId").GetString()!;
        check(Fails(()=>Call("presenceChallenge",new{deviceId=device},bob)),"An arbitrary desktop-generated key cannot qualify for presence without host approval");
        string normalBob=Register("unprivileged_phone");
        check(Fails(()=>Call("approveDevice",new{deviceId=device,profileId=bid,approve=true},normalBob)),"A phone account cannot approve location devices");
        FailedSave(()=>Call("approveDevice",new{deviceId=device,profileId=bid,approve=true},host));
        Call("approveDevice",new{deviceId=device,profileId=bid,approve=true},host);
        var area=catalog.Get(home);double lat=0,lon=0;bool found=false;
        for(int y=1;y<20&&!found;y++)for(int x=1;x<20&&!found;x++){lat=area.South+(area.North-area.South)*y/20;lon=area.West+(area.East-area.West)*x/20;found=TerritoryCatalog.Contains(area,lat,lon)&&TerritoryCatalog.DistanceToBoundary(area,lat,lon)>80;}
        void Locate()
        {
            string nonce=Call("presenceChallenge",new{deviceId=device},bob).GetProperty("nonce").GetString()!;
            string payload=JsonSerializer.Serialize(new{latitude=lat,longitude=lon,accuracy=10,ageMs=0,mock=false});
            Call("presence",new{nonce,payload,signature=Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(nonce+"\n"+payload),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))},bob);
        }
        Locate();FailedSave(()=>Call("vote",new{recordingId=recording,territoryId=home},bob));
        string pending=Call("requestVote",new{recordingId=recording},bob).GetProperty("id").GetString()!;
        FailedSave(()=>Call("confirmVote",new{id=pending},bob));
        check(Call("voteStatus",new{id=pending},bob).GetProperty("status").GetString()=="pending","A failed vote commit also rolls back its phone confirmation receipt");
        Call("confirmVote",new{id=pending},bob);
        Call("approveDevice",new{deviceId=device,profileId=bid,approve=false},host);
        check(Fails(()=>Call("vote",new{recordingId=recording,territoryId=home},bob))&&!Call("rankings",new{territoryId=home},bob).GetProperty("canVote").GetBoolean(),"Revoking a device immediately invalidates its existing presence");
        Call("report",new{recordingId=recording,reason="Host review"},normalBob);string report=store.Data.Territories.Reports.Single().Id;
        FailedSave(()=>Call("moderate",new{id=report,remove=true},host));
        check(Get(preview,alice)==HttpStatusCode.OK,"A failed moderation save does not prematurely revoke playable audio");
        string publicUrl="api/review/recording-"+recording;
        Call("moderate",new{id=report,remove=true},host);
        check(Get(preview,alice)==HttpStatusCode.NotFound&&Get(publicUrl)==HttpStatusCode.NotFound&&Get(preview,alice,"bytes=0-9")==HttpStatusCode.NotFound,"Committed removal revokes public, private and ranged derivative URLs");

        string archive=Path.Combine(root,"complete-territories.musiclab");store.Backup(archive);
        var restore=new LibraryStore(Path.Combine(root,"audit-restore"));restore.Save();string restoreBefore=File.ReadAllText(restore.PathFor("library.json"));
        string missing=Path.Combine(root,"missing-territories.musiclab");using(var zip=ZipFile.Open(missing,ZipArchiveMode.Create))zip.CreateEntryFromFile(store.PathFor("library.json"),"library.json");
        check(Fails(()=>restore.Restore(missing))&&File.ReadAllText(restore.PathFor("library.json"))==restoreBefore,"Metadata-only territory backups are rejected before replacing the current library");
        foreach(string kind in new[]{"original","mix"})
        {
            string damaged=Path.Combine(root,"damaged-"+kind+".musiclab");File.Copy(archive,damaged);
            using(var zip=ZipFile.Open(damaged,ZipArchiveMode.Update))
            {
                string name=kind=="original"?store.Data.Territories.Recordings[0].OriginalFile:store.Data.Territories.Recordings[0].MixFile;
                var entry=zip.GetEntry(name)!;entry.Delete();using var output=zip.CreateEntry(name).Open();var corrupt=bytes.ToArray();corrupt[^1]^=1;output.Write(corrupt);
            }
            check(Fails(()=>restore.Restore(damaged))&&File.ReadAllText(restore.PathFor("library.json"))==restoreBefore,"Corrupt territory "+kind+" is rejected without replacing the live library");
        }
        restore.Restore(archive);check(restore.Data.Territories.Recordings.Count==1,"Complete territory backups restore originals, mixes and metadata together");
        var legacyStore=new LibraryStore(Path.Combine(root,"audit-legacy"));var project=legacyStore.Import(micPath);
        string sample=$"projects/{project.Id}/pocket/pads/00.wav";
        Directory.CreateDirectory(Path.GetDirectoryName(legacyStore.PathFor(sample))!);
        File.Copy(micPath,legacyStore.PathFor(sample));
        project.PhonePads.Add(new(){Index=0,File=sample,Name="Saved sound"});legacyStore.Save();
        var oldArchive=Path.Combine(root,"legacy-sounds.musiclab");legacyStore.Backup(oldArchive);legacyStore.Restore(oldArchive);
        check(legacyStore.Current!.PhonePads.Single().File==sample&&File.ReadAllBytes(legacyStore.PathFor(sample)).SequenceEqual(bytes),"Legacy project samples survive backup and restore");

        // A real message pump remains free while the service renders on its worker.
        string longMic=Path.Combine(root,"audit-long.wav");TerritoryAudio.Write(longMic,new AudioData(Enumerable.Range(0,24000*30).Select(i=>(float)(.1*Math.Sin(2*Math.PI*130*i/24000d))).ToArray(),24000,1));
        string renderId=Begin("Worker voice","hard_tune");Upload(renderId,File.ReadAllBytes(longMic));var renderRequest=Request("previewRecording",new{uploadId=renderId},alice);var job=service.PrepareRender(renderRequest)!;
        using var timer=new System.Windows.Forms.Timer{Interval=25};int ticks=0;long maxGap=0,last=0;var watch=Stopwatch.StartNew();timer.Tick+=(_,_)=>{long at=watch.ElapsedMilliseconds;if(last>0)maxGap=Math.Max(maxGap,at-last);last=at;ticks++;};timer.Start();
        var render=service.RenderAsync(job);while(!render.IsCompleted){Application.DoEvents();Thread.Sleep(5);}render.GetAwaiter().GetResult();timer.Stop();
        check(ticks>2&&maxGap<500,"Windows message-pump heartbeat continues during a 30-second hard-tune render");
        service.CompleteRender(renderRequest,job);watch.Restart();service.RenderAsync(job).GetAwaiter().GetResult();check(watch.ElapsedMilliseconds<250,"Identical previews reuse verified rendered audio");
        var changed=store.Data.Territories.Uploads.Single(u=>u.Id==renderId);changed.Title="Changed while rendering";
        check(Fails(()=>service.CompleteRender(renderRequest,job)),"A completed render cannot commit against a changed draft");
        var cancelJob=service.PrepareRender(renderRequest)!;var cancelRender=service.RenderAsync(cancelJob);Thread.Sleep(100);service.Dispose();
        check(Fails(()=>cancelRender.GetAwaiter().GetResult()),"Closing a world cancels an active audio render before it can commit");
        check(Fails(()=>service.CompleteRender(renderRequest,job)),"Closing or restoring the world prevents a stale render from committing");

        HttpDeadlines(server,check);
        check(!new Settings().StudioInternetFallback,"New and migrated settings default Studio internet fallback to off");
        StudioNetwork(legacyStore,check);
    }
    static void StudioNetwork(LibraryStore store,Action<bool,string> check)
    {
        var previousContext=SynchronizationContext.Current;
        using var window=new MainWindow(store);typeof(MainWindow).GetField("mode",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(window,"record");int starts=0;RemoteStudioServer? connector=null;
        window.StudioTunnelStarter=(host,progress)=>{starts++;connector=host;return Task.CompletedTask;};
        var method=typeof(MainWindow).GetMethod("HandleRemoteStudio",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        void Call(string command,object args)=>((Task<(bool,object?)>)method.Invoke(window,[command,JsonSerializer.SerializeToElement(args)])!).GetAwaiter().GetResult();
        object target=new{kind="record",id=store.Current!.Id};
        try
        {
            Call("remoteStart",target);Call("remoteStart",target);check(starts==0,"Actual Studio start and reopen make no connector call in LAN-only mode");
            Call("remoteInternet",new{enabled=true});check(starts==1&&new LibraryStore(store.Root).Data.Settings.StudioInternetFallback,"Explicit Studio internet opt-in starts the mocked connector and persists");
            Call("remoteStop",new{});Call("remoteStart",target);check(starts==2,"An explicitly saved internet preference applies when Studio reopens");
            Call("remoteInternet",new{enabled=false});check(connector!=null&&!connector.IsPubliclyReachable&&!store.Data.Settings.StudioInternetFallback,"Turning internet fallback off revokes the route and restores LAN-only state");
            Call("remoteStop",new{});Call("remoteStart",target);check(starts==2,"Disabling internet fallback prevents later connector downloads or starts");
            PairedTransport(window,store.Current!,check);
            LibraryBrowsing(window,store,check);
        }
        finally
        {
            Call("remoteStop",new{});
            typeof(MainWindow).GetMethod("StopTerritories",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,null);
            window.Dispose();SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }
    static void PairedTransport(MainWindow window,Project project,Action<bool,string> check)
    {
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var engineField=typeof(MainWindow).GetField("engine",flags)!;
        var handle=typeof(MainWindow).GetMethod("HandleMessage",flags)!;
        var kind=typeof(MainWindow).GetField("playKind",flags)!;
        var paused=typeof(MainWindow).GetField("remotePaused",flags)!;
        using var engine=new AudioEngine(48000,48000,()=>100_000_000);
        engineField.SetValue(window,engine);
        void Send(string command,object? args=null)
        {
            var message=JsonSerializer.Serialize(new{id="test",command,args=args??new{}});
            ((Task)handle.Invoke(window,[message])!).GetAwaiter().GetResult();
        }
        try
        {
            project.Anchor=.4;
            Send("remoteRecordControl",new{targetId=project.Id,action="output",mode="phone"});
            Send("play");
            check(engine.IsPlaying&&engine.OutputMuted&&Math.Abs(engine.Position-.4)<.01,
                "Paired desktop Play starts at the marker and respects phone-only output");
            Send("play");
            check(!engine.IsPlaying&&(bool)paused.GetValue(window)!,"Paired Play toggles to Pause, not Stop");
            Send("play");
            check(engine.IsPlaying&&!(bool)paused.GetValue(window)!,"Paired Pause resumes playback");
            Send("stop");
            check(!engine.IsPlaying&&!engine.OutputMuted&&!(bool)paused.GetValue(window)!&&engine.Position==project.Anchor,
                "Paired Stop returns to the marker and restores output for local previews");
            var beat=new AudioData(new float[48000],48000,1);
            kind.SetValue(window,"take");
            engine.Play(new MixSnapshot(beat,1,[],1),.1,.9,true);
            void Poll()=>Send("remoteRecordControl",new{targetId=project.Id,action="clock",position=.4,play=false,revision=4});
            Poll();Send("play");Poll();
            check(engine.PausedAt==.1&&!engine.IsPlaying,"An idle phone clock cannot interrupt or clear a paused Windows take");
            Send("play");Poll();
            check(engine.IsPlaying&&engine.ReadTransport().Loop==new AudioEngine.LoopRegion(.1,.9),
                "The desktop transport resumes its take loop with a phone paired");
            Send("stop");
        }
        finally{engineField.SetValue(window,null);}
    }
    static void LibraryBrowsing(MainWindow window,LibraryStore store,Action<bool,string> check)
    {
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        var engineField=typeof(MainWindow).GetField("engine",flags)!;
        var modeField=typeof(MainWindow).GetField("mode",flags)!;
        var handle=typeof(MainWindow).GetMethod("HandleMessage",flags)!;
        var native=typeof(AudioEngine).GetField("playback",flags)!;
        using var engine=new AudioEngine(48000,48000,()=>100_000_000);
        var project=store.Current!;
        var oldTakes=project.Takes;
        var oldNotes=store.Data.Writings;
        var oldLink=project.WritingId;bool visible=project.LyricsVisible;
        var oldMode=modeField.GetValue(window);
        var song=new Writing{Title="Song link",Text=new string('X',330),OriginalBpm=92.1};
        var alt=new Writing{Title="Verse",Text="A second lyric"};
        var unused=new Writing{Title="Deleted",Text="Only on deleted takes"};
        var empty=new Writing{Title="Empty",Text="  "};
        var take=new Take{Name="First voice",File=project.BeatFile,Duration=project.Duration,TrimEnd=project.Duration,
            Included=true,Favourite=true,AssignedWritingId=alt.Id,RecordedBpm=88.4,DraftWritingId=empty.Id};
        var track=new{kind="project",id=project.Id};
        void Send(string command,object? args=null)
        {
            var message=Json.Encode(new{id="test",command,args=args??new{}});
            ((Task)handle.Invoke(window,[message])!).GetAwaiter().GetResult();
        }
        JsonElement Query(string method,object args)=>JsonSerializer.SerializeToElement(
            typeof(MainWindow).GetMethod(method,flags)!.Invoke(window,[JsonSerializer.SerializeToElement(args)]),Json.Options);
        float Level()=>((AudioEngine.Playback)native.GetValue(engine)!).Mix.Sample(.102,0);
        try
        {
            modeField.SetValue(window,"library");
            engineField.SetValue(window,engine);
            store.Data.Writings=[song,alt,unused,empty];
            project.WritingId=song.Id;
            project.Takes=[take,new Take{Deleted=true,AssignedWritingId=unused.Id},new Take{AssignedWritingId=alt.Id,DraftWritingId=song.Id}];
            var lyrics=Query("LibraryLyrics",track);
            check(lyrics.GetArrayLength()==2&&lyrics[0].GetProperty("id").GetString()==song.Id&&
                lyrics[0].GetProperty("text").GetString()!.Length==330&&lyrics[0].GetProperty("tempo").GetDouble()==92.1&&
                lyrics[1].GetProperty("source").GetString()==take.Name&&lyrics[1].GetProperty("tempo").GetDouble()==88.4,
                "Library lyrics include the song and distinct live take writings with their original tempos");
            var summary=JsonSerializer.SerializeToElement(typeof(MainWindow).GetMethod("LibrarySummary",
                System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.Invoke(null,[project,store.Data.Writings.ToDictionary(w=>w.Id)]),Json.Options);
            check(summary.GetProperty("excerpt").GetString()!.Length==301&&summary.GetProperty("notes").GetInt32()==2&&summary.GetProperty("favourites").GetInt32()==1,
                "Library rows use a bounded writing excerpt and exclude deleted takes");
            project.LyricsVisible=false;
            var show=typeof(MainWindow).GetMethod("ShowLibraryWriting",flags)!;
            show.Invoke(window,[project,alt.Id]);
            check(project.LyricsVisible&&project.WritingId==song.Id&&
                (string?)typeof(MainWindow).GetProperty("TakeWritingId",flags)!.GetValue(window)==alt.Id,
                "Opening a take lyric from the book leaves the song writing linked and opens the right sidebar");
            var waves=Query("LibraryWaves",new{tracks=Enumerable.Repeat(track,18)});
            check(waves.GetArrayLength()==16&&Convert.FromBase64String(waves[0].GetProperty("peaks").GetString()!).Length==project.Peaks.Length,
                "Library waveforms use compact saved peaks in batches of at most sixteen");
            Send("libraryPlay",new{track.kind,track.id,position=1.1,beatOnly=true});
            check(engine.IsPlaying&&Math.Abs(engine.Position-1.1)<.001,"Library seek starts at the clicked point");
            float beat=Level();
            Send("libraryPreviewMix",new{track.id,beatOnly=false});
            check(Math.Abs(Level()-beat)>.001&&take.Included&&Math.Abs(engine.Position-1.1)<.001,
                "Library can bring included vocals back without moving the playhead or editing the song");
            Send("libraryPlay",track);
            check(!engine.IsPlaying&&engine.PausedAt==1.1,"Library Play pauses without resetting the preview");
            Send("libraryPlay",track);
            check(engine.IsPlaying&&engine.Position==1.1,"Library resumes a paused preview");
            Send("libraryPlay",new{track.kind,track.id,position=.75,beatOnly=true});
            check(engine.IsPlaying&&engine.Position==.75&&Level()==beat&&take.Included,
                "Seeking a playing song preserves beat-only listening and take choices");
            Send("libraryStop");
            check(!engine.IsPlaying&&engine.Position==0&&engine.PausedAt==null&&typeof(MainWindow).GetField("libraryPlayingId",flags)!.GetValue(window)==null,
                "Library Stop clears the preview and its position");
            modeField.SetValue(window,"record");
            check(Query("LibraryLyrics",track).GetArrayLength()==0&&Query("LibraryWaves",new{tracks=new[]{track}}).GetArrayLength()==0,
                "Closed Library ignores late requests for lyrics and waveform data");
        }
        finally
        {
            engineField.SetValue(window,null);modeField.SetValue(window,oldMode);
            store.Data.Writings=oldNotes;project.WritingId=oldLink;project.LyricsVisible=visible;project.Takes=oldTakes;
        }
    }
    static void HttpDeadlines(RemoteStudioServer server,Action<bool,string> check)
    {
        var uri=new Uri(server.LocalUrl);
        bool Closed(TcpClient client){try{using var wait=new CancellationTokenSource(2000);return client.GetStream().ReadAsync(new byte[1],wait.Token).AsTask().GetAwaiter().GetResult()==0;}catch(IOException){return true;}}
        using(var header=new TcpClient())
        {
            header.Connect(System.Net.IPAddress.Loopback,uri.Port);header.GetStream().Write(Encoding.ASCII.GetBytes("GET "));Thread.Sleep(600);
            check(Closed(header),"A stalled HTTP header is disconnected within its async deadline");
        }
        using(var body=new TcpClient())
        {
            body.Connect(System.Net.IPAddress.Loopback,uri.Port);body.GetStream().Write(Encoding.ASCII.GetBytes($"POST {uri.AbsolutePath}api/explore HTTP/1.1\r\nHost: localhost\r\nContent-Length: 50\r\n\r\n"));Thread.Sleep(600);
            check(Closed(body),"A stalled HTTP body is disconnected within its async deadline");
        }
        using var abandoned=new TcpClient();abandoned.Connect(System.Net.IPAddress.Loopback,uri.Port);abandoned.GetStream().Write(Encoding.ASCII.GetBytes("GET "));
        SpinWait.SpinUntil(()=>server.ActiveConnections>0,1000);server.Dispose();
        check(Closed(abandoned)&&SpinWait.SpinUntil(()=>server.ActiveConnections==0,2000),"Stopping the host closes active sockets and drains request tasks");
    }
}
