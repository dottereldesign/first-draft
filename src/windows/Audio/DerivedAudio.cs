using System.Security.Cryptography;

namespace MusicLab;

public sealed class AudioSourceRegion
{
    public string ProjectId { get; set; } = "";
    public string TakeId { get; set; } = "";
    public string File { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Variant { get; set; } = "original";
    public int Rate { get; set; }
    public long First { get; set; }
    public long Last { get; set; }
    public double SongStart { get; set; }
    public double Gain { get; set; } = 1;
    public double Duration => (Last-First)/(double)Rate;
    public double SongEnd => SongStart+Duration;
}
public sealed class DerivedRecipe
{
    public string Kind { get; set; } = "comp";
    public string Revision { get; set; } = "1";
    public List<AudioSourceRegion> Sources { get; set; } = [];
}
public sealed class TranscriptSegment
{
    public double Start { get; set; }
    public double End { get; set; }
    public string Text { get; set; } = "";
    public string? Correction { get; set; }
}
public sealed class TakeTranscript
{
    public string Revision { get; set; } = "";
    public string Language { get; set; } = "auto";
    public AudioSourceRegion Source { get; set; } = new();
    public List<TranscriptSegment> Segments { get; set; } = [];
}
public static class DerivedAudio
{
    public static string Hash(string path) { using var f=System.IO.File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f)); }
    public static AudioSourceRegion Select(LibraryStore store,Project p,Take t,double first,double last)
    {
        if(t.Deleted)throw new InvalidOperationException("Restore the take before using it.");
        string file=t.UseClean&&!string.IsNullOrEmpty(t.CleanFile)?t.CleanFile:t.File;
        var audio=AudioData.Load(store.PathFor(file));
        first=Math.Max(first,t.TrimStart);last=Math.Min(last,t.TrimEnd);
        if(!double.IsFinite(first)||!double.IsFinite(last)||last-first<.005)throw new InvalidDataException("Select at least 5 milliseconds of the take.");
        long a=Math.Clamp((long)Math.Round(first*audio.Rate),0,audio.Samples.Length/audio.Channels);
        long b=Math.Clamp((long)Math.Round(last*audio.Rate),a,audio.Samples.Length/audio.Channels);
        return new(){ProjectId=p.Id,TakeId=t.Id,File=file,Hash=Hash(store.PathFor(file)),Variant=t.UseClean?"clean":"original",Rate=audio.Rate,First=a,Last=b,SongStart=t.Start+a/(double)audio.Rate,Gain=t.Gain};
    }
    public static void Validate(AudioSourceRegion s)
    {
        if(s==null||s.Rate is <8000 or >384000||s.First<0||s.Last<=s.First||s.Last-s.First>(long)s.Rate*3600||!double.IsFinite(s.SongStart)||!double.IsFinite(s.Gain)||s.Gain is <0 or >8||string.IsNullOrWhiteSpace(s.File)||s.Hash?.Length!=64||s.ProjectId==null||s.TakeId==null)
            throw new InvalidDataException("Invalid saved audio region.");
        if(Path.IsPathRooted(s.File)||s.File.Contains(':')||s.File.Split('/','\\').Any(x=>x is ".." or "."))throw new InvalidDataException("Audio region must stay in the library.");
    }
    public static AudioData Load(LibraryStore store,AudioSourceRegion s)
    {
        Validate(s);string path=store.PathFor(s.File);
        if(Hash(path)!=s.Hash)throw new InvalidDataException("The source audio changed. Select the phrase again.");
        var audio=AudioData.Load(path);
        if(audio.Rate!=s.Rate||s.Last>audio.Samples.Length/audio.Channels)throw new InvalidDataException("The source timing changed.");
        return audio;
    }
    public static Take Keep(LibraryStore store,Project p,AudioData audio,double start,string name,DerivedRecipe recipe,string role="vocal",MelodyDocument? melody=null,bool timingWarning=false)
    {
        if(audio.Duration<=0||audio.Samples.Any(x=>!float.IsFinite(x)))throw new InvalidDataException("The render contains invalid audio.");
        var take=new Take{Name=name,Start=start,Anchor=start,Role=role,Derivation=Json.Clone(recipe),Melody=melody==null?null:Json.Clone(melody),TimingWarning=timingWarning,Included=false,Effects=new()};
        take.File=$"derived/{take.Id}/audio.wav";var path=store.PathFor(take.File);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string partial=path+".partial";StemMixing.WriteWav(audio,partial);System.IO.File.Move(partial,path);
        store.Journal(p,take);store.Finish(p,take);return take;
    }
    public static IEnumerable<string> References(LibraryData data)=>data.Projects.SelectMany(p=>p.Comp.Concat(p.Takes.SelectMany(t=>t.Derivation?.Sources??[])).Concat(p.Takes.Where(t=>t.Transcript!=null).Select(t=>t.Transcript!.Source))).Select(s=>s.File);
}
