using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using QRCoder;

namespace MusicLab;

public sealed partial class MainWindow : Form
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);ApplyAppearance();}
    readonly LibraryStore store;
    readonly WebView2 web=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(18,19,20)};
    readonly SemaphoreSlim commands=new(1,1);
    readonly System.Windows.Forms.Timer timer=new(){Interval=100};
    AudioEngine? engine;
    readonly Dictionary<string,AudioData> cache=[];
    readonly Stack<Action> undo=[];
    object devices=new{};
    string? currentTake;
    bool closing,allowClose,ready,ending;
    Task initializing=Task.CompletedTask,finishing=Task.CompletedTask;
    string playKind="song",mode="studioHome";
    string? libraryPlayingId,libraryPlayingKind,libraryPlayingTitle;
    double libraryPlayingDuration;
    string? writingTakeId;
    // Auditioning a take must not replace the song's default writing.
    string? auditionLyricsTakeId;
    string? TakeWritingId
    {
        get
        {
            if(auditionLyricsTakeId==null||auditionLyricsTakeId!=writingTakeId)return null;
            var take=store.Current?.Takes.Find(t=>t.Id==auditionLyricsTakeId&&!t.Deleted);
            return take?.AssignedWritingId??take?.DraftWritingId;
        }
    }
    bool writingWithBeat=true,writingLoop=true;
    bool hearVocals;
    DateTime nextDiagnostics=DateTime.UtcNow.AddSeconds(10),nextPayloadLog=DateTime.MinValue;
    Project? recordingProject;
    PhoneShareServer? phoneShare;
    bool startPhoneSession;
    readonly StemEngine stemEngine=new();
    public MainWindow(LibraryStore library,bool pairStudio=false)
    {
        if(pairStudio&&library.Current!=null){mode="record";startPhoneSession=true;}
        store=library;Text="First Draft";Width=1380;Height=900;MinimumSize=new Size(960,640);StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(18,19,20);Icon=new Icon(Path.Combine(AppContext.BaseDirectory,"assets","FirstDraft.ico"));Controls.Add(web);
        Load+=(_,_)=>{initializing=Initialize();};
        Deactivate+=async(_,_)=>await HandleDeactivation();
        FormClosing+=async(_,e)=>
        {
            if(allowClose)return;e.Cancel=true;if(closing)return;closing=true;
            detailRequest?.Cancel();checkingTiming?.Cancel();beatImport?.Cancel();engine?.RequestEnd();
            await commands.WaitAsync();
            try{await initializing;await SaveOpenDraft();await FinishRecording(false);StopPhoneShare();StopRemoteStudio();StopTerritories();CancelRecordTool();CancelInspoUploads();store.Save();engine?.Dispose();timer.Stop();allowClose=true;Close();}
            catch(Exception ex){AppLog.Error("shutdown",ex);closing=false;MessageBox.Show(ex.Message,"Could not finish saving");}
            finally{commands.Release();}
        };
        timer.Tick+=async(_,_)=>
        {
            try
            {
                if(!ready||engine==null)return;
                int cadence=engine.IsPlaying||engine.IsRecording?50:mode=="record"?100:250;
                if(timer.Interval!=cadence)timer.Interval=cadence;
                PushTransport();FlushViewWhenIdle();
                if(DateTime.UtcNow>=nextDiagnostics){nextDiagnostics=DateTime.UtcNow.AddSeconds(30);AppLog.Performance(mode,store.Data.Projects.Count,store.Data.Inspirations.Count,cache.Count);}
                if(engine.IsRecording && engine.RecordingReachedEnd && !ending)await FinishRecording(ContainsFocus);
            }
            catch(Exception ex){AppLog.Error("transport-timer",ex);}
        };
    }
    async Task Initialize()
    {
        try
        {
            // First Draft Pocket controls arrive over WebRTC rather than as a click inside
            // this WebView. Allow those trusted local controls to start the stem
            // elements, while still requiring the user to open Phone Remote first.
            var webOptions=new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","WebView"),webOptions);
            AppLog.Write("webview",$"runtime={env.BrowserVersionString} failureReports={env.FailureReportFolderPath}");
            if(closing||IsDisposed)return;
            await web.EnsureCoreWebView2Async(env);
            if(closing||IsDisposed)return;
            web.CoreWebView2.Settings.AreDefaultContextMenusEnabled=false;
            web.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.CoreWebView2.Settings.IsZoomControlEnabled=false;
            web.ZoomFactor=1;
            web.CoreWebView2.Settings.IsStatusBarEnabled=false;
            web.CoreWebView2.SetVirtualHostNameToFolderMapping("musiclab.local",InterfaceDirectory(),CoreWebView2HostResourceAccessKind.DenyCors);
            web.CoreWebView2.AddWebResourceRequestedFilter("https://media.musiclab.local/*",CoreWebView2WebResourceContext.All);
            web.CoreWebView2.WebResourceRequested+=(sender,e)=>{ServeLibraryMedia(env,e);};
            web.CoreWebView2.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith("https://musiclab.local/",StringComparison.OrdinalIgnoreCase))e.Cancel=true;};
            web.CoreWebView2.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.CoreWebView2.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.CoreWebView2.ProcessFailed+=(_,e)=>
            {
                StudioTrace.Event("error","webview-failure","crash");
                engine?.RequestEndForDeactivation();
                AppLog.Write("webview-failure",$"kind={e.ProcessFailedKind} reason={e.Reason} description={e.ProcessDescription}");
                if(e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    try{BeginInvoke((Action)(()=>{if(!closing&&!web.IsDisposed)web.Reload();}));}catch{}
            };
            web.CoreWebView2.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess)AppLog.Write("webview-navigation",$"status={e.WebErrorStatus}");};
            web.CoreWebView2.WebMessageReceived+=async(_,e)=>
            {
                try{if(e.Source.StartsWith("https://musiclab.local/",StringComparison.OrdinalIgnoreCase))await HandleMessage(e.WebMessageAsJson);}
                catch(Exception ex){AppLog.Error("web-message",ex);Post(new{type="error",message="The interface command could not finish. Your saved work is safe."});}
            };
            web.Source=new Uri("https://musiclab.local/index.html");
            ApplyAppearance();await ConfigureAudio();timer.Start();
            if(store.Notices.Count>0)StudioTrace.Event("warning","startup","recovery");
            // A moved or damaged beat must not disable the transport, recovery,
            // project picker or diagnostics for the rest of the library.
            if(store.Current is { } current)
            {
                try
                {
                    await LoadAudioAsync(current.BeatFile);
                    if(!closing&&ReferenceEquals(store.Current,current)&&current.Analysis==null)await AnalyzeProject(current,false);
                }
                catch(Exception error)
                {
                    AppLog.Error("startup",error);
                    const string message="The last instrumental could not be opened or analysed. Check the library drive or choose another track.";
                    store.Notices.Add(message);
                    if(ready&&!closing)PushState();
                }
            }
        }
        catch(Exception ex){AppLog.Error("startup",ex);if(!closing)MessageBox.Show(ex.Message,"First Draft startup");}
    }
    async Task ConfigureAudio()
    {
        engine?.Dispose();
        try{devices=AudioEngine.Devices();}
        catch(Exception error)
        {
            AppLog.Error("devices",error);
            devices=new{inputs=Array.Empty<object>(),outputs=Array.Empty<object>(),defaultInput=(string?)null,defaultOutput=(string?)null};
        }
        var d=JsonSerializer.SerializeToElement(devices,Json.Options);
        var s=store.Data.Settings;
        // Never silently replace a previously selected microphone. A missing
        // endpoint is visible in Settings and requires an explicit choice.
        var before=(s.InputId,s.OutputId);
        s.InputId??=d.GetProperty("defaultInput").GetString();s.OutputId??=d.GetProperty("defaultOutput").GetString();
        if(before!=(s.InputId,s.OutputId))store.Save();
        engine=new AudioEngine(s.InputId,s.OutputId);await engine.WaitReady();
    }
    void Post(object value,bool diagnostic=false)
    {
        if(IsDisposed||web.IsDisposed||web.CoreWebView2==null)return;
        var watch=Stopwatch.StartNew();string encoded=Json.Encode(value);watch.Stop();
        if(!diagnostic&&(encoded.Length>200_000||watch.ElapsedMilliseconds>35)&&DateTime.UtcNow>=nextPayloadLog){nextPayloadLog=DateTime.UtcNow.AddSeconds(30);AppLog.Write("bridge-payload",$"chars={encoded.Length} serializeMs={watch.ElapsedMilliseconds} type={value.GetType().Name}");}
        if(!diagnostic&&encoded.Length>2048)StudioTrace.Payload(encoded.Length,watch.Elapsed.TotalMilliseconds);
        web.CoreWebView2.PostWebMessageAsJson(encoded);
    }
    object State()
    {
        var tempos=mode is "record" or "write" or "inspo"?store.WritingTempos():new Dictionary<string,double>();
        var activeWritingId=TakeWritingId??store.SelectedWritingId;
        var libraryNotes=mode=="library"?store.Data.Writings.ToDictionary(w=>w.Id):null;
        return new
    {
        type="state",beatToolsReady,timingTools=true,
        projects=store.Data.Projects.Select(p=>ProjectLibraryState(p,libraryNotes)),project=mode is "record" or "write"?ProjectState(store.Current):null,
        writings=store.Data.Writings.Where(_=>mode is "record" or "write" or "inspo").Select(w=>WritingState(w,mode=="write"&&w.Id==activeWritingId,tempos.GetValueOrDefault(w.Id))),linkedTakes=store.Data.Projects.Where(_=>mode=="write").SelectMany(p=>p.Takes.Select(t=>new{projectId=p.Id,projectName=p.Name,take=new{t.Id,t.Name,t.Start,t.TrimStart,t.TrimEnd,t.Duration,t.Gain,t.Favourite,t.WritingId,t.AssignedWritingId,t.RecordedBpm,t.DraftWritingId,t.Words,t.Created,t.Deleted,t.TimingWarning,t.Effects}})),
        inspirations=store.Data.Inspirations.Where(_=>mode is "inspo" or "library").Select(InspirationLibraryState),
        stashCount=store.Data.Stash.Entries.Count,stashRevision=store.Data.Stash.Revision,settings=store.Data.Settings,currentProjectId=store.Data.CurrentProjectId,devices,currentTake,mode,hearVocals,writingTakeId,writingWithBeat,writingLoop,activeWritingId,takeWritingId=TakeWritingId,effectTails=mode=="record"&&store.Current!=null?store.Current.Takes.ToDictionary(t=>t.Id,t=>VocalEffects.Tail(t.Effects,store.Current.Bpm)):new Dictionary<string,double>(),comparison=mode=="record"?ComparisonInfo():null,notices=store.Notices.ToArray(),libraryPath=store.Root,undo=undo.Count>0,canUndoWritingDelete=CanUndoWritingDelete,stemEngine=new{installed=stemEngine.Installed},libraryPlayer=LibraryPlayerState()
    };
    }
    object? ActiveProfileState(){var profile=store.Data.Profiles.Find(x=>x.Id==store.Data.ActiveProfileId);return profile==null?null:ProfileAccounts.Public(store.Data,profile);}
    static object WritingState(Writing w,bool versions,double tempo=0)=>new{originalBpm=w.OriginalBpm>0?w.OriginalBpm:tempo,w.Id,w.Title,w.Text,w.Syllables,w.Lines,w.Updated,w.OwnerProfileId,revisions=versions?w.Revisions:null};
    // WebView delivers messages from this host in order. Reuse the exact
    // waveform arrays last sent for this project. A reload, project switch,
    // removed take or changed audio forces a full waveform next time.
    readonly Dictionary<string,(float[] Peaks,string Spectrum)> sentWaves=new();
    string? waveProject;
    bool SentWave(Take take)=>sentWaves.TryGetValue(take.Id,out var saved)&&ReferenceEquals(saved.Peaks,take.Peaks)&&ReferenceEquals(saved.Spectrum,take.Spectrum);
    void PushState()
    {
        var project=mode is "record" or "write"?store.Current:null;
        if(project?.Id!=waveProject)sentWaves.Clear();
        Post(State());
        sentWaves.Clear();waveProject=project?.Id;
        if(project!=null)foreach(var take in project.Takes)sentWaves[take.Id]=(take.Peaks,take.Spectrum);
    }
    static string CompactPeaks(IEnumerable<float> peaks)=>Convert.ToBase64String(peaks.Select(value=>(byte)Math.Clamp((int)Math.Round(value*255),0,255)).ToArray());
    object? ProjectState(Project? project)=>project==null?null:new
    {
        project.Id,project.Name,project.Duration,project.Bpm,project.BpmEstimated,
        phonePaired=startPhoneSession||File.Exists(RemoteStudioPairing.SessionPath(store.Root,"record",project.Id)),project.GridOffset,project.Grid,project.Anchor,project.Zoom,project.ViewStart,
        project.BeatGain,project.VocalGain,project.LyricsVisible,project.WritingId,project.Filter,project.PerformerFilter,project.Loop,project.LoopStart,project.LoopEnd,
        peaks=CompactPeaks(project.Peaks),project.Spectrum,project.Markers,project.NewTakeEffects,project.Analysis,coverUrl=VersionedLibraryMediaUrl(project.Metadata?.CoverFile??""),
        takes=project.Takes.Select(t=>new{t.Id,t.Name,t.Role,performer=TakePerformer(t),t.Anchor,t.Start,t.TimingCorrectionMs,t.Duration,t.TrimStart,t.TrimEnd,t.Gain,t.Favourite,t.Included,t.Deleted,t.WritingId,t.Words,t.WordSyllables,t.AssignedWritingId,t.RecordedBpm,t.DraftWritingId,t.Created,t.Recovered,t.TimingWarning,t.UseClean,cleanAvailable=!string.IsNullOrWhiteSpace(t.CleanFile)&&File.Exists(store.PathFor(t.CleanFile)),t.RecordingMode,t.HardwareAec,t.EchoDelayMs,t.EchoReductionDb,t.EchoQuality,peaks=SentWave(t)?null:CompactPeaks(t.Peaks),spectrum=SentWave(t)?null:t.Spectrum,t.Effects})
    };
    static int InspirationDetailVersion(InspirationSong song)
    {
        var hash=new HashCode();hash.Add(song.Lyrics);hash.Add(song.Notes);hash.Add(song.AudioUpdated);
        foreach(var loop in song.Loops){hash.Add(loop.Id);hash.Add(loop.Name);hash.Add(loop.Start);hash.Add(loop.End);}
        foreach(var note in song.LineNotes){hash.Add(note.Line);hash.Add(note.Syllables);hash.Add(note.Note);}
        return hash.ToHashCode();
    }
    async Task HandleDeactivation()
    {
        checkingTiming?.Cancel();
        if(engine==null)return;
        // Switching windows is a normal listening action. Preserve playback, but
        // safely close an active take so a released key cannot leave the mic armed.
        if(!engine.RequestEndForDeactivation())return;
        await FinishRecording(false);
    }
    AudioEngine.TransportState lastAudioStatus;
    long lastInputGap,lastOutputGap,lastBadStamp;
    void PushTransport()
    {
        if(engine==null)return;
        var audio=engine.ReadTransport();
        bool remote=TryRemoteRecordTransport(out var remotePlaying,out var remotePosition)&&!audio.Recording;
        // Report on the UI timer, never write to the application log on an
        // audio packet callback. Throttle a failing device to one event per 5s.
        long now=Environment.TickCount64;
        void Gap(bool happened,string stage,string code,ref long last)
        {
            if(!happened||last>0&&now-last<5000)return;
            last=now;StudioTrace.Event("warning",stage,code,position:audio.Position);
        }
        Gap(audio.InputGaps>lastAudioStatus.InputGaps,"audio-input","inputGap",ref lastInputGap);
        Gap(audio.OutputGaps>lastAudioStatus.OutputGaps,"audio-output","outputGap",ref lastOutputGap);
        Gap(audio.BadStamps>lastAudioStatus.BadStamps,"audio-input","timestamp",ref lastBadStamp);
        lastAudioStatus=audio;
        Post(new{type="transport",playing=remote?remotePlaying:audio.Playing,recording=audio.Recording,
            takeLoop=!remote&&playKind=="take"?audio.Loop:null,loopRecording=audio.Recording&&audio.Loop!=null,
            position=remote?remotePosition:audio.Position,pausedAt=remote?(remotePaused?(double?)remotePosition:null):audio.PausedAt,playKind,playingTakeId=currentTake,meter=engine.Meter,
            inputReady=engine.InputReady,outputReady=engine.OutputReady,error=remote?null:engine.Error,
            recentArmed=audio.Armed,latencyMs=engine.LastRenderLatencyMs,monitor=engine.Monitor});
    }
    void RememberTake(Project p,Take take)
    {
        var original=Json.Clone(take);
        undo.Push(()=>{var target=store.Data.Projects.Find(x=>x.Id==p.Id);int index=target?.Takes.FindIndex(x=>x.Id==take.Id)??-1;if(index>=0){original.AssignedWritingId=target!.Takes[index].AssignedWritingId;original.DraftWritingId=target.Takes[index].DraftWritingId;target.Takes[index]=original;}});
    }
    void RememberOrder(Project p)
    {
        var order=p.Takes.Select(t=>t.Id).ToArray();
        undo.Push(()=>{var target=store.Data.Projects.Find(x=>x.Id==p.Id);if(target!=null)target.Takes=target.Takes.Where(t=>!order.Contains(t.Id)).Concat(order.Select(id=>target.Takes.Find(t=>t.Id==id)).OfType<Take>()).ToList();});
    }
    async Task SaveOpenDraft()
    {
        if(!ready||web.CoreWebView2==null||mode is not ("record" or "write"))return;
        var raw=await web.CoreWebView2.ExecuteScriptAsync("window.musicLabDrafts ? JSON.stringify(window.musicLabDrafts()) : null");
        var text=JsonSerializer.Deserialize<string>(raw);if(text==null)return;
        var drafts=JsonSerializer.Deserialize<JsonElement>(text);
        if(drafts.ValueKind!=JsonValueKind.Array||drafts.GetArrayLength()==0)return;
        foreach(var draft in drafts.EnumerateArray())
        {
            var writing=store.Data.Writings.Find(w=>w.Id==S(draft,"id"));
            if(writing!=null)LyricWriting.Apply(writing,draft);
        }
        store.Save();
    }
    AudioData Audio(string file)
    {
        if(cache.TryGetValue(file,out var data))return data;
        data=AudioData.Load(store.PathFor(file));
        CacheAudio(file,data);return data;
    }
    async Task<AudioData> LoadAudioAsync(string file)
    {
        if(cache.TryGetValue(file,out var audio))return audio;
        var path=store.PathFor(file);
        audio=await Task.Run(()=>AudioData.Load(path));
        if(!closing&&!cache.ContainsKey(file))CacheAudio(file,audio);
        return audio;
    }
    void CacheAudio(string file,AudioData data)
    {
        const long budget=256L*1024*1024;
        long used=data.Samples.LongLength*sizeof(float);
        // Keep the instrumental hot while loading voices. Clearing the entire
        // cache on a large project used to re-decode it on the next Space.
        if(used>budget&&file!=store.Current?.BeatFile)return;
        used+=cache.Where(x=>x.Key!=file).Sum(x=>x.Value.Samples.LongLength*sizeof(float));
        if(used>budget)
        {
            foreach(string key in cache.Keys.Where(k=>k!=file&&k!=store.Current?.BeatFile).ToArray())
            {
                used-=cache[key].Samples.LongLength*sizeof(float);cache.Remove(key);
                if(used<=budget)break;
            }
        }
        if(used<=budget||file==store.Current?.BeatFile)cache[file]=data;
    }
    async Task AnalyzeProject(Project project,bool announce=true,bool preserveGrid=false)
    {
        if(announce)Post(new{type="busy",message="Analysing beats, downbeats, key and loudness…"});
        var source=await LoadAudioAsync(project.BeatFile);
        var analysis=await Task.Run(()=>InstrumentalAnalyzer.Analyze(source));
        if(closing||!store.Data.Projects.Contains(project)||!announce&&(engine?.IsRecording==true||ending))return;
        project.Analysis=analysis;
        // Reanalysis supplies a candidate in Tempo & grid. Keep existing edit
        // points and tempo-synced effects intact until the user saves the grid.
        if(!preserveGrid&&(project.BpmEstimated||project.Bpm<=0)&&analysis.Bpm>0)
        {
            project.Bpm=analysis.Bpm;project.BpmEstimated=true;
            project.GridOffset=analysis.Downbeats.FirstOrDefault();project.Grid=true;
        }
        store.Save();
        if(ready)PushState();
    }
    MixSnapshot Mix(Project p,string kind="song",Take? only=null,bool withBeat=true)=>PlaybackMix.Build(p,Audio,kind,only,withBeat,t=>RenderVoice(p,t));
    void RefreshPlayback()
    {
        var p=store.Current;if(p==null||engine==null||(!engine.IsPlaying&&engine.PausedAt==null))return;
        if(playKind is "library" or "timingPreview"||checkingTiming!=null)return;
        if(playKind=="comparison"){engine.Stop();comparison=null;return;}
        var only=playKind is "take" or "writing" or "effects" ? p.Takes.Find(t=>t.Id==currentTake&&!t.Deleted) : null;
        if((playKind is "take" or "writing" or "effects")&&only==null){engine.Stop();return;}
        engine.Refresh(Mix(p,playKind,only,playKind=="effects"?effectsWithBeat:playKind!="writing"||writingWithBeat));
    }
    void PlayTake(Project p,Take take,bool writing=false,double? position=null,bool loopTake=false)
    {
        if(take.Deleted)throw new InvalidOperationException("Restore this take from Trash to listen.");
        var range=PlaybackMix.Range(p,take,includeTail:!loopTake);
        currentTake=take.Id;playKind=writing?"writing":"take";
        if(writing)
        {
            engine!.Play(Mix(p,"take",take,writingWithBeat),range.Start,range.End,writingLoop);
        }
        else
        {
            double start=loopTake?range.Start:PlaybackMix.AuditionStart(p,take,position);
            engine!.Play(Mix(p,"take",take),start,range.End,loopTake);
        }
    }
    void ToggleWriting()
    {
        var p=store.Current;var take=p?.Takes.Find(t=>t.Id==writingTakeId&&!t.Deleted);
        if(p==null||take==null)return;
        if(playKind=="writing"&&currentTake==take.Id)
        {
            if(engine!.IsPlaying){engine.Pause();return;}
            if(engine.Resume())return;
        }
        PlayTake(p,take,true);
    }
    void ToggleSong()
    {
        var p=store.Current;if(p==null)return;
        if(engine!.IsPlaying){engine.Stop();return;}
        if(engine.Resume())return;
        playKind="timeline";
        bool loop=p.Loop;
        var range=PlaybackMix.RehearsalRange(p);
        engine.Play(Mix(p,playKind),loop?range.Start:p.Anchor,loop?range.End:p.Duration,loop);
        ReturnToSongLyrics();
    }
    void ReturnToSongLyrics()
    {
        if(mode!="record"||auditionLyricsTakeId==null)return;
        bool changed=TakeWritingId!=null;
        auditionLyricsTakeId=null;
        if(changed)PushState();
    }
    Task FinishRecording(bool replay)
    {
        if(!finishing.IsCompleted)return finishing;
        if(engine==null||!engine.IsRecording)return Task.CompletedTask;
        return finishing=FinishRecordingCore(replay);
    }
    async Task FinishRecordingCore(bool replay)
    {
        ending=true;
        bool saved=false;
        var watch=Stopwatch.StartNew();
        try
        {
            var take=await engine!.End();var project=recordingProject;
            if(take==null||project==null)return;
            var path=store.PathFor(take.File);
            if(take.RecordingLoop!=null)
            {
                var passes=await Task.Run(()=>{store.Journal(project,take);return LoopTakes.Split(store,take);});
                if(passes.Count==0){
                    File.Delete(path);store.DiscardJournal(take);currentTake=null;
                    Post(new{type="notice",message="No samples arrived. Try a longer loop."});return;
                }
                store.CommitLoop(project,take,passes);
                saved=true;project.Filter="all";project.PerformerFilter="";
                currentTake=passes[^1].Id;writingTakeId=currentTake;
                StudioTrace.Timing("loopSaved",watch.Elapsed.TotalMilliseconds);
                if(!closing){
                    Post(new{type="takeSaved"});
                    Post(new{type="notice",message=$"Saved {passes.Count} loop take{(passes.Count==1?"":"s")}. "+
                        (take.TimingWarning?"Audio was interrupted. Check your takes.":"Play a pass to hear it. Tick the one you want in the song.")});
                }
                return;
            }
            var prepared=await Task.Run(()=>
            {
                store.Journal(project,take);
                var audio=AudioData.Load(path);
                return (Audio:audio,Wave:audio.Waveform());
            });
            if(prepared.Audio.Samples.Length==0)
            {
                // A release between packets can produce a valid empty WAV.
                // Never put an unplayable take in the library or recovery queue.
                File.Delete(path);store.DiscardJournal(take);currentTake=null;
                Post(new{type="notice",message="No microphone samples arrived. Check Audio devices and hold a little longer."});
                return;
            }
            // A new desktop take must be visible immediately, including after
            // searching older takes, browsing Trash or filtering phone guests.
            if(project.Filter is "trash" or "favourites")project.Filter="all";
            project.PerformerFilter="";
            bool draft=store.Data.Settings.AutoTakeDrafts;
            store.CommitTake(project,take,prepared.Audio,prepared.Wave,draft,draft);
            saved=true;currentTake=take.Id;writingTakeId=take.Id;
            CacheAudio(take.File,prepared.Audio);
            StudioTrace.Timing("takeSaved",watch.Elapsed.TotalMilliseconds);
            if(!closing)Post(new{type="takeSaved"});
            if(take.TimingWarning)
            {
                StudioTrace.Event("warning","recording","timingWarning");
                string message=engine.LastWriteInterrupted?"Disk writing fell behind. The available part was saved. Check Command Centre.":
                    engine.LastDurationMismatch?"The saved audio length differs from the recording time. Check Audio in Command Centre before the next take.":
                    "Audio was interrupted. Check the saved take before using it.";
                Post(new{type="notice",message});
            }
            if(replay&&store.Data.Settings.ReplayAfterRecording&&ContainsFocus&&!closing&&engine.OutputReady&&!take.TimingWarning)
            {
                var section=PlaybackMix.Range(project,take);playKind="song";
                engine.Play(Mix(project),section.Start,section.End);
            }
        }
        catch(Exception ex)
        {
            AppLog.Error(saved?"take-replay":"take-save",ex);
            Post(new{type="error",message=(saved?"Your take was saved, but replay could not start. ":"Saving could not finish. Check Command Centre and the pending recording in your library. ")+ex.Message});
        }
        finally
        {
            ending=false;recordingProject=null;
            if(!closing){PushState();PushTransport();}
        }
    }
    static string S(JsonElement a,string k,string fallback="")=>a.TryGetProperty(k,out var p)?p.GetString()??fallback:fallback;
    static double N(JsonElement a,string k,double fallback=0)=>a.TryGetProperty(k,out var p)&&p.TryGetDouble(out var d)&&double.IsFinite(d)?d:fallback;
    static bool B(JsonElement a,string k,bool fallback=false)=>a.TryGetProperty(k,out var p)?p.ValueKind==JsonValueKind.True:fallback;
    static bool NeedsStateAfter(string command)=>command is not (
        "checkTiming" or "previewTakeTiming" or "stopTimingPreview" or
        "play" or "tapSpace" or "stop" or "blur" or "recordEnd" or "monitor" or "writing" or "stash" or "stashPreview" or "stashAudio" or
        "recordBegin" or "libraryPlay" or "libraryStop" or "libraryPreviewMix" or "viewport" or "waveform" or "seek" or "clientLog" or "exportCheck" or
        "rhymes" or "rhymesBatch" or "rhymezone" or "rhymeLookup" or "openLibrary" or "openLogs" or "inspoDetail" or "inspoCoverSearch" or "libraryWaves" or "libraryLyrics" or "libraryMetadataDetail" or "libraryMetadataSearch" or "libraryCoverSearch" or "libraryCoverChoose" or "libraryMetadataExport" or
        "inspoUploadBegin" or "inspoUploadChunk" or "inspoUploadCancel" or
        "remoteStart" or "remoteOffer" or "remoteStop" or "remoteRecordControl" or "remoteTakeBegin" or "remoteTakeChunk" or "remoteTakeFinish");
    async Task HandleMessage(string json)
    {
        var incoming=JsonSerializer.Deserialize<JsonElement>(json);
        string action=S(incoming,"command");
        // Key-down and cancellation must reach the audio clock even while
        // another command is waiting on a file or a background operation.
        if(action is "preparePunch" or "cancelPunch")
        {
            var gesture=incoming.GetProperty("args");
            long token=(long)N(gesture,"token");
            if(action=="cancelPunch")engine?.CancelPunch(token);
            else if(!closing&&mode=="record"&&ContainsFocus&&store.Current?.Id==S(gesture,"projectId"))
                engine?.PreparePunch(token);
            return;
        }
        if(action=="cancelTimingCheck")
        {
            checkingTiming?.Cancel();Post(new{type="result",id=S(incoming,"id")});return;
        }
        if(action=="cancelYoutubeImport")
        {
            // Bypass the command queue. The import owns it while the tools run.
            beatImport?.Cancel();Post(new{type="result",id=S(incoming,"id")});return;
        }
        if(action=="waveform"){await HandleWaveform(incoming);return;}
        if(action is "diagnostics" or "checkFiles" or "diagnosticMarker" or "saveReport" or "copyReport" or "openReports" or "clientLog")
        {
            await HandleDiagnostics(incoming,action);return;
        }
        if(action is "recordBegin" or "play" or "tapSpace" or "mode" or "selectProject" or "youtubeImport" or "restore" or "audition" or "libraryDelete" or "emptyTrash")detailRequest?.Cancel();
        if(action=="recordEnd"&&engine?.IsRecording==true)engine.RequestEnd();
        if(S(incoming,"command") is "profileGoogle" or "profileGoogleLink" or "profileGoogleCancel"){await HandleGoogleSignInMessage(incoming);return;}
        string? id=null;string command="";var commandWatch=Stopwatch.StartNew();
        await commands.WaitAsync();
        double queueMs=commandWatch.Elapsed.TotalMilliseconds;
        try
        {
            var msg=incoming;id=S(msg,"id");command=S(msg,"command");var a=msg.GetProperty("args");
            if(closing)throw new InvalidOperationException("First Draft is closing and saving your work.");
            if(command=="hello"){sentWaves.Clear();waveProject=null;ready=true;PushState();Post(new{type="result",id});return;}
            if(engine==null)throw new InvalidOperationException("Audio is still starting. Try again in a moment.");
            var p=store.Current;
            if(command is not ("recordEnd" or "recordBegin" or "stop" or "blur" or "viewport" or "waveform") && (engine.IsRecording||ending))throw new InvalidOperationException("Release Space before changing the project.");
            object? result=null;
            var recordTool=await HandleRecordTools(command,a,p);
            if(recordTool.Handled){if(command!="toolsStatus")PushState();Post(new{type="result",id,result=recordTool.Result});return;}
            var remote=await HandleRemoteStudio(command,a);
            if(remote.Handled){if(NeedsStateAfter(command))PushState();Post(new{type="result",id,result=remote.Result});return;}
            var metadata=await HandleLibraryMetadata(command,a);
            if(metadata.Handled){if(NeedsStateAfter(command))PushState();Post(new{type="result",id,result=metadata.Result});return;}
            var creative=await HandleCreativeHub(command,a);
            if(creative.Handled){if(NeedsStateAfter(command))PushState();Post(new{type="result",id,result=creative.Result});return;}
            if(await HandleFeature(command,a,p)){if(NeedsStateAfter(command))PushState();Post(new{type="result",id});return;}
            switch(command)
            {

                case "libraryPlay":
                {
                    string kind=S(a,"kind"),libraryId=S(a,"id");bool same=playKind=="library"&&libraryPlayingKind==kind&&libraryPlayingId==libraryId;
                    if(mode!="library")break;
                    bool seek=a.TryGetProperty("position",out _);
                    if(same&&engine.IsPlaying&&!seek){engine.Pause();break;}
                    MixSnapshot libraryMix;double duration;string title;
                    if(kind=="project")
                    {
                        var item=store.Data.Projects.Find(x=>x.Id==libraryId)??throw new InvalidDataException("That song is no longer in your library.");
                        libraryMix=Mix(item,B(a,"beatOnly")?"beat":"song");duration=item.Duration;title=item.Name;
                    }
                    else if(kind=="inspo")
                    {
                        var item=store.Data.Inspirations.Find(x=>x.Id==libraryId)??throw new InvalidDataException("That reference is no longer in your library.");
                        if(string.IsNullOrWhiteSpace(item.AudioFile))throw new InvalidOperationException("Attach audio to this inspiration first.");
                        var audio=Audio(item.AudioFile);libraryMix=new MixSnapshot(audio,1,[],1);duration=item.AudioDuration;title=string.IsNullOrWhiteSpace(item.Artist)?item.Title:$"{item.Artist} — {item.Title}";
                    }
                    else throw new InvalidDataException("Unknown library track type.");
                    double position=seek?Math.Clamp(N(a,"position"),0,Math.Max(0,duration-.02)):same?Math.Clamp(engine.PausedAt??engine.Position,0,duration):0;
                    if(!seek&&position>=duration-.05)position=0;
                    engine.Play(libraryMix,position,duration);
                    libraryPlayingId=libraryId;libraryPlayingKind=kind;libraryPlayingTitle=title;libraryPlayingDuration=duration;
                    playKind="library";currentTake=null;break;
                }
                case "libraryDelete":
                    if(mode!="library" || engine.IsRecording)throw new InvalidOperationException("Open Library and finish recording first.");
                    RemoveLibraryTracks(a.GetProperty("tracks"));
                    break;
                case "libraryStop":
                    if(mode=="library"){engine.Stop();engine.ResetPosition();ClearLibraryPlayer();}
                    break;
                case "libraryPreviewMix":
                    if(mode=="library"&&playKind=="library"&&libraryPlayingKind=="project"&&libraryPlayingId==S(a,"id"))
                    {
                        var item=store.Data.Projects.Find(x=>x.Id==libraryPlayingId);
                        if(item!=null)engine.Refresh(Mix(item,B(a,"beatOnly")?"beat":"song"));
                    }
                    break;
                case "youtubeImport":result=await ImportYouTubeBeat(a);break;
                case "import":
                    engine.Stop();using(var dialog=new OpenFileDialog{Filter="Audio files|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.wma;*.aiff|All files|*.*",Title="Choose an instrumental"})
                        if(dialog.ShowDialog(this)==DialogResult.OK){Post(new{type="busy",message="Analysing tempo, key and loudness…"});var imported=await Task.Run(()=>store.Import(dialog.FileName));cache.Clear();await LoadAudioAsync(imported.BeatFile);currentTake=null;}
                    break;
                case "selectProject":
                    if(a.TryGetProperty("from",out var fromSong)&&(mode!="record"||p?.Id!=fromSong.GetString()))break;
                    var destination=store.Data.Projects.Find(x=>x.Id==S(a,"id"))??throw new InvalidDataException("Project not found.");
                    // Decode first. A missing file must leave the previous project selected.
                    var nextBeat=await LoadAudioAsync(destination.BeatFile);
                    engine.Stop();StopRemoteStudioIfChanged(mode,destination.Id);engine.ArmRecent(false);
                    store.Data.CurrentProjectId=destination.Id;currentTake=null;auditionLyricsTakeId=writingTakeId=null;
                    if(mode=="library")ShowLibraryWriting(destination,S(a,"libraryWritingId"));
                    if(destination!=p){cache.Clear();CacheAudio(destination.BeatFile,nextBeat);}
                    if(destination.Analysis==null)await AnalyzeProject(destination);else store.Save();
                    break;
                case "viewport":
                    if(p==null||p.Id!=S(a,"projectId"))break;
                    p.Zoom=Math.Clamp(N(a,"zoom",p.Zoom),1,128);
                    p.ViewStart=Math.Clamp(N(a,"viewStart",p.ViewStart),0,Math.Max(0,p.Duration-p.Duration/p.Zoom));
                    QueueViewSave();break;
                case "project":
                    if(p==null)break;
                    if(a.TryGetProperty("projectId",out var projectId)&&projectId.GetString()!=p.Id)break;
                    bool loopChangedDuringPlay=a.TryGetProperty("loop",out _)||a.TryGetProperty("loopStart",out _)||a.TryGetProperty("loopEnd",out _);
                    bool resetPause=loopChangedDuringPlay||a.TryGetProperty("anchor",out _);
                    if(resetPause&&engine.PausedAt!=null)engine.Stop();
                    bool filterChanged=a.TryGetProperty("filter",out var filter)&&filter.GetString()!=p.Filter;
                    p.Anchor=Math.Clamp(N(a,"anchor",p.Anchor),0,Math.Max(0,p.Duration-.02));p.Zoom=Math.Clamp(N(a,"zoom",p.Zoom),1,128);p.ViewStart=Math.Clamp(N(a,"viewStart",p.ViewStart),0,Math.Max(0,p.Duration-p.Duration/p.Zoom));
                    if(resetPause&&remotePaused)SendRemoteDesktopTransport(p,"stop");
                    p.BeatGain=Math.Clamp(N(a,"beatGain",p.BeatGain),0,2);p.VocalGain=Math.Clamp(N(a,"vocalGain",p.VocalGain),0,3);
                    p.Bpm=Math.Clamp(N(a,"bpm",p.Bpm),0,300);p.BpmEstimated=B(a,"bpmEstimated",p.BpmEstimated);p.Grid=B(a,"grid",p.Grid);p.GridOffset=Math.Clamp(N(a,"gridOffset",p.GridOffset),0,p.Duration);
                    p.Loop=B(a,"loop",p.Loop);p.LoopStart=Math.Clamp(N(a,"loopStart",p.LoopStart),0,p.Duration);p.LoopEnd=Math.Clamp(N(a,"loopEnd",p.LoopEnd),Math.Min(p.Duration,p.LoopStart+.05),p.Duration);
                    p.LyricsVisible=B(a,"lyricsVisible",p.LyricsVisible);p.Filter=S(a,"filter",p.Filter);p.PerformerFilter=Clean(S(a,"performerFilter",p.PerformerFilter),60,"");
                    if(a.TryGetProperty("writingId",out var wid)&&(TakeWritingId!=null||p.WritingId!=wid.GetString()))
                    {
                        auditionLyricsTakeId=null;p.WritingId=wid.GetString();writingTakeId=TakeLyrics.ForWriting(p,null)?.Id;
                        if(playKind=="writing")engine.Stop();
                    }
                    // View-only edits never require a full mix rebuild or state round-trip.
                    if(a.EnumerateObject().All(x=>x.Name is "projectId" or "anchor" or "grid" or "gridOffset"))
                    {
                        QueueViewSave();
                        Post(new{type="result",id});return;
                    }
                    if(a.TryGetProperty("name",out _))store.RenameInstrumental(p,S(a,"name"));
                    else store.Save();
                    if(filterChanged&&engine.IsPlaying&&playKind=="song")playKind="timeline";
                    if(loopChangedDuringPlay&&engine.IsPlaying&&(playKind is "song" or "beat" or "timeline"))
                    {
                        var range=PlaybackMix.RehearsalRange(p);
                        engine.Play(Mix(p,playKind),p.Loop?range.Start:engine.Position,p.Loop?range.End:p.Duration,p.Loop);
                    }
                    else if(filterChanged||a.TryGetProperty("beatGain",out _)||a.TryGetProperty("vocalGain",out _)||a.TryGetProperty("bpm",out _))RefreshPlayback();break;
                case "reanalyze":
                    if(p==null||p.Id!=S(a,"projectId"))throw new InvalidOperationException("The instrumental changed. Try again.");
                    engine.Stop();await AnalyzeProject(p,preserveGrid:true);
                    Post(new{type="notice",message=p.Analysis?.Bpm>0
                        ?$"Analysis complete. Detected {p.Analysis.Bpm:0.#} BPM. Review in Tempo & grid."
                        :"Analysis complete. No steady pulse found. Tap the tempo or enter BPM."});break;
                case "loopBars":
                    if(p==null||p.Id!=S(a,"projectId")||p.Bpm<=0)throw new InvalidOperationException("Analyse or set the BPM first.");
                    if(engine.PausedAt!=null)engine.Stop();
                    int bars=(int)Math.Clamp(N(a,"bars",4),1,64);var selection=BeatGridSelection.At(p,bars);
                    p.LoopStart=selection.Start;p.LoopEnd=selection.End;p.Loop=p.LoopEnd>p.LoopStart+.05;store.Save();
                    if(engine.IsPlaying){engine.Play(Mix(p,"timeline"),p.LoopStart,p.LoopEnd,true);playKind="timeline";}break;
                case "exportCheck":
                    if(p==null||p.Id!=S(a,"projectId"))throw new InvalidOperationException("The instrumental changed. Open Export again.");
                    var exportMetrics=await Task.Run(()=>AudioMetrics.Measure(Mix(p)));result=new{integratedLufs=exportMetrics.IntegratedLufs,truePeakDb=exportMetrics.TruePeakDb};break;
                case "recordBegin":
                    CancelRecordTool();
                    if(p==null)throw new InvalidOperationException("Import an instrumental first.");
                    if(a.TryGetProperty("projectId",out var captureProject)&&captureProject.GetString()!=p.Id)throw new InvalidOperationException("The instrumental changed before recording started. Hold Space again.");
                    if(mode!="record"||!ContainsFocus)throw new InvalidOperationException("Return to Record and hold Space again.");
                    if(ending)throw new InvalidOperationException("Finishing the previous take. Hold Space again when it is saved.");
                    if(!engine.InputReady||!engine.OutputReady)throw new InvalidOperationException(engine.Error??"Choose a working microphone and output in Audio devices.");
                    var note=store.Data.Writings.Find(w=>w.Id==(TakeWritingId??p.WritingId));
                    var take=RecordingTake.Create(p,note,note==null?null:S(a,"words",note.Text));
                    double? pausedPosition=engine.PausedAt;
                    if(remotePaused&&TryRemoteRecordTransport(out _,out var remotePoint))pausedPosition=remotePoint;
                    bool fromPause=pausedPosition.HasValue;
                    if(pausedPosition is double point)take.Anchor=take.Start=Math.Clamp(point,0,Math.Max(0,p.Duration-.02));
                    bool loopTakes=B(a,"loopTakes");
                    if(loopTakes)
                    {
                        var preview=playKind=="take"?engine.ReadTransport().Loop:null;
                        double from=preview?.Start??(p.Loop?p.LoopStart:0),to=preview?.End??(p.Loop?p.LoopEnd:p.Duration);
                        if(to-from<.25||from<0||to>p.Duration+.001)throw new InvalidOperationException("Choose a longer loop to record takes.");
                        take.RecordingLoop=new RecordingLoop(from,to,to-from);
                        take.Included=false;
                    }
                    var recordMix=Mix(p,!loopTakes&&hearVocals?"song":"beat");
                    bool punchedIn;
                    try {punchedIn=engine.Begin(take,store.PathFor(take.File),recordMix,store.Data.Settings.OffsetMs,!loopTakes&&!B(a,"retry"),!loopTakes&&B(a,"fromPlayback"),t=>store.Journal(p,t),(long)N(a,"pressToken"));}
                    catch {store.DiscardJournal(take);throw;}
                    if(loopTakes)remotePaused=false;
                    else if(punchedIn||fromPause){p.Anchor=take.Anchor;p.Loop=false;remotePaused=false;}
                    recordingProject=p;currentTake=take.Id;playKind=!loopTakes&&hearVocals?"song":"beat";
                    Post(new{type="capture",take=new{take.Id,take.Name,take.Anchor,take.Start},punchedIn,fromPause,attempt=N(a,"attempt")});break;
                case "recordEnd": await FinishRecording(true);break;
                case "blur": await HandleDeactivation();break;
                case "stop":await FinishRecording(false);if(!SendRemoteDesktopTransport(p,"stop"))engine.Stop();break;
                case "seek":
                    if(p==null||p.Id!=S(a,"projectId"))break;
                    var jump=PlaybackMix.TimelineSeek(p,N(a,"position"));
                    if(SendRemoteDesktopTransport(p,"seek",jump)){if(p.Loop){p.Loop=false;store.Save();PushState();}break;}
                    // Replace the playback position directly: no stop, draft save, or take selection in between.
                    engine.Play(Mix(p,"timeline"),jump,p.Duration);playKind="timeline";ReturnToSongLyrics();
                    if(p.Loop){p.Loop=false;store.Save();PushState();}
                    PushTransport();break;
                case "restart":
                    if(p==null)break;
                    if(SendRemoteDesktopTransport(p,"restart")){p.Anchor=0;p.ViewStart=0;p.Loop=false;store.Save();break;}
                    engine.Play(Mix(p,"timeline"),0,p.Duration);
                    playKind="timeline";auditionLyricsTakeId=null;p.Anchor=0;p.ViewStart=0;p.Loop=false;store.Save();
                    break;
                case "play":
                    if(engine.IsRecording)break;
                    if(SendRemoteDesktopTransport(p,"play"))break;
                    if(engine.IsPlaying)engine.Pause();
                    else if(mode=="write"&&writingTakeId!=null)ToggleWriting();else ToggleSong();
                    break;
                case "tapSpace":if(!SendRemoteDesktopTransport(p,"play"))ToggleSong();break;
                case "appearance":
                    AppearanceSettings.Save(store,S(a,"theme","charcoal"),S(a,"waveform","theme"));ApplyAppearance();break;
                case "audition":
                    var owner=store.Data.Projects.Find(x=>x.Takes.Any(t=>t.Id==S(a,"id")))??throw new InvalidDataException("Take not found.");
                    var selected=owner.Takes.Find(t=>t.Id==S(a,"id"))!;
                    bool loopWaveform=mode=="record"&&B(a,"loop");
                    if(loopWaveform&&playKind=="take"&&currentTake==selected.Id&&engine.ReadTransport().Loop!=null)
                    {
                        engine.Stop();break;
                    }
                    if(remoteRecordPlaying||remotePaused)SendRemoteDesktopTransport(p,"stop");
                    engine.Stop();
                    auditionLyricsTakeId=selected.Id;
                    bool hasLyrics=selected.AssignedWritingId!=null||selected.DraftWritingId!=null;
                    bool reveal=hasLyrics&&!owner.LyricsVisible;
                    if(reveal)owner.LyricsVisible=true;
                    bool openDraft=!hasLyrics&&(mode=="write"||store.Data.Settings.AutoTakeDrafts);
                    if(openDraft)TakeLyrics.Select(store.Data,owner,selected);
                    writingTakeId=selected.Id;
                    if(store.Data.CurrentProjectId!=owner.Id)engine.ArmRecent(false);
                    bool changedOwner=store.Data.CurrentProjectId!=owner.Id;
                    store.Data.CurrentProjectId=owner.Id;
                    if(reveal||openDraft||changedOwner)store.Save();
                    PlayTake(owner,selected,position:a.TryGetProperty("position",out _)?N(a,"position"):null,loopTake:loopWaveform);break;
                case "trashTakes":TrashSelectedTakes(a);break;
                case "checkTiming":result=await CheckTiming(a);break;
                case "stopTimingPreview":if(playKind=="timingPreview")engine.Stop();break;
                case "previewTakeTiming":case "saveTakeTiming":TakeTiming(p,a,command=="previewTakeTiming");break;
                case "take":
                    if(p==null)break;
                    var edit=p.Takes.Find(t=>t.Id==S(a,"id"))??throw new InvalidDataException("Take not found.");RememberTake(p,edit);
                    bool trimChanged=a.TryGetProperty("trimStart",out _)||a.TryGetProperty("trimEnd",out _);
                    edit.Name=S(a,"name",edit.Name);edit.Favourite=B(a,"favourite",edit.Favourite);edit.Included=B(a,"included",edit.Included);edit.Deleted=B(a,"deleted",edit.Deleted);edit.Gain=Math.Clamp(N(a,"gain",edit.Gain),0,8);
                    if(a.TryGetProperty("useClean",out _)){if(B(a,"useClean")&&string.IsNullOrWhiteSpace(edit.CleanFile))throw new InvalidOperationException("This take does not have a Speaker Clean version.");edit.UseClean=B(a,"useClean");vocalCache.Clear();var selectedWave=Audio(TakeAudioFile(edit)).Waveform();edit.Peaks=selectedWave.Peaks;edit.Spectrum=selectedWave.Spectrum;}
                    edit.TrimStart=Math.Clamp(N(a,"trimStart",edit.TrimStart),0,Math.Max(0,edit.Duration-.005));edit.TrimEnd=Math.Clamp(N(a,"trimEnd",edit.TrimEnd),Math.Min(edit.Duration,edit.TrimStart+.005),edit.Duration);
                    if(edit.Deleted){edit.Included=false;if(writingTakeId==edit.Id)writingTakeId=null;}
                    bool retrimLoop=trimChanged&&!edit.Deleted&&playKind=="take"&&currentTake==edit.Id&&engine.ReadTransport().Loop!=null;
                    if(trimChanged&&!edit.Deleted)
                    {
                        // The take being edited becomes the writing reference, even if another take was selected before.
                        if(playKind is "take" or "writing")engine.Stop();
                        currentTake=edit.Id;writingTakeId=edit.Id;auditionLyricsTakeId=edit.Id;if(edit.AssignedWritingId==null&&(mode=="write"||store.Data.Settings.AutoTakeDrafts))TakeLyrics.Select(store.Data,p,edit);
                    }
                    store.Save();
                    if(retrimLoop)PlayTake(p,edit,loopTake:true);else RefreshPlayback();
                    break;
                case "duplicateTake":
                    if(p==null)break;
                    var original=p.Takes.Find(t=>t.Id==S(a,"id"))??throw new InvalidDataException("Take not found.");
                    engine.Stop();var duplicate=store.Duplicate(p,original);
                    currentTake=duplicate.Id;writingTakeId=duplicate.Id;TakeLyrics.Select(store.Data,p,duplicate);
                    p.Filter="all";store.Save();result=new{duplicate.Id,duplicate.Name};
                    undo.Push(()=>{
                        var copy=p.Takes.Find(t=>t.Id==duplicate.Id);if(copy!=null){copy.Deleted=true;copy.Included=false;}
                        var source=p.Takes.Find(t=>t.Id==original.Id);
                        currentTake=source?.Id;writingTakeId=source?.Deleted==false?source.Id:null;
                        if(source?.Deleted==false)TakeLyrics.Select(store.Data,p,source);
                    });
                    break;
                case "reorder":
                    if(p==null)break;RememberOrder(p);var moving=p.Takes.Find(t=>t.Id==S(a,"id"));var before=p.Takes.Find(t=>t.Id==S(a,"before"));
                    if(moving!=null && moving!=before){p.Takes.Remove(moving);int index=before==null?p.Takes.Count:p.Takes.IndexOf(before);p.Takes.Insert(index,moving);}store.Save();break;
                case "deleteWritings":
                    if(mode!="write")throw new InvalidOperationException("Open Write first.");
                    var batch=new WritingRemoval(store,a.GetProperty("ids"));
                    engine.Stop();
                    StopPhoneShare();
                    batch.Delete();
                    writingTakeId=null;
                    undo.Push(batch.Restore);
                    break;
                case "undoWritingDelete":
                    if(!CanUndoWritingDelete)throw new InvalidOperationException("This deletion is no longer the last action.");
                    goto case "undo";
                case "undo":
                    if(undo.Count>0)
                    {
                        engine.Stop();
                        if(CanUndoWritingDelete)
                        {
                            undo.Peek()();
                            undo.Pop();
                            writingTakeId=null;
                        }
                        else {undo.Pop()();store.Save();}
                    }
                    break;
                case "emptyTrash":
                    if(MessageBox.Show(this,"Permanently delete all trashed takes in this library? This cannot be undone.","Empty trash",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)==DialogResult.Yes)
                    {engine.Stop();store.EmptyTrash();undo.Clear();cache.Clear();if(p!=null)writingTakeId=TakeLyrics.ForWriting(p,writingTakeId)?.Id;}break;
                case "newWriting":
                    if(mode!="record"){engine.Stop();mode="write";}
                    auditionLyricsTakeId=writingTakeId=null;
                    var writing=new Writing{Title=S(a,"title","Untitled writing")};
                    store.Data.Writings.Insert(0,writing);
                    store.Data.ActiveWritingId=writing.Id;
                    if(p!=null){p.WritingId=writing.Id;p.LyricsVisible=true;}
                    store.Save();result=writing.Id;break;
                case "openTakeWriting":
                    var writingOwner=store.Data.Projects.Find(x=>x.Takes.Any(t=>t.Id==S(a,"id")))??throw new InvalidDataException("Take not found.");
                    var writingTake=writingOwner.Takes.Find(t=>t.Id==S(a,"id"))!;
                    if(mode=="record"&&writingOwner==p)
                    {
                        // Editing a take in the sidebar never starts or replaces playback.
                        var sidebarDraft=store.Data.Writings.Find(w=>w.Id==writingTake.AssignedWritingId)
                            ??TakeLyrics.Open(store.Data,writingTake);
                        auditionLyricsTakeId=writingTakeId=writingTake.Id;
                        writingOwner.LyricsVisible=true;
                        store.Save();result=sidebarDraft.Id;break;
                    }
                    auditionLyricsTakeId=writingTake.Id;
                    var draft=store.Data.Writings.Find(w=>w.Id==writingTake.AssignedWritingId)??TakeLyrics.Select(store.Data,writingOwner,writingTake);
                    writingOwner.LyricsVisible=true;
                    engine.Stop();engine.Monitor=false;engine?.ArmRecent(false);store.Data.CurrentProjectId=writingOwner.Id;
                    writingTakeId=writingTake.Id;mode="write";store.Save();result=draft.Id;
                    PlayTake(writingOwner,writingTake,true);break;
                case "stashPreview":
                {
                    var source=store.VoiceSource(S(a,"targetId"),S(a,"audioId"));
                    result=new{url=VersionedLibraryMediaUrl(source.File),start=source.TrimStart,end=source.TrimEnd,source.Name};
                    break;
                }
                case "stashAudio":
                {
                    var clip=store.FindVoice(S(a,"voiceId"));
                    result=new{url=VersionedLibraryMediaUrl(LibraryStore.VoicePath(clip.Id))};
                    break;
                }
                case "stash":
                    result=store.ChangeStash(Json.Decode<StashAction>(a.GetRawText()));
                    break;
                case "writingTempo":
                    store.SetWritingTempo(S(a,"id"),N(a,"bpm"));
                    break;
                case "writingLinks":
                {
                    var changes=a.GetProperty("changes").Deserialize<WritingLinkChange[]>(Json.Options)
                        ?? throw new InvalidDataException("Choose songs to update.");
                    var previousWriting=p?.WritingId;
                    store.UpdateWritingLinks(S(a,"writingId"),changes);
                    if(p!=null&&playKind=="take"&&engine.IsPlaying&&currentTake!=null&&
                       changes.Any(change=>change.TakeId==currentTake&&change.Linked))
                    {
                        auditionLyricsTakeId=writingTakeId=currentTake;
                        p.LyricsVisible=true;
                    }
                    if(p!=null&&previousWriting!=p.WritingId&&TakeWritingId==null)
                    {
                        if(playKind=="writing")engine.Stop();
                        writingTakeId=TakeLyrics.ForWriting(p,null)?.Id;
                    }
                    break;
                }
                case "selectWriting":
                    engine.Stop();
                    var chosenId=S(a,"id");
                    var assigned=p?.Takes.Find(t=>!t.Deleted&&t.AssignedWritingId==chosenId);
                    if(assigned!=null&&p!.WritingId!=chosenId)
                    {
                        auditionLyricsTakeId=writingTakeId=assigned.Id;
                        break;
                    }
                    auditionLyricsTakeId=null;
                    writingTakeId=store.SelectWriting(chosenId)?.Id;break;
                case "focusWritingTake":
                    var focusOwner=store.Data.Projects.Find(x=>x.Takes.Any(t=>t.Id==S(a,"id")))??throw new InvalidDataException("Take not found.");
                    var focusTake=focusOwner.Takes.Find(t=>t.Id==S(a,"id"))!;
                    var focusNote=S(a,"writingId");
                    if(focusNote!=focusTake.AssignedWritingId&&focusNote!=focusTake.WritingId&&focusNote!=focusTake.DraftWritingId)throw new InvalidOperationException("This take is not linked to that writing.");
                    engine.Stop();engine?.ArmRecent(false);store.Data.CurrentProjectId=focusOwner.Id;auditionLyricsTakeId=focusNote==focusTake.AssignedWritingId?focusTake.Id:null;
                    if(auditionLyricsTakeId==null)focusOwner.WritingId=focusNote;
                    writingTakeId=focusTake.Id;mode="write";store.Save();PlayTake(focusOwner,focusTake,true);break;
                case "writingPlay":ToggleWriting();break;
                case "writingPlayback":
                    bool loopChanged=a.TryGetProperty("loop",out _);writingWithBeat=B(a,"withBeat",writingWithBeat);writingLoop=B(a,"loop",writingLoop);
                    if(engine.IsPlaying&&playKind=="writing")
                    {
                        var loopTake=p?.Takes.Find(t=>t.Id==writingTakeId&&!t.Deleted);
                        if(loopChanged&&p!=null&&loopTake!=null)PlayTake(p,loopTake,true);else RefreshPlayback();
                    }
                    break;
                case "writing":
                    var w=store.Data.Writings.Find(x=>x.Id==S(a,"id"))??throw new InvalidDataException("Writing not found.");LyricWriting.Apply(w,a);store.Save();result=WritingState(w,mode=="write",store.WritingTempos().GetValueOrDefault(w.Id));break;
                case "restoreWritingRevision":
                    var restoreWriting=store.Data.Writings.Find(x=>x.Id==S(a,"id"))??throw new InvalidDataException("Writing not found.");
                    LyricWriting.Restore(restoreWriting,S(a,"revisionId"));store.Save();break;
                case "writingAppearance":
                    var writingSettings=store.Data.Settings;
                    writingSettings.WritingFontSize=Math.Clamp(N(a,"fontSize",writingSettings.WritingFontSize),16,30);
                    writingSettings.WritingLineHeight=Math.Clamp(N(a,"lineHeight",writingSettings.WritingLineHeight),1.4,2.4);
                    writingSettings.WritingPageAlignment=S(a,"pageAlignment",writingSettings.WritingPageAlignment) is "left"?"left":"center";
                    var lyricFont=S(a,"fontFamily",writingSettings.LyricFontFamily);writingSettings.LyricFontFamily=lyricFont is "system" or "georgia" or "arial" or "calibri" or "cambria" or "consolas" or "courier" or "times" or "trebuchet" or "verdana"?lyricFont:"system";
                    var lyricTheme=S(a,"pageTheme",writingSettings.LyricPageTheme);writingSettings.LyricPageTheme=lyricTheme is "auto" or "paper" or "midnight" or "studio" or "sage" or "plum"?lyricTheme:"auto";
                    writingSettings.LyricRuled=B(a,"ruled",writingSettings.LyricRuled);writingSettings.LyricMarginGuide=B(a,"marginGuide",writingSettings.LyricMarginGuide);
                    store.Save();break;
                case "recordLayout":
                    store.Data.Settings.RecordLyricsWidth=Math.Clamp(N(a,"lyricsWidth",store.Data.Settings.RecordLyricsWidth),320,800);store.Save();break;
                case "profileCreate":
                {
                    var created=ProfileAccounts.Create(store.Data,S(a,"username"),S(a,"displayName"),S(a,"password"));store.Save();result=ProfileAccounts.Public(store.Data,created);break;
                }
                case "profileLogin":
                {
                    var signedIn=ProfileAccounts.Login(store.Data,S(a,"username"),S(a,"password"));store.Save();result=ProfileAccounts.Public(store.Data,signedIn);break;
                }
                case "profileLogout":store.Data.ActiveProfileId=null;store.Save();break;
                case "profileClaimWritings":
                {
                    var active=store.Data.Profiles.Find(x=>x.Id==store.Data.ActiveProfileId)??throw new InvalidOperationException("Sign in before saving lyrics to a profile.");result=new{claimed=ProfileAccounts.ClaimUnownedWritings(store.Data,active.Id)};store.Save();break;
                }
                case "mode":

                    mode=S(a,"mode","record") is var requestedMode && requestedMode is "library" or "record" or "write" or "inspo" or "studioHome"?requestedMode:"record";StopRemoteStudioIfChanged(mode,store.Current?.Id);engine.Stop();engine.Monitor=false;
                    if(mode!="library")ClearLibraryPlayer();
                    timer.Interval=mode=="record"?100:250;
                    if(mode!="record")engine.ArmRecent(false);
                    if(mode=="write"&&TakeWritingId==null)writingTakeId=p==null?null:TakeLyrics.ForWriting(p,writingTakeId)?.Id;
                    break;
                case "recordPreferences":
                    var settings=store.Data.Settings;
                    settings.AutoTakeDrafts=B(a,"autoTakeDrafts",settings.AutoTakeDrafts);
                    settings.ReplayAfterRecording=B(a,"replayAfterRecording",settings.ReplayAfterRecording);
                    settings.RecordHoldMs=(int)Math.Clamp(N(a,"recordHoldMs",settings.RecordHoldMs),120,500);
                    store.Save();break;
                case "hearVocals":hearVocals=B(a,"enabled");break;
                case "monitor":engine.Monitor=B(a,"enabled");break;
                case "devices":
                    await ApplyDevices(a);break;
                case "refreshDevices":devices=AudioEngine.Devices();break;
                case "offset":
                {
                    var prefs=store.Data.Settings;string pair=prefs.Pair;
                    if(S(a,"pair",pair)!=pair)throw new InvalidOperationException("Devices changed. Check timing again.");
                    bool hadOffset=prefs.TimingOffsets.TryGetValue(pair,out double previousOffset);
                    prefs.TimingOffsets[pair]=Math.Clamp(N(a,"ms"),-1000,1000);
                    try{store.Save();}
                    catch{if(hadOffset)prefs.TimingOffsets[pair]=previousOffset;else prefs.TimingOffsets.Remove(pair);throw;}
                    break;
                }
                case "export":
                    if(p==null)break;engine.Stop();await Export(p);break;
                case "phoneShare":
                    if(p==null)break;engine.Stop();result=await ShareToPhone(p);break;
                case "writingShare":
                    var sharedWriting=store.Data.Writings.Find(x=>x.Id==S(a,"writingId"))??throw new InvalidDataException("Choose writing to share.");
                    result=ShareWriting(sharedWriting);break;
                case "phoneShareStop":StopPhoneShare();break;
                case "backup":
                    engine.Stop();using(var dialog=new SaveFileDialog{Filter="First Draft backup|*.musiclab",FileName="First Draft "+DateTime.Now.ToString("yyyy-MM-dd")+".musiclab"})
                        if(dialog.ShowDialog(this)==DialogResult.OK){Post(new{type="busy",message="Saving portable backup…"});await Task.Run(()=>store.Backup(dialog.FileName));Post(new{type="notice",message="Backup saved: "+dialog.FileName});}break;
                case "restore":
                    engine.Stop();using(var dialog=new OpenFileDialog{Filter="First Draft backup|*.musiclab"})
                        if(dialog.ShowDialog(this)==DialogResult.OK && MessageBox.Show(this,"Restore this backup as your library? Your current library will be kept in a separate recovery folder.","Restore library",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)
                        {StopPhoneShare();StopRemoteStudio();StopTerritories();Post(new{type="busy",message="Checking and restoring backup…"});await Task.Run(()=>store.Restore(dialog.FileName));lastFileCheck=null;fileCheck=null;storageCheck=null;cache.Clear();vocalCache.Clear();comparison=null;undo.Clear();currentTake=null;writingTakeId=null;await ConfigureAudio();ApplyAppearance();}break;
                case "rhymezone":
                case "rhymeLookup":
                    engine.Stop();
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RhymeLookup.Url(S(a,"word"),S(a,"provider","rhymezone"))){UseShellExecute=true});break;
                case "rhymes":
                    result=await RhymeService.Find(S(a,"word"));break;
                case "rhymesBatch":
                    if(!a.TryGetProperty("words",out var rhymeWords)||rhymeWords.ValueKind!=JsonValueKind.Array||rhymeWords.GetArrayLength() is <1 or >16)throw new InvalidDataException("Choose up to 16 line endings to compare.");
                    var batchWords=rhymeWords.EnumerateArray().Select(x=>RhymeLookup.Word(x.GetString()??"")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    result=await Task.WhenAll(batchWords.Select(x=>RhymeService.Find(x)));break;
                case "openLibrary":System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(store.Root){UseShellExecute=true});break;
                case "openLogs":System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppLog.Folder){UseShellExecute=true});break;
                default:throw new InvalidOperationException("Unknown app command.");
            }
            if(NeedsStateAfter(command))PushState();
            if(mode=="library"&&(command is "libraryPlay" or "libraryStop"))Post(new{type="libraryPlayer",player=LibraryPlayerState()});
            if(command is "previewTakeTiming" or "stopTimingPreview" or "saveTakeTiming" or "youtubeImport" or "tapSpace" or "play" or "libraryPlay" or "libraryStop" or "stop" or "restart" or "audition" or "recordBegin" or "monitor")PushTransport();
            Post(new{type="result",id,result});
        }
        catch(Exception ex){AppLog.Error("command:"+(command.Length==0?"parse":command),ex);if(ready&&!closing&&NeedsStateAfter(command))PushState();Post(new{type="error",id,message=ex.Message});}
        finally
        {
            commandWatch.Stop();
            // The timing check deliberately waits for 2.5 s of audio.
            if(command!="checkTiming")
            {
                StudioTrace.Timing(command,commandWatch.Elapsed.TotalMilliseconds,queueMs);
                if(commandWatch.ElapsedMilliseconds>250)AppLog.Write("slow-command",$"name={command} elapsedMs={commandWatch.ElapsedMilliseconds} inputChars={json.Length}");
            }
            commands.Release();
        }
    }
    async Task Export(Project p)
    {
        using var dialog=new SaveFileDialog{Filter="MP3 audio|*.mp3",FileName=string.Concat(p.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c))+" - demo.mp3"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        if(Path.GetFullPath(dialog.FileName).StartsWith(store.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Export outside the managed library to keep original audio safe.");
        var mix=Mix(p);Post(new{type="busy",message="Checking the song’s level…"});
        var level=await Task.Run(()=>AudioMetrics.Measure(mix));double scale=level.TruePeakDb>-.2?Math.Pow(10,(-.2-level.TruePeakDb)/20):1;
        if(scale<1 && MessageBox.Show(this,$"The combined song reaches {level.TruePeakDb:0.0} dBTP and could clip after encoding. Export {20*Math.Log10(scale):0.0} dB quieter to protect the sound? Your saved volumes stay unchanged.","Safe export level",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
        Post(new{type="busy",message="Exporting your MP3…"});
        await Task.Run(()=>EncodeMp3(mix,dialog.FileName,scale));
        Post(new{type="notice",message="MP3 saved: "+dialog.FileName});
    }
    async Task<object?> ShareToPhone(Project p)
    {
        var mix=Mix(p);Post(new{type="busy",message="Preparing a phone download…"});
        var level=await Task.Run(()=>AudioMetrics.Measure(mix));double scale=level.TruePeakDb>-.2?Math.Pow(10,(-.2-level.TruePeakDb)/20):1;
        if(scale<1&&MessageBox.Show(this,$"The combined song reaches {level.TruePeakDb:0.0} dBTP and could clip after encoding. Share it {20*Math.Log10(scale):0.0} dB quieter to protect the sound? Your saved volumes stay unchanged.","Safe export level",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return null;
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Shares");Directory.CreateDirectory(folder);
        foreach(var stale in Directory.GetFiles(folder,"*.mp3").Where(f=>File.GetLastWriteTimeUtc(f)<DateTime.UtcNow.AddDays(-1)))try{File.Delete(stale);}catch{}
        string name=string.Concat(p.Name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim()+" - demo.mp3";
        string file=Path.Combine(folder,Guid.NewGuid().ToString("N")+".mp3");
        try
        {
            await Task.Run(()=>EncodeMp3(mix,file,scale));
            PhoneShareServer? next=null;
            try
            {
                next=new PhoneShareServer(file,name,value=>PhoneShareStatus(next,value));
                byte[] qr=PngByteQRCodeHelper.GetQRCode(next.Url,QRCodeGenerator.ECCLevel.Q,12);
                var previous=phoneShare;phoneShare=next;previous?.Dispose();
                return new{url=next.Url,qr="data:image/png;base64,"+Convert.ToBase64String(qr),alternatives=next.Urls.Skip(1).ToArray(),expiresMinutes=15,name};
            }
            catch{next?.Dispose();throw;}
        }
        catch{try{File.Delete(file);}catch{}throw;}
    }
    object ShareWriting(Writing writing)
    {
        PhoneShareServer? next=null;
        try
        {
            next=new PhoneShareServer(new PhoneShareDocument(writing.Title,writing.Text),value=>PhoneShareStatus(next,value));
            byte[] qr=PngByteQRCodeHelper.GetQRCode(next.Url,QRCodeGenerator.ECCLevel.Q,12);
            var previous=phoneShare;phoneShare=next;previous?.Dispose();
            return new{url=next.Url,qr="data:image/png;base64,"+Convert.ToBase64String(qr),alternatives=next.Urls.Skip(1).ToArray(),expiresMinutes=15,name=writing.Title,kind="text"};
        }
        catch{next?.Dispose();throw;}
    }
    void PhoneShareStatus(PhoneShareServer? source,string value)
    {
        if(!ReferenceEquals(phoneShare,source)||IsDisposed)return;
        try{BeginInvoke((Action)(()=>Post(new{type="phoneShare",status=value})));}catch{}
    }
    void StopPhoneShare(){var active=phoneShare;phoneShare=null;active?.Dispose();}
    public static double Peak(MixSnapshot mix)
    {
        var provider=new MixProvider(mix);var buffer=new float[16384];double peak=0;int n;
        while((n=provider.Read(buffer,0,buffer.Length))>0)for(int i=0;i<n;i++)peak=Math.Max(peak,Math.Abs(buffer[i]));return peak;
    }
    public static void EncodeMp3(MixSnapshot mix,string path,double scale=1)
    {
        var partial=path+"."+Guid.NewGuid().ToString("N")+".partial.mp3";
        try
        {
            MediaFoundationEncoder.EncodeToMp3(new MixProvider(mix,scale).ToWaveProvider16(),partial,320000);
            File.Move(partial,path,true);
        }
        finally {if(File.Exists(partial))File.Delete(partial);}
    }
}
