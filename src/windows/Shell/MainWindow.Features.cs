using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    readonly VocalRenderCache vocalCache=new();
    bool effectsWithBeat=true;
    sealed record ComparisonSession(string ProjectId,string A,string B,string Side,bool WithBeat,bool Match,ComparisonPlan Plan);
    ComparisonSession? comparison;
    object? ComparisonInfo()=>comparison==null?null:new{a=comparison.A,b=comparison.B,side=comparison.Side,withBeat=comparison.WithBeat,match=comparison.Match,start=comparison.Plan.Start,end=comparison.Plan.End};
    string TakeAudioFile(Take t)=>t.UseClean&&!string.IsNullOrWhiteSpace(t.CleanFile)&&File.Exists(store.PathFor(t.CleanFile))?t.CleanFile:t.File;
    Voice RenderVoice(Project p,Take t)=>vocalCache.Get(p,t,Audio(TakeAudioFile(t)));
    async Task PrepareVoice(Project p,Take t)
    {
        var audio=Audio(TakeAudioFile(t));await Task.Run(()=>vocalCache.Get(p,t,audio));
    }
    (double Start,double End) EffectsRange(Project p,Take t)
    {
        var range=PlaybackMix.Range(p,t);var active=Json.Clone(t.Effects);active.Bypassed=false;
        return (range.Start,Math.Min(p.Duration,t.Start+t.TrimEnd+VocalEffects.Tail(active,p.Bpm)));
    }
    async Task<bool> HandleFeature(string command,JsonElement a,Project? p)
    {
        if(command=="endCompare"){if(playKind=="comparison")engine!.Stop();comparison=null;return true;}
        if(command=="endEffects"){if(playKind=="effects")engine!.Stop();return true;}
        if(command is not ("effects" or "effectsDefault" or "effectsPreview" or "effectsPlayback" or "speakerClean" or "compare" or "markerSave" or "markerDelete" or "markerJump" or "producerExport"))return false;
        if(p==null||p.Id!=S(a,"projectId"))throw new InvalidOperationException("The instrumental changed. Open this control again.");
        Take Find(string key="id")=>p.Takes.Find(t=>t.Id==S(a,key)&&!t.Deleted)??throw new InvalidOperationException("Choose a recording outside Trash.");
        switch(command)
        {
            case "speakerClean":
            {
                var cleanTake=Find();if(!string.IsNullOrWhiteSpace(cleanTake.CleanFile)&&File.Exists(store.PathFor(cleanTake.CleanFile)))throw new InvalidOperationException("This take already has a Speaker Clean version.");
                Post(new{type="busy",message="Measuring the speaker path and building a reversible clean copy…"});
                var raw=await LoadAudioAsync(cleanTake.File);var beat=await LoadAudioAsync(p.BeatFile);
                var cleaned=await Task.Run(()=>SpeakerCleaner.Process(raw,beat,cleanTake.Start));
                string relative=$"projects/{p.Id}/takes/{cleanTake.Id}-speaker-clean.wav",destination=store.PathFor(relative),partial=destination+".partial";
                try{SpeakerCleaner.Write(cleaned.Audio,partial);File.Move(partial,destination,true);}finally{try{File.Delete(partial);}catch{}}
                cleanTake.CleanFile=relative;cleanTake.UseClean=cleaned.Quality>=20;cleanTake.EchoDelayMs=cleaned.DelayMs;cleanTake.EchoReductionDb=cleaned.ReductionDb;cleanTake.EchoQuality=cleaned.Quality;
                var cleanWave=await Task.Run(()=>(cleanTake.UseClean?cleaned.Audio:raw).Waveform());cleanTake.Peaks=cleanWave.Peaks;cleanTake.Spectrum=cleanWave.Spectrum;vocalCache.Clear();store.Save();RefreshPlayback();
                AppLog.Write("speaker-clean",$"take={cleanTake.Id[..Math.Min(8,cleanTake.Id.Length)]} retrofit=true delayMs={cleaned.DelayMs:F1} reductionDb={cleaned.ReductionDb:F1} quality={cleaned.Quality}");
                Post(new{type="notice",message=$"Speaker Clean created for {cleanTake.Name}. Original is still safe."});break;
            }
            case "effects":
                var take=Find();var previous=Json.Clone(take.Effects);
                var settings=new VocalSettings{Preset=S(a,"preset",previous.Preset),Amount=N(a,"amount",previous.Amount),Bypassed=B(a,"bypassed",previous.Bypassed),Key=(int)N(a,"key",previous.Key),Scale=S(a,"scale",previous.Scale)};
                if(!VocalEffects.Valid(settings))throw new InvalidOperationException("Choose an available preset and an Amount from 0 to 100%.");
                // Prepare before committing, so a decoding/processing failure does not change the saved take.
                var candidate=Json.Clone(take);candidate.Effects=settings;
                Post(new{type="busy",message="Preparing vocal preset…"});await PrepareVoice(p,candidate);
                take.Effects=settings;
                try{store.Save();}catch{take.Effects=previous;throw;}
                undo.Push(()=>{var target=p.Takes.Find(t=>t.Id==take.Id);if(target!=null)target.Effects=previous;});
                if(engine!.IsPlaying&&currentTake==take.Id&&(playKind is "take" or "writing" or "effects"))
                {
                    if(playKind=="effects"&&previous.Preset==settings.Preset&&previous.Amount==settings.Amount)engine.Refresh(Mix(p,"take",take,effectsWithBeat));
                    else if(playKind=="effects"){var range=EffectsRange(p,take);engine.Play(Mix(p,"take",take,effectsWithBeat),range.Start,range.End,true);}
                    else PlayTake(p,take,playKind=="writing",loopTake:playKind=="take"&&engine.ReadTransport().Loop!=null);
                }
                else RefreshPlayback();
                break;
            case "effectsDefault":
                var previousDefault=p.NewTakeEffects;p.NewTakeEffects=Json.Clone(Find().Effects);
                try{store.Save();}catch{p.NewTakeEffects=previousDefault;throw;}
                Post(new{type="notice",message="This preset will be used for new takes on this instrumental. Existing takes are unchanged."});break;
            case "effectsPlayback":
                var previewTake=Find();effectsWithBeat=B(a,"withBeat",true);
                if(engine!.IsPlaying&&playKind=="effects"&&currentTake==previewTake.Id)engine.Refresh(Mix(p,"take",previewTake,effectsWithBeat));break;
            case "effectsPreview":
                var preview=Find();bool toggle=B(a,"toggle",true);effectsWithBeat=B(a,"withBeat",true);
                if(toggle&&engine!.IsPlaying&&playKind=="effects"&&currentTake==preview.Id)engine.Stop();
                else
                {
                    await PrepareVoice(p,preview);var range=EffectsRange(p,preview);currentTake=preview.Id;
                    if(!toggle&&engine!.IsPlaying&&playKind=="effects")engine.Refresh(Mix(p,"take",preview,effectsWithBeat));
                    else {playKind="effects";engine!.Play(Mix(p,"take",preview,effectsWithBeat),range.Start,range.End,true);}
                }
                break;
            case "compare":
                var aa=Find("a");var bb=Find("b");string side=S(a,"side")=="B"?"B":"A";
                bool withBeat=B(a,"withBeat",true),match=B(a,"match",true);
                var old=comparison;
                bool same=old?.ProjectId==p.Id&&old.A==aa.Id&&old.B==bb.Id&&old.WithBeat==withBeat&&old.Match==match;
                ComparisonPlan plan;
                if(same)plan=old!.Plan;
                else
                {
                    await PrepareVoice(p,aa);await PrepareVoice(p,bb);
                    var va=RenderVoice(p,aa);var vb=RenderVoice(p,bb);var beat=Audio(p.BeatFile);
                    plan=await Task.Run(()=>TakeComparison.Build(p,aa,bb,_=>beat,withBeat,match,t=>t.Id==aa.Id?va:vb));
                }
                bool continues=old?.ProjectId==p.Id&&old.A==aa.Id&&old.B==bb.Id&&engine!.IsPlaying&&playKind=="comparison";
                comparison=new(p.Id,aa.Id,bb.Id,side,withBeat,match,plan);currentTake=side=="A"?aa.Id:bb.Id;
                var selected=side=="A"?plan.A:plan.B;
                if(continues)engine!.Refresh(selected);else engine!.Play(selected,plan.Start,plan.End,true);
                playKind="comparison";break;
            case "markerSave":
            case "markerDelete":
                var original=p.Markers.Select(Json.Clone).ToList();
                try
                {
                    if(command=="markerSave")SectionMarkers.Save(p,S(a,"id") is ""?null:S(a,"id"),S(a,"name"),N(a,"position",p.Anchor));
                    else if(p.Markers.RemoveAll(m=>m.Id==S(a,"id"))==0)throw new InvalidOperationException("This marker no longer exists.");
                    store.Save();
                }
                catch{p.Markers=original;throw;}
                undo.Push(()=>p.Markers=original);break;
            case "markerJump":
                var marker=p.Markers.Find(m=>m.Id==S(a,"id"))??throw new InvalidOperationException("This marker no longer exists.");
                if(engine!.PausedAt!=null)engine.Stop();
                p.Anchor=Math.Min(marker.Position,Math.Max(0,p.Duration-.02));p.Loop=false;
                double visible=p.Duration/p.Zoom;
                if(p.Anchor<p.ViewStart||p.Anchor>p.ViewStart+visible)p.ViewStart=Math.Clamp(p.Anchor-visible*.15,0,p.Duration-visible);
                if(engine!.IsPlaying){playKind="timeline";engine.Play(Mix(p,"timeline"),p.Anchor,p.Duration);}store.Save();break;
            case "producerExport":await ExportProducer(p,B(a,"withDemo",true));break;
        }
        return true;
    }
    async Task ExportProducer(Project p,bool withDemo)
    {
        if(!p.Takes.Any(t=>t.Included&&!t.Deleted))throw new InvalidOperationException("Tick at least one recording to export vocals.");
        using var dialog=new SaveFileDialog{Filter="Producer vocals ZIP|*.zip",FileName=ProducerExport.SafeName(p.Name)+" - vocals.zip"};
        engine!.Stop();
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        if(Path.GetFullPath(dialog.FileName).StartsWith(store.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Export outside the managed library to keep original audio safe.");
        Post(new{type="busy",message="Exporting aligned dry vocals…"});
        // Snapshot metadata; worker decodes only immutable files, without touching the UI audio cache.
        var snapshot=Json.Clone(p);var mix=withDemo?Mix(p):null;
        await Task.Run(()=>ProducerExport.Write(snapshot,file=>
        {
            var take=snapshot.Takes.Find(t=>t.File==file);string selected=take is null?file:TakeAudioFile(take);
            return AudioData.Load(store.PathFor(selected));
        },dialog.FileName,mix==null?null:path=>
        {
            var level=AudioMetrics.Measure(mix);double scale=level.TruePeakDb>-.2?Math.Pow(10,(-.2-level.TruePeakDb)/20):1;EncodeMp3(mix,path,scale);
        }));
        Post(new{type="notice",message="Producer ZIP saved. Import every WAV at 0:00. Original recordings were not changed."});
    }
}
