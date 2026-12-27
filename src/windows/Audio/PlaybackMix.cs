namespace MusicLab;

// Timeline listening follows the active tab. Song exports and recording replays keep the ticked mix.
public static class PlaybackMix
{
    public static string TimelineKind(Project project)=>project.Filter switch
    {
        "favourites"=>"favourites",
        "trash"=>"beat",
        _=>"song"
    };
    public static (double Start,double End) RehearsalRange(Project project)
    {
        double start=Math.Clamp(project.LoopStart,0,Math.Max(0,project.Duration-.005));
        return (start,Math.Clamp(project.LoopEnd,Math.Min(project.Duration,start+.005),project.Duration));
    }
    public static MixSnapshot Build(Project project, Func<string,AudioData> load, string kind="song", Take? only=null, bool withBeat=true,Func<Take,Voice>? render=null)
    {
        // First Draft Pocket owns the shared transport clock, but the desktop still
        // renders its full ticked song mix so local playback includes every take.
        if(kind=="remote-song")kind="song";
        if(kind=="timeline")kind=TimelineKind(project);
        IEnumerable<Take> takes=only!=null ? [only] : kind switch
        {
            "song"=>project.Takes.Where(t=>t.Included),
            "favourites"=>project.Takes.Where(t=>t.Favourite),
            _=>[]
        };
        return new MixSnapshot(load(project.BeatFile),withBeat?project.BeatGain:0,
            takes.Where(t=>!t.Deleted).Select(t=>(render?.Invoke(t)??VocalEffects.Render(t,load(t.File),project.Bpm)) with { Instrument=t.Role=="instrument" }).ToList(),project.VocalGain);
    }

    public static (double Start,double End) Range(Project project,Take take,bool includeTail=true)
    {
        var start=Math.Clamp(take.Start+take.TrimStart,0,project.Duration);
        var dryEnd=Math.Clamp(take.Start+take.TrimEnd,0,project.Duration);
        // Waveform loops follow the visible trim. A reverb tail must not extend
        // the section of the beat that repeats.
        var end=includeTail?Math.Clamp(take.Start+take.TrimEnd+VocalEffects.Tail(take.Effects,project.Bpm),0,project.Duration):dryEnd;
        if(dryEnd<=start)throw new InvalidOperationException("This take has no audio inside the instrumental. Restore its trim to listen.");
        return (start,end);
    }

    public static (MixSnapshot Mix,double Start,double End) SongSection(Project project,Take take,Func<string,AudioData> load)
    {
        var range=Range(project,take);
        return (Build(project,load),range.Start,range.End);
    }

    public static double AuditionStart(Project project,Take take,double? position)
    {
        var range=Range(project,take);
        return position is double time&&double.IsFinite(time)?Math.Clamp(time,range.Start,Math.Max(range.Start,range.End-.001)):range.Start;
    }

    // Timeline seeks are bounded by the instrumental, never by the last auditioned take.
    public static double TimelineSeek(Project project,double position)=>Math.Clamp(double.IsFinite(position)?position:0,0,Math.Max(0,project.Duration-.001));
    public static (MixSnapshot Mix,double Start,double End) SeekSection(Project project,string kind,double position,Func<string,AudioData> load)
        =>(Build(project,load,kind is "beat" or "timeline"?kind:"song"),TimelineSeek(project,position),project.Duration);

    public static (MixSnapshot Mix,double Start,double End) WritingSection(Project project,Take take,Func<string,AudioData> load,bool withBeat)
    {
        var range=Range(project,take);
        return (Build(project,load,"take",take,withBeat),range.Start,range.End);
    }
}

public static class TakeLyrics
{
    public static Take? ForWriting(Project project,string? preferredId)
    {
        if(project.WritingId==null)return null;
        var preferred=project.Takes.Find(t=>t.Id==preferredId&&!t.Deleted);
        if(preferred!=null&&(preferred.DraftWritingId==project.WritingId||preferred.WritingId==project.WritingId))return preferred;
        return project.Takes.Find(t=>!t.Deleted&&t.DraftWritingId==project.WritingId);
    }

    public static Writing Select(LibraryData library,Project project,Take take)
    {
        var draft=Open(library,take);
        library.ActiveWritingId=draft.Id;
        project.WritingId=draft.Id;project.LyricsVisible=true;
        return draft;
    }

    public static Writing Open(LibraryData library,Take take)
    {
        if(take.Deleted)throw new InvalidOperationException("Restore this take from Trash before adding lyrics.");
        var existing=library.Writings.Find(w=>w.Id==take.DraftWritingId);
        if(existing!=null)return existing;
        // A new working draft must never rewrite the words captured when the take was recorded.
        var draft=new Writing{Title=take.Name+" — lyrics",Text=take.Words,Syllables=LyricWriting.Targets(take.Words,take.WordSyllables),OwnerProfileId=library.ActiveProfileId};
        LyricWriting.Normalize(draft);
        library.Writings.Insert(0,draft);take.DraftWritingId=draft.Id;
        return draft;
    }
}
