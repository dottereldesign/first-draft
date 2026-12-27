using System.Diagnostics;
using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    static readonly string ReportsFolder=Path.Combine(AppLog.Folder,"Reports");
    readonly Lazy<Task<StudioTrace.Entry[]>> previousEvents=new(()=>Task.Run(StudioTrace.History));
    DateTime nextViewSave=DateTime.MaxValue;
    DateTime lastStorageCheck=DateTime.MinValue;
    Task<object>? storageCheck;
    Task<LibraryHealth.Result>? fileCheck;
    LibraryHealth.Result? lastFileCheck;
    readonly Queue<object> flags=new();
    TimeSpan lastCpu;
    long lastCpuAt;
    double? cpuPercent;

    // These values are already in memory and included in every normal save.
    // Coalesce wheel/anchor/search edits. Never contend with an active take.
    void QueueViewSave()=>nextViewSave=DateTime.UtcNow.AddMilliseconds(750);
    void FlushViewWhenIdle()
    {
        if(DateTime.UtcNow<nextViewSave||closing||ending||engine?.IsRecording==true||engine?.IsPlaying==true||!commands.Wait(0))return;
        try{nextViewSave=DateTime.MaxValue;store.Save();}
        catch(Exception ex)
        {
            AppLog.Error("save",ex);
            Post(new{type="error",message="Could not save your latest timeline view. Check your library drive."});
        }
        finally{commands.Release();}
    }

    object MachineState()
    {
        using var process=Process.GetCurrentProcess();
        long now=Stopwatch.GetTimestamp();var total=process.TotalProcessorTime;
        double seconds=Stopwatch.GetElapsedTime(lastCpuAt,now).TotalSeconds;
        if(lastCpuAt==0||seconds>=.5)
        {
            if(lastCpuAt!=0)cpuPercent=Math.Round(Math.Clamp((total-lastCpu).TotalSeconds/seconds/Environment.ProcessorCount*100,0,100),1);
            lastCpu=total;lastCpuAt=now;
        }
        return new
        {
            cpuPercent,workingMB=process.WorkingSet64/1048576,managedMB=GC.GetTotalMemory(false)/1048576,
            cacheMB=cache.Values.Sum(a=>a.Samples.LongLength*sizeof(float))/1048576,
            threads=process.Threads.Count,cores=Environment.ProcessorCount,os=Environment.OSVersion.Version.ToString(),
            runtime=Environment.Version.ToString(),webview=web.CoreWebView2?.Environment.BrowserVersionString
        };
    }

    // Metadata and free space only. No crawling media folders or reading the
    // contents of a pending file or a saved document to prepare diagnostics.
    internal static object InspectStorage(string root,(string Journal,string Audio)[]? missingFiles=null)
    {
        long? freeMB=null,indexKB=null,backupKB=null;int? pending=null,pendingWithoutWav=null;
        try
        {
            var drive=new DriveInfo(Path.GetPathRoot(root)!);
            if(drive.IsReady)freeMB=drive.AvailableFreeSpace/1048576;
            var file=new FileInfo(Path.Combine(root,"library.json"));
            if(file.Exists)indexKB=(file.Length+1023)/1024;
            var backup=new FileInfo(file.FullName+".bak");
            if(backup.Exists)backupKB=(backup.Length+1023)/1024;
            var folder=Path.Combine(root,"pending");
            pending=Directory.Exists(folder)?Directory.EnumerateFiles(folder,"*.json").Count():0;
            pendingWithoutWav=missingFiles?.Count(pair=>File.Exists(Path.Combine(root,pair.Journal))&&!File.Exists(Path.Combine(root,pair.Audio)))??0;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
        return new{freeMB,indexKB,backupKB,pending,pendingWithoutWav};
    }

    async Task<object> DiagnosticSnapshot(bool refresh)
    {
        if(storageCheck==null||storageCheck.IsCompleted&&(refresh||DateTime.UtcNow-lastStorageCheck>TimeSpan.FromSeconds(20)))
        {
            lastStorageCheck=DateTime.UtcNow;
            string root=store.Root;
            var missing=store.MissingJournalFiles.ToArray();
            storageCheck=Task.Run(()=>InspectStorage(root,missing));
        }
        var history=await previousEvents.Value;
        var storage=await storageCheck;
        var data=store.Data;var p=store.Current;var prefs=data.Settings;
        return new
        {
            format=1,product="First Draft",version=typeof(MainWindow).Assembly.GetName().Version?.ToString(),
            build=typeof(MainWindow).Module.ModuleVersionId.ToString("N")[..12],
            capturedAt=DateTimeOffset.Now,mode,machine=MachineState(),storage,fileCheck=lastFileCheck,flags=flags.Reverse().ToArray(),
            library=new
            {
                projects=data.Projects.Count,takes=data.Projects.Sum(x=>x.Takes.Count(t=>!t.Deleted)),
                trash=data.Projects.Sum(x=>x.Takes.Count(t=>t.Deleted)),writings=data.Writings.Count,
                revisions=data.Writings.Sum(w=>w.Revisions.Count),references=data.Inspirations.Count,
                format=data.Version
            },
            session=new
            {
                playing=engine?.IsPlaying==true,pausedAt=engine?.PausedAt,recording=engine?.IsRecording==true,ending,
                source=playKind,duration=Math.Round(p?.Duration??0,2),zoom=Math.Round(p?.Zoom??1,2),
                takes=p?.Takes.Count(t=>!t.Deleted)??0,included=p?.Takes.Count(t=>t.Included&&!t.Deleted)??0,
                warnings=p?.Takes.Count(t=>t.TimingWarning&&!t.Deleted)??0,
                prefs.RecordHoldMs,prefs.AutoTakeDrafts,prefs.ReplayAfterRecording,offsetMs=prefs.OffsetMs,
                hearVocals,loop=p?.Loop==true,viewSaveQueued=nextViewSave!=DateTime.MaxValue
            },
            audio=engine?.Health(),
            connections=new
            {
                phoneShare=phoneShare!=null,pocketStudio=remoteStudio?.IsRunning==true,
                clients=remoteConnectedClients.Count,uploads=remoteTakeUploads.Count,
                remoteTransport=TryRemoteRecordTransport(out _,out _),internetFallback=prefs.StudioInternetFallback
            },
            trace=StudioTrace.Snapshot(),history
        };
    }

    // An allowlist of numeric UI measurements prevents arbitrary UI state or
    // raw errors from being forwarded into a support file.
    internal static object Measurements(JsonElement args,int seconds=60)
    {
        var values=new Dictionary<string,object>();
        if(!args.TryGetProperty("ui",out var ui)||ui.ValueKind!=JsonValueKind.Object)return values;
        foreach(var field in new[]{"frames","fps","frameP95","frameMax","frameGaps","longTasks","longestTask","paints","paintP95","paintMax","renderP95","renderMax","bridgeP95","bridgeMax","requests","pending","holdToCapture","releaseToSaved","viewportWidth","viewportHeight"})
            if(ui.TryGetProperty(field,out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetDouble(out var number)&&double.IsFinite(number))
                values[field]=Math.Round(Math.Clamp(number,0,1_000_000_000),2);
        if(ui.TryGetProperty("recent",out var recent)&&recent.ValueKind==JsonValueKind.Array)
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            double Ms(JsonElement point,string field)=>Math.Round(Math.Clamp(N(point,field),0,3_600_000),2);
            values["recent"]=recent.EnumerateArray().Take(60).Where(h=>h.ValueKind==JsonValueKind.Object&&N(h,"second")>now-seconds&&N(h,"second")<=now+1)
                .Select(h=>new{second=(long)N(h,"second"),frames=(int)Math.Clamp(N(h,"frames"),0,2000),frameMs=Ms(h,"frameMs"),paintMs=Ms(h,"paintMs"),taskMs=Ms(h,"taskMs")}).ToArray();
        }
        return values;
    }
    internal static object BuildReport(object snapshot,JsonElement args)
    {
        string note=S(args,"note").Trim();
        return new{note=note[..Math.Min(note.Length,1200)],ui=Measurements(args),snapshot};
    }

    async Task HandleDiagnostics(JsonElement message,string action)
    {
        string id=S(message,"id");
        try
        {
            var args=message.GetProperty("args");object? result=null;
            if(action=="clientLog")
            {
                string level=S(args,"level","error") switch{"performance"=>"performance","promise"=>"promise",_=>"error"};
                AppLog.Write("interface-"+level,Clean(S(args,"message"),4000,"Unknown interface error"));
                if(level=="performance")
                {
                    double duration=Math.Clamp(N(args,"duration"),0,86_400_000);
                    StudioTrace.Event("slow",mode,B(args,"frame")?"frameGap":"longTask",duration);
                }
                else
                {
                    string? location=StudioTrace.InterfaceLocation(S(args,"source"),(int)Math.Clamp(N(args,"line"),0,1_000_000));
                    StudioTrace.Event("error",mode,level=="promise"?"rejection":"pageError",location:location);
                }
                if(id.Length==0)return;
            }
            else if(action=="diagnosticMarker")
            {
                double? point=TryRemoteRecordTransport(out _,out double remotePosition)?remotePosition:
                    engine?.IsPlaying==true?engine.Position:mode=="record"?engine?.PausedAt??store.Current?.Anchor:null;
                string stage=engine?.IsRecording==true?"recording":mode;
                StudioTrace.Event("marker",stage,"flag",position:point);
                // Capture context while the issue is happening. No disk reads,
                // project titles, audio buffers or exception messages.
                if(flags.Count==6)flags.Dequeue();
                flags.Enqueue(new
                {
                    at=DateTimeOffset.Now,stage,songSeconds=point,playKind,playing=engine?.IsPlaying==true,
                    zoom=store.Current?.Zoom,takes=store.Current?.Takes.Count,
                    ui=Measurements(args,10),audio=engine?.Health(),machine=MachineState()
                });
            }
            else if(action=="openReports")
            {
                Directory.CreateDirectory(ReportsFolder);
                Process.Start(new ProcessStartInfo(ReportsFolder){UseShellExecute=true});
            }
            else
            {
                if(action=="checkFiles")
                {
                    long start=Stopwatch.GetTimestamp();
                    var original=store.Data;
                    if(fileCheck==null||fileCheck.IsCompleted)fileCheck=LibraryHealth.CheckFiles(store);
                    var check=await fileCheck;
                    if(ReferenceEquals(original,store.Data))lastFileCheck=check;
                    StudioTrace.Timing("checkFiles",Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                var snapshot=await DiagnosticSnapshot(B(args,"refresh"));
                if(action is "diagnostics" or "checkFiles")result=snapshot;
                else
                {
                    string report=JsonSerializer.Serialize(BuildReport(snapshot,args),new JsonSerializerOptions(Json.Options){WriteIndented=true});
                    if(action=="copyReport")Clipboard.SetText(report);
                    else if(action=="saveReport")
                    {
                        string filename=$"FirstDraft-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..5]}.json";
                        await Task.Run(()=>LibraryStore.AtomicWrite(Path.Combine(ReportsFolder,filename),report));
                        result=new{filename};
                    }
                }
            }
            if(!closing)Post(new{type="result",id,result},diagnostic:true);
        }
        catch(Exception error)
        {
            AppLog.Error(action,error);
            if(!closing&&id.Length>0)Post(new{type="error",id,message="Diagnostics could not finish. "+error.Message},diagnostic:true);
        }
    }
}
