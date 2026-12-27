using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MusicLab;

// Diagnostics are deliberately independent of the song database. Raw log
// lines, exception text, command arguments and user documents never enter a
// snapshot. Even prior-session events are reconstructed from known fields.
internal static class StudioTrace
{
    internal sealed record Entry(DateTimeOffset At,string Kind,string Stage,string Code,double Ms=0,double WaitMs=0,double? SongSeconds=null,string? Location=null,int Count=1);
    internal sealed record Metric(string Stage,int Count,double LastMs,double P95Ms,double MaxMs,double MaxWaitMs);
    sealed class Series
    {
        public readonly Queue<double> Values=new(120);
        public int Count;
        public double Worst,Wait;
        public void Add(double ms,double wait)
        {
            if(Values.Count>=120)Values.Dequeue();
            Values.Enqueue(ms);Count++;Worst=Math.Max(Worst,ms);Wait=Math.Max(Wait,wait);
        }
        public Metric Read(string key)
        {
            var sorted=Values.Order().ToArray();
            return new(key,Count,Values.Last(),sorted[(int)Math.Ceiling(sorted.Length*.95)-1],Worst,Wait);
        }
    }

    static readonly object Gate=new();
    static readonly Queue<Entry> Events=new(180),Issues=new(60);
    static readonly Dictionary<string,Series> Metrics=new();
    static readonly Stopwatch Session=Stopwatch.StartNew();
    static int errors,slow,markers,largestPayload;
    static long characters;
    static readonly HashSet<string> AllowedStages=new((
        "app hello startup shutdown transport-timer save librarySave journal takeSaved take-save take-replay recording audio-input audio-output "+
        "interface interface-error interface-promise interface-performance web-message webview-failure webview-navigation bridge serialize queue "+
        "recordBegin recordEnd recordPreferences tapSpace restart play stop blur seek playhead waveform viewport project mode selectProject import youtubeImport cancelYoutubeImport "+
        "take reorder undo duplicateTake trashTakes emptyTrash audition loopBars compare endCompare effects effectsPreview speakerClean "+
        "toolsStatus reanalyze markerSave markerDelete markerJump writing newWriting deleteWritings writingPlay writingPlayback "+
        "openTakeWriting focusWritingTake selectWriting writingLinks writingAppearance recordLayout restoreWritingRevision appearance recordLayout "+
        "checkTiming cancelTimingCheck saveTakeTiming previewTakeTiming stopTimingPreview "+
        "monitor devices refreshDevices offset hearVocals recentArm recentKeep libraryPlay libraryStop libraryDelete libraryMetadataDetail "+
        "inspoDetail inspoCoverSearch inspoCoverSet remoteStart remoteOffer remoteStop remoteTakeBegin remoteTakeChunk remoteTakeFinish "+
        "phoneShare phoneShareStop writingShare export exportCheck producerExport backup restore rhymes rhymesBatch rhymeLookup "+
        "checkFiles copyReport saveReport diagnostics diagnosticMarker openLogs openLibrary capture hold render timeline longTask frameGap "+
        "record library write studioHome inspo other").Split(' ',StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);

    static string Stage(string value)
    {
        if(value.StartsWith("command:",StringComparison.Ordinal))value=value[8..];
        return AllowedStages.Contains(value)?value:"other";
    }
    static double Round(double ms)=>Math.Round(double.IsFinite(ms)?Math.Clamp(ms,0,86_400_000):0,2);

    public static void Timing(string stage,double ms,double waitMs=0)
    {
        stage=Stage(stage);ms=Round(ms);waitMs=Round(waitMs);
        lock(Gate)
        {
            if(!Metrics.TryGetValue(stage,out var series))Metrics[stage]=series=new Series();
            series.Add(ms,waitMs);
        }
        bool delayed=ms>=250;
        if(delayed||stage is not ("serialize" or "toolsStatus" or "remoteTakeChunk" or "other"))
            Event(delayed?"slow":"action",stage,delayed?"slow":"done",ms,waitMs);
    }
    public static void Payload(int size,double ms)
    {
        lock(Gate){characters+=size;largestPayload=Math.Max(size,largestPayload);}
        Timing("serialize",ms);
    }
    public static void Fault(string stage,Exception error)
    {
        // A source location is useful for debugging without the message,
        // stack arguments, absolute paths or file names from a user's disk.
        string where=error.GetType().Name;
        try
        {
            var frame=new StackTrace(error,true).GetFrames().FirstOrDefault(f=>f.GetMethod()?.DeclaringType?.Namespace=="MusicLab");
            if(frame?.GetMethod() is { } method)
            {
                string type=method.DeclaringType!.Name;
                where+=" · "+type+"."+method.Name;
                if(frame.GetFileLineNumber()>0)where+=" · line "+frame.GetFileLineNumber();
            }
        }
        catch{} // Logging must remain usable when symbols are absent.
        Event("error",stage,"0x"+error.HResult.ToString("X8",CultureInfo.InvariantCulture),location:where);
    }
    public static void Event(string kind,string stage,string code,double ms=0,double waitMs=0,double? position=null,string? location=null)
    {
        var entry=new Entry(DateTimeOffset.Now,kind,Stage(stage),code,Round(ms),Round(waitMs),
            position is double at&&double.IsFinite(at)?Math.Round(Math.Max(0,at),3):null,location);
        lock(Gate)
        {
            if(Events.Count>=180)Events.Dequeue();
            Events.Enqueue(entry);
            if(kind!="action")
            {
                if(Issues.Count>=60)Issues.Dequeue();
                Issues.Enqueue(entry);
                if(kind=="error")errors++;
                if(kind=="slow")slow++;
                if(kind=="marker")markers++;
            }
        }
        if(kind!="action")
            AppLog.Write("studio",FormattableString.Invariant($"kind={kind} stage={entry.Stage} code={code} ms={entry.Ms:F0} wait={entry.WaitMs:F0} at={entry.SongSeconds:F3}"));
    }
    public static object Snapshot()
    {
        lock(Gate)return new
        {
            seconds=(long)Session.Elapsed.TotalSeconds,errors,slow,markers,largestPayload,characters,
            metrics=Metrics.Select(pair=>pair.Value.Read(pair.Key)).OrderByDescending(x=>x.MaxMs).ToArray(),
            events=Events.Reverse().ToArray(),issues=Issues.Reverse().ToArray()
        };
    }

    public static string? InterfaceLocation(string source,int line)=>source switch
    {
        "app.js" or "record-timeline.js" or "timeline-view.js" or "record-tools.js" or "diagnostics.js" or
        "studio-settings.js" or "features.js" or "library.js" or "creative-hubs.js" or "stash.js" or "stash-model.js" or
        "space-gesture.js" or "lyrics-ui.js" or "writing-editor.js" or "appearance.js" or "waveform-view.js" or
        "project-tools.js" or "studio-home.js" or "primary-navigation.js" or "writing-manager.js" =>source+" · line "+Math.Clamp(line,0,1_000_000),
        _=>null
    };
    internal static Entry? HistoryEntry(string line)
    {
        var fields=line.Split('\t',4);
        if(fields.Length!=4||fields[1]==Environment.ProcessId.ToString()||
           !DateTimeOffset.TryParse(fields[0],CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var time))return null;
        string area=fields[2],text=fields[3];
        if(text.Length>1024)text=text[..1024];
        if(area=="studio")
        {
            var m=Regex.Match(text,@"^kind=(slow|marker|error|warning) stage=([A-Za-z-]+) code=(0x[0-9A-F]{8}|slow|flag|timingWarning|longTask|frameGap|pageError|rejection|fallback|stalled|missing|crash|inputGap|outputGap|timestamp|recovery) ms=(\d{1,9}) wait=(\d{1,9})(?: at=(\d{1,8}\.\d{3})?)?$");
            if(m.Success)return new(time,m.Groups[1].Value,Stage(m.Groups[2].Value),m.Groups[3].Value,
                double.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture),double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture),
                m.Groups[6].Success?double.Parse(m.Groups[6].Value,CultureInfo.InvariantCulture):null);
        }
        if(area is "slow-command" or "interface-performance")
        {
            var m=Regex.Match(text,@"^(?:name=([A-Za-z]+) elapsedMs=|longTaskMs=)(\d{1,9})\b");
            if(m.Success)return new(time,"slow",area=="slow-command"?Stage(m.Groups[1].Value):"interface","slow",int.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture));
        }
        if(area is "audio-input" or "audio-output" or "webview-failure" or "interface-error" or "interface-promise" || area.StartsWith("command:",StringComparison.Ordinal))
        {
            var hr=Regex.Match(text,@"\b0x[0-9A-Fa-f]{8}\b");
            string? location=null;
            if(area=="interface-error")
            {
                var script=Regex.Match(text,@" · ([a-z-]{1,40}\.js)(?:\?[^: ]{1,60})?:(\d{1,6}):");
                if(script.Success)location=InterfaceLocation(script.Groups[1].Value,int.Parse(script.Groups[2].Value,CultureInfo.InvariantCulture));
            }
            return new(time,"error",Stage(area),hr.Success?hr.Value:"error",Location:location);
        }
        return null;
    }

    // Collapse a burst of the same fault while keeping the latest timestamp.
    // Repeated flags and distinct source locations must remain independent.
    internal static Entry[] Summarise(IEnumerable<Entry> entries)
    {
        var result=new List<Entry>();Entry? previous=null;
        foreach(var entry in entries)
        {
            if(entry.Kind=="error"&&previous is {Kind:"error"}&&entry.Stage==previous.Stage&&entry.Code==previous.Code&&
                entry.Location==previous.Location&&Math.Abs((previous.At-entry.At).TotalSeconds)<2)
            {
                result[^1]=result[^1] with{Count=result[^1].Count+1};
                previous=entry;continue;
            }
            if(entry.Kind!="marker"&&result.Any(e=>e.Kind==entry.Kind&&e.Stage==entry.Stage&&
                (e.Location==entry.Location||e.Location==null||entry.Location==null)&&Math.Abs((e.At-entry.At).TotalMilliseconds)<100))continue;
            if(result.Count==40)break;
            result.Add(entry);previous=entry;
        }
        return result.ToArray();
    }
    public static Entry[] History()
    {
        var result=new List<Entry>();
        try
        {
            foreach(string path in new[]{AppLog.CurrentFile,AppLog.CurrentFile+".1"})
            {
                if(!File.Exists(path))continue;
                using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                stream.Position=Math.Max(0,stream.Length-512*1024);
                using var reader=new StreamReader(stream);
                foreach(string line in reader.ReadToEnd().Split('\n').Reverse())
                {
                    var entry=HistoryEntry(line.TrimEnd('\r'));
                    if(entry!=null)result.Add(entry);
                }
            }
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
        return Summarise(result);
    }
}
