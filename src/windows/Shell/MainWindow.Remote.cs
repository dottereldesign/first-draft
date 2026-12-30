using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QRCoder;

namespace MusicLab;

public sealed partial class MainWindow
{
    sealed class RemoteTakeUpload(string file,long expected,string kind,string targetId,double start,bool timingReliable,string performer,string recordingMode,bool hardwareAec)
    {
        public string Title {get;init;}="";
        public string? Words {get;init;}
        public bool LoopTake {get;init;}
        public int Pass {get;init;}
        public int Part {get;init;}
        public string File { get; }=file;public long Expected { get; }=expected;public string Kind { get; }=kind;public string TargetId { get; }=targetId;public double Start { get; }=start;public bool TimingReliable { get; }=timingReliable;public string Performer { get; }=performer;public string RecordingMode { get; }=recordingMode;public bool HardwareAec { get; }=hardwareAec;public string AudioHash {get;init;}="";public string BeatHash {get;init;}="";public string WritingId { get; init; }="";public long Written { get; set; }public Stopwatch Started { get; }=Stopwatch.StartNew();
    }
    RemoteStudioServer? remoteStudio;
    string remoteStudioTargetKind="",remoteStudioTargetId="";
    bool remoteRecordTransportSeen,remoteRecordPlaying,remotePaused,remotePhoneOutput;
    double remoteRecordPosition,remoteDesktopPosition;
    long remoteRecordPositionAt,remoteDesktopTransportRevision;
    bool remoteDesktopPlaying;
    readonly Dictionary<string,RemoteTakeUpload> remoteTakeUploads=[];
    readonly Dictionary<string,object> remoteTakeResults=[];
    readonly HashSet<string> remoteConnectedClients=[];
    readonly Dictionary<string,(string ProfileId,DateTime Expires)> remoteProfileChallenges=[];
    const int RemoteTakeChunkLimit=96*1024;
    internal Func<RemoteStudioServer,Action<string>,Task> StudioTunnelStarter=(source,progress)=>source.StartTunnel(progress);

    async Task<(bool Handled,object? Result)> HandleRemoteStudio(string command,JsonElement a)
    {
        switch(command)
        {
            case "remoteStart":
            {
                string kind=S(a,"kind","inspo"),targetId=S(a,"id"),name;RemoteStudioNativeSession native;
                AppLog.Write("pocket-session",$"requested kind={kind} target={ShortId(targetId)} mode={mode}");
                if(kind=="record")
                {
                    var project=store.Data.Projects.Find(x=>x.Id==targetId)??throw new InvalidDataException("That recording project is no longer available.");
                    if(mode!="record"||store.Current?.Id!=project.Id)throw new InvalidOperationException("Open that project in Studio before starting its phone remote.");
                    if(string.IsNullOrWhiteSpace(project.BeatFile))throw new InvalidOperationException("Import an instrumental before opening the phone remote.");
                    string beat=RequiredLibraryFile(project.BeatFile,"The project instrumental is missing. Re-import it from Library."),cover=OptionalLibraryFile(project.Metadata?.CoverFile,"project cover");
                    name=project.Name;string lyrics=store.Data.Writings.Find(x=>x.Id==project.WritingId)?.Text??"";
                    var assets=new List<RemoteStudioNativeAsset>();
                    foreach(var take in project.Takes.Where(x=>x.Included&&!x.Deleted)){string file=OptionalLibraryFile(TakeAudioFile(take),"included take "+ShortId(take.Id));if(file.Length>0)assets.Add(new("take-"+take.Id,"take",take.Name,file,take.Start+take.TrimStart,take.TrimStart,Math.Max(0,take.TrimEnd-take.TrimStart),(take.Role=="instrument"?1:project.VocalGain)*take.Gain,true,"takes"));}
                    native=new(kind,targetId,name,beat,project.Duration,project.Bpm,lyrics,cover,assets,StudioSync.MixId(project));
                }
                else if(kind=="inspo")
                {
                    var song=Inspiration(targetId);if(string.IsNullOrWhiteSpace(song.AudioFile))throw new InvalidOperationException("Attach audio before opening the phone remote.");name=song.Title;var set=song.StemSets.OrderByDescending(x=>x.Created).FirstOrDefault();bool anySolo=set?.Stems.Any(x=>x.Solo)==true;
                    var assets=new List<RemoteStudioNativeAsset>();int index=0;foreach(var stem in set?.Stems??[]){string file=OptionalLibraryFile(stem.File,"stem "+stem.Name);if(file.Length>0)assets.Add(new($"stem-{index}","stem",stem.Name,file,Duration:stem.Duration,Gain:(set?.MasterGain??1)*stem.Gain,Enabled:!stem.Muted&&(!anySolo||stem.Solo),Group:"stems"));index++;}
                    string cover=OptionalLibraryFile(string.IsNullOrWhiteSpace(song.Metadata?.CoverFile)?song.CoverFile:song.Metadata.CoverFile,"inspiration cover"),beat=RequiredLibraryFile(song.AudioFile,"That inspiration audio is missing. Attach it again.");native=new(kind,targetId,$"{song.Title} · {song.Artist}",beat,song.AudioDuration,0,song.Lyrics,cover,assets);
                }
                else throw new InvalidDataException("Unknown phone remote target.");
                if(remoteStudio?.IsRunning==true&&remoteStudioTargetKind==kind&&remoteStudioTargetId==targetId)return (true,RemoteShare(remoteStudio,name,kind));
                StopRemoteStudio();RemoteStudioServer? next=null;
                try
                {
                    string pairingPath=RemoteStudioPairing.SessionPath(store.Root,kind,targetId);
                    var pairing=RemoteStudioPairing.Load(pairingPath);pairing.Kind=kind;pairing.TargetId=targetId;
                    string pocketPath=Path.Combine(AppContext.BaseDirectory,"mobile","FirstDraftPocket.apk");
                    var pocketApp=File.Exists(pocketPath)?new RemoteStudioNativeApp(pocketPath,42,"0.32.0")
                    {
                        ReleaseNotes="Import beats on your phone, loop hands-free and keep each pass. Save a delivery with its words in Voice Stash."
                    }:null;

                    next=new RemoteStudioServer(Path.Combine(AppContext.BaseDirectory,"remote"),value=>RemoteAnswer(next,value),nativeSession:native,nativeApi:(command,args)=>RemoteNativeApi(next,command,args),nativeApp:pocketApp,activity:value=>RemoteProgress(next,value),pairing:pairing);
                    pairing.Save(pairingPath);if(kind=="record")startPhoneSession=false;remoteStudio=next;remoteStudioTargetKind=kind;remoteStudioTargetId=targetId;
                    AppLog.Write("pocket-session",$"prepared trace={next.TraceId} kind={kind} target={ShortId(targetId)} assets={native.Assets?.Count??0} cover={!string.IsNullOrWhiteSpace(native.CoverPath)} audioBytes={new FileInfo(native.AudioPath).Length}");
                    if(!B(a,"automatic")&&store.Data.Settings.StudioInternetFallback)_=OpenRemoteInternetFallback(next,name,kind);return (true,RemoteShare(next,name,kind));
                }
                catch{if(ReferenceEquals(remoteStudio,next)){remoteStudio=null;remoteStudioTargetKind=remoteStudioTargetId="";}next?.Dispose();throw;}
            }
            case "remoteOffer":
                if(remoteStudio==null)throw new InvalidOperationException("Start the phone remote again.");remoteStudio.SetOffer(S(a,"offer"));return (true,null);
            case "remoteStop":StopRemoteStudio();return (true,null);
            case "remoteInternet":
            {
                bool previous=store.Data.Settings.StudioInternetFallback,enabled=B(a,"enabled");
                store.Data.Settings.StudioInternetFallback=enabled;
                try{store.Save();}catch{store.Data.Settings.StudioInternetFallback=previous;throw;}
                if(remoteStudio is {} host)
                {
                    if(enabled)_=OpenRemoteInternetFallback(host,"First Draft Pocket",remoteStudioTargetKind);
                    else host.StopTunnel();
                    return (true,RemoteShare(host,"First Draft Pocket",remoteStudioTargetKind));
                }
                return (true,new{internetEnabled=enabled});
            }
            case "remoteReset":
                startPhoneSession=false;
                StopRemoteStudio();File.Delete(RemoteStudioPairing.SessionPath(store.Root,S(a,"kind","record"),S(a,"id")));return (true,null);
            case "remoteRecordTransport":
                RemoteRecordProject();remoteRecordTransportSeen=true;return (true,RemoteDesktopTransportState());
            case "remoteProfileChallenge":
            {
                var profile=ProfileAccounts.Find(store.Data,S(a,"username"));string challenge=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();remoteProfileChallenges[challenge]=(profile.Id,DateTime.UtcNow.AddMinutes(2));
                if(profile.PasswordHash.Length==0)throw new InvalidOperationException("Use Continue with Google for this profile.");
                foreach(var stale in remoteProfileChallenges.Where(x=>x.Value.Expires<DateTime.UtcNow).Select(x=>x.Key).ToArray())remoteProfileChallenges.Remove(stale);
                return (true,new{challenge,salt=profile.PasswordSalt,iterations=profile.PasswordIterations,algorithm="PBKDF2-HMAC-SHA256"});
            }
            case "remoteProfileLogin":
            {
                string challenge=S(a,"challenge"),proof=S(a,"proof");if(!remoteProfileChallenges.Remove(challenge,out var pending)||pending.Expires<DateTime.UtcNow)throw new InvalidOperationException("That profile login expired. Try again.");
                var profile=store.Data.Profiles.Find(x=>x.Id==pending.ProfileId)??throw new InvalidOperationException("That profile no longer exists.");if(!ProfileAccounts.VerifyProof(profile,challenge,proof))throw new InvalidOperationException("The password is incorrect.");
                AppLog.Write("pocket-profile",$"signed-in profile={ShortId(profile.Id)} writings={store.Data.Writings.Count(x=>x.OwnerProfileId==profile.Id)}");return (true,ProfileAccounts.PhonePayload(store.Data,profile));
            }
            case "remoteGoogleChallenge":
                EnsureTerritories();return (true,territoryService!.BeginGoogle(JsonSerializer.SerializeToElement(new{platform="android"}),""));
            case "remoteGoogleLogin":
            {
                EnsureTerritories();var service=territoryService!;var attempt=service.ConsumeGoogle(a);
                var identity=await GoogleTokenVerifier.Verify(S(a,"idToken"),attempt.Audience,attempt.Nonce);
                var result=JsonSerializer.SerializeToElement(service.CompleteGoogle(attempt,identity));
                return (true,service.GooglePhonePayload(result.GetProperty("token").GetString()!));
            }
            case "remoteRecordControl":
            {
                var project=RemoteRecordProject();
                // Never let the previous song's clock seek or mute the newly opened beat.
                if(S(a,"targetId")!=project.Id)return (true,new{targetId=project.Id});
                string action=S(a,"action"),client=Clean(S(a,"clientId"),80,"guest"),performer=Clean(S(a,"performer"),60,"Guest");
                if(remoteConnectedClients.Add(client)){AppLog.Write("pocket-session",$"connected trace={remoteStudio?.TraceId??"none"} client={ShortId(client)} performer={performer} action={action}");Post(new{type="remoteStatus",status="connected",message=$"{performer} connected",targetId=project.Id});}
                switch(action)
                {
                    case "disconnect":
                        engine!.OutputMuted=false;
                        if(playKind=="remote-song")engine.Stop();
                        remotePhoneOutput=remotePaused=remoteRecordTransportSeen=remoteRecordPlaying=false;
                        remoteConnectedClients.Remove(client);
                        return (true,new{ok=true});
                    case "output":
                        remotePhoneOutput=S(a,"mode","both")=="phone";remoteRecordTransportSeen=true;
                        if(!LocalPlaybackActive)engine!.OutputMuted=remotePhoneOutput&&remoteRecordPlaying;
                        break;
                    case "play":
                        AcceptRemoteRecordTransport(project,N(a,"position",RemoteRecordTransportPosition(project)),!remoteRecordPlaying);return (true,RemoteDesktopTransportState());
                    case "seek":
                    case "clock":
                        // A phone clock captured before a laptop command must not
                        // undo that newer command while its response is in flight.
                        if(action=="clock"&&LocalPlaybackActive)return (true,RemoteDesktopTransportState());
                        if(!a.TryGetProperty("revision",out _)||(long)N(a,"revision")>=remoteDesktopTransportRevision)AcceptRemoteRecordTransport(project,N(a,"position"),B(a,"play",remoteRecordPlaying));return (true,RemoteDesktopTransportState());
                    case "loop":
                    {
                        project.Loop=B(a,"enabled")&&project.LoopEnd-project.LoopStart>.02;store.Save();
                        PushState();PushTransport();return (true,RemoteDesktopTransportState());
                    }
                    default:throw new InvalidDataException("Unknown phone transport command.");
                }
                PushTransport();return (true,RemoteDesktopTransportState());
            }
            case "remoteTakeBegin":
            {
                if(remoteStudio==null||!remoteStudio.IsRunning)throw new InvalidOperationException("That phone session has ended. Pair again.");
                string id=S(a,"uploadId"),kind=remoteStudioTargetKind,targetId=kind=="record"?S(a,"targetId"):remoteStudioTargetId;
                string beatHash=S(a,"beatHash"),audioHash=S(a,"audioHash");
                long size=(long)N(a,"size");
                if(B(a,"instrumental"))
                {
                    if(kind!="record"||beatHash!=audioHash)throw new InvalidDataException("Open Studio before importing a beat.");
                    PocketInstrumental.ValidateRequest(targetId,id,size,beatHash);
                    kind="instrumental";
                    var priorBeat=store.Data.Projects.Find(x=>x.Id==targetId);
                    if(priorBeat!=null)
                    {
                        if(RemoteStudioServer.MediaHash(store.PathFor(priorBeat.BeatFile))!=beatHash)
                            throw new InvalidDataException("This song already has a different instrumental.");
                        remoteTakeResults[id]=new{projectId=targetId,beatHash};
                        return(true,new{completed=true,offset=size});
                    }
                }
                if(kind=="record"){
                    var song=store.Data.Projects.Find(x=>x.Id==targetId)??throw new InvalidDataException("Song unavailable. Recording retained on phone.");
                    if((targetId!=remoteStudioTargetId||beatHash.Length>0)&&beatHash!=RemoteStudioServer.MediaHash(store.PathFor(song.BeatFile)))
                        throw new InvalidDataException("The instrumental changed. Recording retained on phone.");
                    if(engine?.IsRecording==true||ending)throw new InvalidOperationException("Windows is recording.");
                }
                double duration=kind=="instrumental"?0:RemoteTargetDuration(kind,targetId),start=Math.Clamp(N(a,"start"),kind=="record"?-2:0,duration);
                if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[A-Za-z0-9_-]{8,80}\z"))throw new InvalidDataException("That phone take ID was invalid.");if(kind!="instrumental"&&(size is <45 or >120*1024*1024))throw new InvalidDataException("The transfer part is too large. Update First Draft Pocket.");
                if(remoteTakeResults.ContainsKey(id))return (true,new{completed=true,offset=size});
                if(kind=="record")
                {
                    var project=store.Data.Projects.Find(x=>x.Id==targetId)!;var prior=project.Takes.Find(t=>t.RemoteUploadId==id);
                    // v0.2 phones could lose the final acknowledgement after the desktop had safely
                    // committed a take. Match those legacy retries by exact byte count and start time.
                    if(audioHash.Length==0)prior??=project.Takes.Find(t=>string.IsNullOrEmpty(t.RemoteUploadId)&&t.TimingWarning&&Math.Abs(t.Start-start)<.002&&File.Exists(store.PathFor(t.File))&&new FileInfo(store.PathFor(t.File)).Length==size);
                    if(prior is not null)
                    {
                        if(audioHash.Length>0&&RemoteStudioServer.MediaHash(store.PathFor(prior.File))!=audioHash)throw new InvalidDataException("Recording identity mismatch.");
                        if(prior.RemoteUploadId!=id){prior.RemoteUploadId=id;store.Save();PushState();}object priorResult=RecordPhoneResult(project,prior);remoteTakeResults[id]=priorResult;return (true,new{completed=true,offset=size});
                    }
                }
                if(remoteTakeUploads.TryGetValue(id,out var existing))
                {
                    if(B(a,"resume")&&existing.Expected==size&&existing.Kind==kind&&existing.TargetId==targetId&&existing.AudioHash==audioHash&&existing.BeatHash==beatHash)return (true,new{offset=existing.Written,chunkLimit=RemoteTakeChunkLimit});
                    remoteTakeUploads.Remove(id);try{File.Delete(existing.File);}catch{}
                }
                string folder=kind is "record" or "instrumental"?Path.Combine(store.Root,"pending"):Path.Combine(store.Root,"inspo",targetId,"remote");Directory.CreateDirectory(folder);string file=Path.Combine(folder,"remote-"+id+".partial.wav");
                string recordingMode=S(a,"recordingMode","raw");if(recordingMode is not ("raw" or "headphones" or "speaker_clean"))recordingMode="raw";
                if(File.Exists(file))File.Delete(file);
                remoteTakeUploads[id]=new RemoteTakeUpload(file,size,kind,targetId,start,B(a,"timingReliable"),Clean(S(a,"performer"),60,"Guest"),recordingMode,B(a,"hardwareAec")){WritingId=S(a,"writingId"),BeatHash=beatHash,AudioHash=audioHash,
                    Title=Clean(S(a,"title"),120,"Phone instrumental"),Words=a.TryGetProperty("words",out _) ? S(a,"words") : null,
                    LoopTake=B(a,"loopTake"),Pass=(int)Math.Clamp(N(a,"pass"),1,999999),Part=(int)Math.Clamp(N(a,"part"),1,999999)};
                return (true,new{offset=0,chunkLimit=RemoteTakeChunkLimit});
            }
            case "remoteStash":
                RemoteRecordProject();
                return (true,await SyncPhoneStash(a));
            case "remoteStudioState":
            {
                var project=RemoteRecordProject();
                string editAction=S(a,"action");
                if(editAction=="catalog")
                    return (true,new{current=project.Id,voiceStash=true,stashRevision=store.Data.Stash.Revision,songs=store.Data.Projects.Where(x=>!string.IsNullOrWhiteSpace(x.BeatFile)).Select(x=>new{id=x.Id,name=x.Name,bpm=x.Bpm}).ToArray()});
                if(editAction=="offline"||B(a,"offline")&&(editAction is "renameTake" or "moveTake" or "trashTake" or "assignTake")){
                    project=store.Data.Projects.Find(x=>x.Id==S(a,"targetId"))??throw new InvalidDataException("Song unavailable.");
                    if(editAction=="offline")return await HandleRemoteStudio("libraryMix",a);
                    if(S(a,"beatHash")!=RemoteStudioServer.MediaHash(store.PathFor(project.BeatFile)))return(true,new{error="Instrumental changed."});
                }
                if(S(a,"targetId")!=project.Id)return (true,new{targetId=project.Id});
                if(editAction is "renameTake" or "moveTake" or "trashTake" or "assignTake")
                {
                    if(engine==null||engine.IsRecording||ending)return (true,new{error="Finish the Windows recording first."});
                    var take=project.Takes.Find(t=>!t.Deleted&&t.Id==S(a,"takeId"));
                    if(take==null||S(a,"takeRevision")!=StudioSync.TakeRevision(project))
                        return (true,new{error="The take list changed. Try again."});
                    if(editAction=="trashTake")
                    {
                        if(project.Id==remoteStudioTargetId){
                            TrashSelectedTakes(JsonSerializer.SerializeToElement(new{projectId=project.Id,ids=new[]{take.Id}}));
                            RefreshPlayback();
                        }else{
                            RememberTake(project,take);bool included=take.Included;
                            take.Deleted=true;take.Included=false;
                            try{store.Save();}catch{take.Deleted=false;take.Included=included;throw;}
                        }
                    }
                    else if(editAction=="assignTake")
                    {
                        string page=S(a,"name");
                        if(page!=project.WritingId&&!project.Takes.Any(t=>!t.Deleted&&(t.AssignedWritingId??t.DraftWritingId??t.WritingId)==page))
                            return(true,new{error="Writing no longer linked."});
                        RememberTake(project,take);var old=take.AssignedWritingId;take.AssignedWritingId=page;
                        try{store.Save();}catch{take.AssignedWritingId=old;throw;}
                    }
                    else if(editAction=="renameTake")
                    {
                        string newName=Clean(S(a,"name"),80,"");
                        if(newName.Length==0)return (true,new{error="Enter a take name."});
                        RememberTake(project,take);
                        string previous=take.Name;
                        take.Name=newName;
                        try{store.Save();}catch{take.Name=previous;throw;}
                    }
                    else
                    {
                        int destination=(int)N(a,"position",-1);
                        if(destination<0||destination>=project.Takes.Count(t=>!t.Deleted))
                            return (true,new{error="Choose a position in this song."});
                        RememberOrder(project);
                        var previous=project.Takes.ToArray();
                        StudioSync.Move(project,take,destination);
                        try{store.Save();}catch{project.Takes.Clear();project.Takes.AddRange(previous);throw;}
                    }
                    PushState();
                    return (true,new{ok=true,takes=StudioSync.Takes(project),takeRevision=StudioSync.TakeRevision(project)});
                }
                if(S(a,"action")=="browse")
                {
                    var songs=store.Data.Projects.Where(x=>!string.IsNullOrWhiteSpace(x.BeatFile))
                        .Select(x=>new{id=x.Id,name=x.Name,bpm=x.Bpm,active=x.Id==project.Id}).ToArray();
                    return (true,new{songs,takes=StudioSync.Takes(project)});
                }
                if(S(a,"action")=="open")
                {
                    if(engine==null||engine.IsRecording||ending)return (true,new{error="Finish the Windows recording first."});
                    var next=store.Data.Projects.Find(x=>x.Id==S(a,"songId"));
                    if(next==null||string.IsNullOrWhiteSpace(next.BeatFile)||!File.Exists(store.PathFor(next.BeatFile)))
                        return (true,new{error="That instrumental is missing on Windows."});
                    if(next!=project)Post(new{type="phoneSong",from=project.Id,id=next.Id});
                    return (true,new{ok=true});
                }
                return(true,StudioSync.Snapshot(project,store.Data.Writings,TakeWritingId,S(a,"revision"),S(a,"takeRevision")));
            }
            case "libraryMix":
            case "remoteMix":
            {
                bool offline=command=="libraryMix";
                var project=offline?store.Data.Projects.First(x=>x.Id==S(a,"targetId")):RemoteRecordProject();
                if(S(a,"targetId")!=project.Id)throw new InvalidOperationException("Studio changed songs.");
                string takeId=S(a,"takeId");
                var session=remoteStudio!;var selected=project.Takes.Where(t=>!t.Deleted&&(offline||(takeId.Length>0?t.Id==takeId:t.Included))).ToArray();var assets=new List<object>();
                foreach(var original in selected)
                {
                    try
                    {
                    var take=Json.Clone(original);string file;double start=take.Start+take.TrimStart,duration=take.TrimEnd-take.TrimStart,offset=take.TrimStart;
                    if(VocalEffects.Active(take.Effects)){await PreparePhoneEffect(project,take);file=PhoneEffectPath(project,take);duration+=VocalEffects.Tail(take.Effects,project.Bpm);offset=0;}
                    else file=store.PathFor(TakeAudioFile(take));
                    if(remoteStudio!=session)throw new InvalidOperationException("The shared session changed. Refresh again.");
                    // The stable take ID here is the phone upload ID when available, preventing a doubled latest take.
                    var bytes=new FileInfo(file).Length;
                    var sha256=await Task.Run(()=>RemoteStudioServer.MediaHash(file));
                    var originalPath=store.PathFor(take.File);
                    var sourceSha256=!offline||string.IsNullOrEmpty(take.RemoteUploadId)?"":file==originalPath?sha256:
                        await Task.Run(()=>RemoteStudioServer.MediaHash(originalPath));
                    assets.Add(new{bytes,sha256,sourceSha256,id=string.IsNullOrEmpty(take.RemoteUploadId)?take.Id:take.RemoteUploadId,kind="take",label=take.Name,url=session.AddReviewAsset("shared-"+take.Id,file),start,sourceOffset=offset,duration,gain=(take.Role=="instrument"?1:project.VocalGain)*take.Gain,enabled=true});
                    }
                    catch(Exception error)when(remoteStudio==session)
                    {
                        AppLog.Error("phone-take-load",error);
                        assets.Add(new{id=original.Id,label=original.Name,kind="take",enabled=false});
                    }
                }
                if(offline){
                    string beat=RequiredLibraryFile(project.BeatFile,"Missing beat");
                    string cover=OptionalLibraryFile(project.Metadata?.CoverFile,"cover");
                    var snapshot=StudioSync.Snapshot(project,store.Data.Writings,project==store.Current?TakeWritingId:null,"");
                    return(true,new{targetId=project.Id,title=project.Name,bpm=project.Bpm,duration=project.Duration,assets,snapshot,
                        instrumentalUrl=session.AddReviewAsset("beat-"+project.Id,beat),instrumentalBytes=new FileInfo(beat).Length,
                        instrumentalSha256=RemoteStudioServer.MediaHash(beat),
                        coverUrl=cover.Length>0?session.AddReviewAsset("cover-"+project.Id,cover):"",
                        coverBytes=cover.Length>0?new FileInfo(cover).Length:0,coverSha256=cover.Length>0?RemoteStudioServer.MediaHash(cover):""});
                }
                return(true,new{assets});
            }
            case "remoteTakeChunk":
            {
                string id=S(a,"uploadId");if(!remoteTakeUploads.TryGetValue(id,out var upload))throw new InvalidOperationException("That phone take expired. Record it again.");byte[] data;try{data=Convert.FromBase64String(S(a,"data"));}catch{throw new InvalidDataException("A phone recording chunk was damaged.");}
                long offset=(long)N(a,"offset",upload.Written);if(offset<upload.Written)return (true,new{offset=upload.Written,expected=upload.Expected});if(offset!=upload.Written||data.Length==0||data.Length>RemoteTakeChunkLimit||upload.Written+data.Length>upload.Expected)throw new InvalidDataException("That phone recording was invalid.");await using(var output=new FileStream(upload.File,FileMode.Append,FileAccess.Write,FileShare.None,65536,true))await output.WriteAsync(data);upload.Written+=data.Length;return (true,new{offset=upload.Written,expected=upload.Expected});
            }
            case "remoteTakeFinish":
            {
                string id=S(a,"uploadId");if(remoteTakeResults.TryGetValue(id,out var completed))return (true,completed);if(!remoteTakeUploads.Remove(id,out var upload))throw new InvalidOperationException("That phone take expired. Record it again.");
                if(upload.Written!=upload.Expected){try{File.Delete(upload.File);}catch{}throw new InvalidDataException("The phone recording did not finish copying.");}AppLog.Transfer("phone-take-upload",upload.Expected,upload.Started.Elapsed);
                try
                {
                    if(upload.AudioHash.Length>0&&RemoteStudioServer.MediaHash(upload.File)!=upload.AudioHash)
                        throw new InvalidDataException("Incomplete audio transfer.");
                    if(upload.Kind=="instrumental")
                    {
                        var imported=await Task.Run(()=>PocketInstrumental.Prepare(upload.File,upload.TargetId,upload.Title));
                        if(remoteStudioTargetKind!="record"||engine?.IsRecording==true||ending)
                            throw new InvalidOperationException("Studio is busy. Pocket will retry.");
                        store.CommitImport(imported,upload.File,moveTemporaryFile:true,select:false);
                        PushState();
                        object result=new{projectId=imported.Id,beatHash=upload.BeatHash};
                        remoteTakeResults[id]=result;
                        return(true,result);
                    }
                    var audio=await Task.Run(()=>AudioData.Load(upload.File));if(audio.Duration is <.05 or >600)throw new InvalidDataException("Invalid recording part. Update First Draft Pocket.");
                    if(upload.Kind=="record")
                    {
                        var project=store.Data.Projects.Find(x=>x.Id==upload.TargetId)??throw new InvalidDataException("That recording project no longer exists.");
                        // Legacy clients only have permission to target the current Studio session.
                        if(upload.BeatHash.Length==0&&(remoteStudioTargetKind!="record"||remoteStudioTargetId!=project.Id))
                            throw new InvalidOperationException("The recording project changed before the phone take finished.");
                        if(upload.BeatHash.Length!=0&&(remoteStudioTargetKind!="record"||RemoteStudioServer.MediaHash(store.PathFor(project.BeatFile))!=upload.BeatHash))
                            throw new InvalidOperationException("The original instrumental changed. Keep the take on the phone.");
                        if(engine?.IsRecording==true||ending)throw new InvalidOperationException("Windows is recording.");
                        var selected=upload.WritingId;
                        bool linked=selected.Length>0&&(selected==project.WritingId||project.Takes.Any(t=>!t.Deleted&&(t.AssignedWritingId??t.DraftWritingId??t.WritingId)==selected));
                        var writing=store.Data.Writings.Find(x=>x.Id==(linked?selected:project.WritingId));
                        var take=RecordingTake.Create(project,writing,upload.Words??writing?.Text);
                        if(upload.Words!=null&&writing==null)take.Words=upload.Words;
                        if(linked)take.AssignedWritingId=writing?.Id;
                        int sequence=TakeNames.Number(take.Name);take.Performer=Clean(upload.Performer,60,"Guest");take.Name=$"{take.Performer} {sequence:D2}";take.Anchor=take.Start=upload.Start;take.TimingWarning=!upload.TimingReliable;take.RemoteUploadId=id;take.Gain=PhoneTakeGain(audio);take.RecordingMode=upload.RecordingMode;take.HardwareAec=upload.HardwareAec;
                        if(upload.LoopTake){take.Included=false;take.Name+=$" · Pass {upload.Pass}";}
                        if(upload.Part>1)take.Name+=$" · Part {upload.Part}";
                        string recordDestination=store.PathFor(take.File);Directory.CreateDirectory(Path.GetDirectoryName(recordDestination)!);File.Move(upload.File,recordDestination,false);
                        try{
                            store.Journal(project,take);
                            var takeWaveform=await Task.Run(()=>audio.Waveform());
                            store.CommitTake(project,take,audio,takeWaveform,createDraft:!upload.LoopTake,selectDraft:false);
                        }catch{if(!project.Takes.Any(x=>x.Id==take.Id))try{File.Delete(recordDestination);}catch{}throw;}
                        if(upload.RecordingMode=="speaker_clean")try
                        {
                            Post(new{type="busy",message="Building the reversible Speaker Clean version…"});
                            var backing=await LoadAudioAsync(project.BeatFile);
                            var clean=await Task.Run(()=>SpeakerCleaner.Process(audio,backing,take.Start));
                            take.CleanFile=$"projects/{project.Id}/takes/{take.Id}-speaker-clean.wav";string cleanPath=store.PathFor(take.CleanFile),partial=cleanPath+".partial";
                            SpeakerCleaner.Write(clean.Audio,partial);File.Move(partial,cleanPath,true);take.UseClean=clean.Quality>=20;take.EchoDelayMs=clean.DelayMs;take.EchoReductionDb=clean.ReductionDb;take.EchoQuality=clean.Quality;
                            if(take.UseClean)
                            {
                                var cleanWaveform=clean.Audio.Waveform();take.Peaks=cleanWaveform.Peaks;take.Spectrum=cleanWaveform.Spectrum;take.Gain=PhoneTakeGain(clean.Audio);
                            }
                            AppLog.Write("speaker-clean",$"take={ShortId(take.Id)} hardwareAec={take.HardwareAec} delayMs={take.EchoDelayMs:F1} reductionDb={take.EchoReductionDb:F1} quality={take.EchoQuality}");
                        }
                        catch(Exception cleanError){take.CleanFile="";take.UseClean=false;AppLog.Error("speaker-clean",cleanError);Post(new{type="notice",message=$"{take.Name} is safe as Original; Speaker Clean could not finish."});}
                        if(VocalEffects.Active(take.Effects))try{await PreparePhoneEffect(project,take);}catch(Exception effectError){AppLog.Error("phone-voice",effectError);Post(new{type="notice",message="Your original is saved; the voice preview could not finish."});}
                        if(project.Id==remoteStudioTargetId&&upload.AudioHash.Length==0){currentTake=take.Id;writingTakeId=take.Id;TakeLyrics.Select(store.Data,project,take);}
                        store.Save();if(project.Id==remoteStudioTargetId&&engine?.IsPlaying==false)RefreshPlayback();PushState();
                        Post(new{type="notice",message=$"{take.Name} arrived from your phone."});
                        object recordResult=RecordPhoneResult(project,take);remoteTakeResults[id]=recordResult;return (true,recordResult);
                    }
                    var song=Inspiration(upload.TargetId);string relative=$"inspo/{song.Id}/remote/latest.wav",destination=store.PathFor(relative),pending=destination+".pending";Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.Copy(upload.File,pending,true);File.Move(pending,destination,true);var waveform=audio.Waveform(1800);
                    object inspoResult=new{mode="inspo",url=VersionedLibraryMediaUrl(relative,DateTime.UtcNow),start=upload.Start,duration=audio.Duration,peaks=waveform.Peaks,spectrum=waveform.Spectrum};remoteTakeResults[id]=inspoResult;return (true,inspoResult);
                }
                finally{try{File.Delete(upload.File);}catch{}}
            }
        }
        return (false,null);
    }
    object RecordPhoneResult(Project project,Take take)
    {
        string originalUrl="",cleanUrl="",effectUrl="";if(remoteStudio is { } session)
        {
            string effectPath=PhoneEffectPath(project,take);if(VocalEffects.Active(take.Effects)&&File.Exists(effectPath))try{effectUrl=session.AddReviewAsset("effect-"+take.Id,effectPath);}catch{}
            try{originalUrl=session.AddReviewAsset("original-"+take.Id,store.PathFor(take.File));}catch{}
            if(!string.IsNullOrWhiteSpace(take.CleanFile))try{cleanUrl=session.AddReviewAsset("clean-"+take.Id,store.PathFor(take.CleanFile));}catch{}
        }
        return new{mode="record",takeId=take.Id,takeName=take.Name,projectName=project.Name,start=take.Start,duration=take.Duration,originalUrl,cleanUrl,effectUrl,effectAvailable=effectUrl.Length>0,cleanAvailable=cleanUrl.Length>0,useClean=take.UseClean,quality=take.EchoQuality,reductionDb=take.EchoReductionDb,delayMs=take.EchoDelayMs,hardwareAec=take.HardwareAec};
    }
    string PhoneEffectPath(Project project,Take take)
    {
        string recipe=Json.Encode(new{take.Effects,take.TrimStart,take.TrimEnd,take.UseClean,project.Bpm});string hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipe)))[..16];
        return store.PathFor($"projects/{project.Id}/pocket/reviews/{take.Id}-{hash}.wav");
    }
    async Task PreparePhoneEffect(Project project,Take take)
    {
        string path=PhoneEffectPath(project,take);if(File.Exists(path))return;var source=Audio(TakeAudioFile(take));var copy=Json.Clone(take);double bpm=project.Bpm;
        await Task.Run(()=>{var rendered=VocalEffects.Render(copy,source,bpm);Directory.CreateDirectory(Path.GetDirectoryName(path)!);string partial=path+"."+Guid.NewGuid().ToString("N")+".partial";try{StemMixing.WriteWav(rendered.Audio,partial);File.Move(partial,path,true);}finally{if(File.Exists(partial))File.Delete(partial);}});
    }
    static string TakePerformer(Take take)
    {
        if(!string.IsNullOrWhiteSpace(take.Performer))return take.Performer;var split=take.Name.LastIndexOf(" · ",StringComparison.Ordinal);return split>=0&&split+3<take.Name.Length?take.Name[(split+3)..].Trim():"";
    }
    static double PhoneTakeGain(AudioData audio)
    {
        double energy=0,peak=0;long count=0;foreach(float sample in audio.Samples){double value=Math.Abs(sample);if(value<1e-5)continue;energy+=value*value;peak=Math.Max(peak,value);count++;}
        double rms=Math.Sqrt(energy/Math.Max(1,count));if(peak<1e-5||rms<1e-6)return 1;return Math.Clamp(Math.Min(.88/peak,.1/rms),1,8);
    }
    Project RemoteRecordProject()
    {
        if(remoteStudio==null||!remoteStudio.IsRunning||remoteStudioTargetKind!="record")throw new InvalidOperationException("Open the Record phone remote again.");
        var project=store.Data.Projects.Find(x=>x.Id==remoteStudioTargetId)??throw new InvalidDataException("That recording project no longer exists.");
        if(mode!="record"||store.Current?.Id!=project.Id)throw new InvalidOperationException("The open recording project changed. Pair the phone again.");
        return project;
    }
    double RemoteTargetDuration(string kind,string id)=>kind=="record"?(store.Data.Projects.Find(x=>x.Id==id)?.Duration??throw new InvalidDataException("That recording project no longer exists.")):Inspiration(id).AudioDuration;
    string RequiredLibraryFile(string relative,string message){try{string file=store.PathFor(relative);if(File.Exists(file))return file;}catch(Exception error){AppLog.Error("pocket-asset",error);}throw new InvalidDataException(message);}
    string OptionalLibraryFile(string? relative,string label)
    {
        if(string.IsNullOrWhiteSpace(relative))return "";try{string file=store.PathFor(relative);if(File.Exists(file))return file;AppLog.Write("pocket-asset",$"missing label={label} relative={Path.GetFileName(relative)}");}catch(Exception error){AppLog.Write("pocket-asset",$"skipped label={label} type={error.GetType().Name} message={error.Message}");}return "";
    }
    static string ShortId(string value)=>string.IsNullOrWhiteSpace(value)?"none":value[..Math.Min(8,value.Length)];
    object RemoteShare(RemoteStudioServer source,string name,string kind)
    {
        byte[] qr=PngByteQRCodeHelper.GetQRCode(source.Url,QRCodeGenerator.ECCLevel.Q,12);return new{url=source.Url,qr="data:image/png;base64,"+Convert.ToBase64String(qr),name,kind,route=source.IsPubliclyReachable?"internet":"local",internetEnabled=store.Data.Settings.StudioInternetFallback,expiresMinutes=source.ExpiresMinutes};
    }
    async Task OpenRemoteInternetFallback(RemoteStudioServer source,string name,string kind)
    {
        try{await StudioTunnelStarter(source,message=>RemoteProgress(source,message));if(!ReferenceEquals(remoteStudio,source)||IsDisposed||!store.Data.Settings.StudioInternetFallback)return;try{BeginInvoke((Action)(()=>Post(new{type="remoteShare",share=RemoteShare(source,name,kind),targetId=remoteStudioTargetId})));}catch{}AppLog.Write("pocket-session",$"internet-ready trace={source.TraceId}");}
        catch(Exception error){if(!store.Data.Settings.StudioInternetFallback||!ReferenceEquals(remoteStudio,source))return;AppLog.Error("pocket-relay:"+source.TraceId,error);RemoteProgress(source,"Direct Wi-Fi pairing is ready · internet fallback unavailable.");}
    }
    void StopRemoteStudioIfChanged(string nextMode,string? nextProjectId=null)
    {
        if(remoteStudio==null)return;
        if(remoteStudioTargetKind=="record"&&(nextMode!="record"||nextProjectId!=null&&remoteStudioTargetId!=nextProjectId)||remoteStudioTargetKind=="inspo"&&nextMode!="inspo")StopRemoteStudio();
    }
    void RemoteAnswer(RemoteStudioServer? source,string value)
    {
        if(!ReferenceEquals(remoteStudio,source)||IsDisposed)return;try{BeginInvoke((Action)(()=>Post(new{type="remoteSignalAnswer",answer=value})));}catch{}
    }
    void RemoteProgress(RemoteStudioServer? source,string value)
    {
        if(!ReferenceEquals(remoteStudio,source)||IsDisposed)return;AppLog.Write("pocket-session",$"progress trace={source?.TraceId??"none"} message={value}");try{BeginInvoke((Action)(()=>Post(new{type="remoteStatus",status="preparing",message=value,targetId=remoteStudioTargetId})));}catch{}
    }
    Task<object?> RemoteNativeApi(RemoteStudioServer? source,string command,JsonElement args)
    {
        var ready=new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);try{BeginInvoke((Action)(async()=>{await commands.WaitAsync();try{if(!ReferenceEquals(remoteStudio,source))throw new InvalidOperationException("That phone session has ended.");var handled=await HandleRemoteStudio(command,args);if(!handled.Handled)throw new InvalidOperationException("The phone request was not recognized.");ready.TrySetResult(handled.Result);}catch(Exception error){AppLog.Error("pocket-api:"+command,error);ready.TrySetException(error);}finally{commands.Release();}}));}catch(Exception error){AppLog.Error("pocket-api-dispatch",error);ready.TrySetException(error);}return ready.Task;
    }
    object RemoteDesktopTransportState(){return new{instanceId=remoteStudio?.TraceId??"",revision=remoteDesktopTransportRevision,position=remoteDesktopPosition,playing=remoteDesktopPlaying};}
    double RemoteRecordTransportPosition(Project project)
    {
        double position=remoteRecordPosition;if(remoteRecordPlaying&&remoteRecordPositionAt!=0)position+=(Stopwatch.GetTimestamp()-remoteRecordPositionAt)/(double)Stopwatch.Frequency;return Math.Clamp(position,0,project.Duration);
    }
    // A paired phone polls even when idle. Its clock must not replace a
    // Windows take preview, including the interval while that preview is paused.
    bool LocalPlaybackActive=>playKind!="remote-song"&&engine is {} audio&&(audio.IsPlaying||audio.PausedAt!=null);
    void AcceptRemoteRecordTransport(Project project,double position,bool playing)
    {
        if(engine?.IsRecording==true||ending)return;
        if(playing||position>=project.Duration-.02)remotePaused=false;
        else if(remoteRecordPlaying||Math.Abs(position-remoteRecordPosition)>.075)remotePaused=position>.02;
        position=Math.Clamp(position,0,project.Duration);remoteRecordTransportSeen=true;remoteRecordPosition=position;remoteRecordPositionAt=Stopwatch.GetTimestamp();remoteRecordPlaying=playing&&position<project.Duration-.02;
        MirrorRemoteRecordPlayback(project,position,remoteRecordPlaying);PushTransport();
    }
    void MirrorRemoteRecordPlayback(Project project,double position,bool playing)
    {
        var playback=engine!;bool alreadyMirroring=playKind=="remote-song";playKind="remote-song";currentTake=null;
        // Phone-only routing belongs to mirrored playback. Desktop take previews
        // still need a working output after the mirrored song is stopped.
        playback.OutputMuted=playing&&remotePhoneOutput;
        if(!playing){if(playback.IsPlaying)playback.Stop();playback.ResetPosition(position);return;}
        // Clock reports are frequent. Only re-seek after meaningful drift so the
        // desktop mix stays smooth while remaining aligned to local phone playback.
        bool drifted=alreadyMirroring&&playback.IsPlaying&&Math.Abs(playback.Position-position)>.35;
        if(!alreadyMirroring||!playback.IsPlaying||drifted)playback.Play(Mix(project,"song"),position,project.Duration);
    }
    bool TryRemoteRecordTransport(out bool playing,out double position)
    {
        var project=store.Current;bool active=project is not null&&remoteStudio is not null&&remoteStudio.IsRunning&&remoteStudioTargetKind=="record"&&remoteStudioTargetId==project.Id&&remoteRecordTransportSeen&&!LocalPlaybackActive;
        playing=active&&remoteRecordPlaying;position=active?RemoteRecordTransportPosition(project!):0;return active;
    }
    bool SendRemoteDesktopTransport(Project? project,string action,double? requestedPosition=null)
    {
        if(project is null||!TryRemoteRecordTransport(out var playing,out var position))return false;
        switch(action)
        {
            case "play":
                if(!playing&&!remotePaused)position=project.Anchor;
                playing=!playing;
                if(playing&&position>=project.Duration-.02)position=0;
                break;
            case "seek":position=Math.Clamp(requestedPosition??position,0,project.Duration);playing=true;break;
            case "restart":position=0;playing=true;break;
            case "stop":playing=false;position=project.Anchor;break;
            default:return false;
        }
        remotePaused=action=="play"&&!playing;
        remoteDesktopPosition=position;remoteDesktopPlaying=playing;remoteDesktopTransportRevision++;remoteRecordPosition=position;remoteRecordPositionAt=Stopwatch.GetTimestamp();remoteRecordPlaying=playing;MirrorRemoteRecordPlayback(project,position,playing);PushTransport();return true;
    }
    void StopRemoteStudio()
    {
        remotePhoneOutput=remotePaused=false;
        var active=remoteStudio;if(active is not null)AppLog.Write("pocket-session",$"closing trace={active.TraceId} kind={remoteStudioTargetKind} target={ShortId(remoteStudioTargetId)} pending={remoteTakeUploads.Count}");remoteStudio=null;remoteStudioTargetKind=remoteStudioTargetId="";remoteRecordTransportSeen=remoteRecordPlaying=remoteDesktopPlaying=false;remoteRecordPosition=remoteDesktopPosition=0;remoteRecordPositionAt=remoteDesktopTransportRevision=0;if(engine!=null){engine.OutputMuted=false;if(playKind=="remote-song")engine.Stop();}active?.Dispose();foreach(var upload in remoteTakeUploads.Values)try{File.Delete(upload.File);}catch{}remoteTakeUploads.Clear();remoteTakeResults.Clear();remoteConnectedClients.Clear();remoteProfileChallenges.Clear();
    }
}
