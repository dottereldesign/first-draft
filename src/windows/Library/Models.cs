using System.Text.Json;

namespace MusicLab;

public class LibraryData
{
    public int Version { get; set; } = 13;
    public int WaveformColourVersion { get; set; }
    public string? CurrentProjectId { get; set; }
    public string? ActiveWritingId { get; set; }
    public List<Project> Projects { get; set; } = [];
    public List<Writing> Writings { get; set; } = [];
    // Also covers a library already open when the Studio build hot reloads.
    public LyricStash Stash { get => field ??= new(); set; } = new();
    public List<InspirationSong> Inspirations { get; set; } = [];
    // Preserve media and project links when opening and backing up older libraries.
    public List<SocialCampaign> SocialCampaigns { get; set; } = [];
    public List<SocialAsset> SocialAssets { get; set; } = [];
    public List<VideoPlan> VideoPlans { get; set; } = [];
    public List<AppProfile> Profiles { get; set; } = [];
    public string? ActiveProfileId { get; set; }
    public Settings Settings { get; set; } = new();
    public TerritoryWorld Territories { get; set; } = new();
}
public class Settings
{
    // Retain newer library fields across edits and backup restores.
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,System.Text.Json.JsonElement>? AdditionalData { get; set; }
    public bool StudioInternetFallback { get; set; }
    public string Theme { get; set; } = "charcoal";
    public string Waveform { get; set; } = "theme";
    public string? InputId { get; set; }
    public string? OutputId { get; set; }
    public Dictionary<string,double> TimingOffsets { get; set; } = [];
    public double WritingFontSize { get; set; } = 20;
    public double WritingLineHeight { get; set; } = 1.8;
    public string WritingPageAlignment { get; set; } = "center";
    public string LyricFontFamily { get; set; } = "system";
    public string LyricPageTheme { get; set; } = "auto";
    public bool LyricRuled { get; set; }
    public bool LyricMarginGuide { get; set; }
    public bool AutoTakeDrafts { get; set; }
    public bool ReplayAfterRecording { get; set; } = true;
    public int RecordHoldMs { get; set; } = 200;
    public double RecordLyricsWidth { get; set; } = 480;
    public string Pair => (InputId ?? "default") + "|" + (OutputId ?? "default");
    public double OffsetMs => TimingOffsets.GetValueOrDefault(Pair);
}
public class Project
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled beat";
    public string BeatFile { get; set; } = "";
    public double Duration { get; set; }
    public double Bpm { get; set; }
    public bool BpmEstimated { get; set; } = true;
    public double GridOffset { get; set; }
    public bool Grid { get; set; }
    public double Anchor { get; set; }
    public double Zoom { get; set; } = 1;
    public double ViewStart { get; set; }
    public double BeatGain { get; set; } = .75;
    public double VocalGain { get; set; } = 1;
    public bool LyricsVisible { get; set; } = true;
    public string? WritingId { get; set; }
    public string Filter { get; set; } = "all";
    public string PerformerFilter { get; set; } = "";
    public bool Loop { get; set; }
    public double LoopStart { get; set; }
    public double LoopEnd { get; set; } = 8;
    public float[] Peaks { get; set; } = [];
    public string Spectrum { get; set; } = "";
    public List<Take> Takes { get; set; } = [];
    // Legacy source references keep original audio safe during trash cleanup.
    public List<AudioSourceRegion> Comp { get; set; } = [];
    public List<SectionMarker> Markers { get; set; } = [];
    public VocalSettings NewTakeEffects { get; set; } = new();
    public InstrumentalAnalysis? Analysis { get; set; }
    public LibraryTrackMetadata Metadata { get; set; } = new();
    // Kept for backups created before desktop pad assignments were retired.
    public List<PhonePadAssignment> PhonePads { get; set; } = [];
}
public class PhonePadAssignment
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
}
public class Take
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RecordingLoop? RecordingLoop {get;set;}
    public string Role { get; set; } = "vocal";
    public DerivedRecipe? Derivation { get; set; }
    public TakeTranscript? Transcript { get; set; }
    public MelodyDocument? Melody { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Take";
    public string Performer { get; set; } = "";
    public string File { get; set; } = "";
    // Phone recordings always keep File as the untouched capture. Speaker Clean is
    // a reversible listening/export alternative, never a destructive replacement.
    public string CleanFile { get; set; } = "";
    public bool UseClean { get; set; }
    public string RecordingMode { get; set; } = "raw";
    public bool HardwareAec { get; set; }
    public double EchoDelayMs { get; set; }
    public double EchoReductionDb { get; set; }
    public int EchoQuality { get; set; }
    public double Anchor { get; set; }
    public double Start { get; set; }
    // A manual shift is relative to the captured start, including any device
    // correction already applied. Anchor remains the original punch point.
    public double? UnadjustedStart { get; set; }
    internal int TimingCorrectionMs=>(int)Math.Round(((UnadjustedStart??Start)-Start)*1000);
    internal Take WithTimingCorrection(double milliseconds)
    {
        if(!double.IsFinite(milliseconds)||milliseconds is < -1000 or > 1000||Math.Truncate(milliseconds)!=milliseconds)
            throw new InvalidDataException("Choose a whole number from −1000 to 1000 ms.");
        var copy=(Take)MemberwiseClone();
        double original=UnadjustedStart??Start;
        copy.Start=original-milliseconds/1000;
        copy.UnadjustedStart=milliseconds==0?null:original;
        return copy;
    }
    public double Duration { get; set; }
    public double TrimStart { get; set; }
    public double TrimEnd { get; set; }
    public double Gain { get; set; } = 1;
    public bool Favourite { get; set; }
    public bool Included { get; set; }
    public bool Deleted { get; set; }
    public string? WritingId { get; set; }
    public string Words { get; set; } = "";
    public List<int?> WordSyllables { get; set; } = [];
    public string? AssignedWritingId { get; set; }
    public double RecordedBpm { get; set; }
    public string? DraftWritingId { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public bool Recovered { get; set; }
    public bool TimingWarning { get; set; }
    public string RemoteUploadId { get; set; } = "";
    public float[] Peaks { get; set; } = [];
    public string Spectrum { get; set; } = "";
    public VocalSettings Effects { get; set; } = new();
}
public class VocalSettings
{
    public string Preset { get; set; } = "dry";
    public int Key { get; set; }
    public string Scale { get; set; } = "major";
    public double Amount { get; set; } = .65;
    public bool Bypassed { get; set; }
}
public class SectionMarker
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Verse";
    public double Position { get; set; }
}
public class Writing
{
    public double OriginalBpm { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Untitled writing";
    public string Text { get; set; } = "";
    public string? OwnerProfileId { get; set; }
    public List<int?> Syllables { get; set; } = [];
    public List<WritingLine> Lines { get; set; } = [];
    public List<WritingRevision> Revisions { get; set; } = [];
    public DateTime Updated { get; set; } = DateTime.UtcNow;
}
public class WritingLine
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public int? Syllables { get; set; }
    public string? RhymeGroup { get; set; }
    public bool Finished { get; set; }
    public List<string> Alternatives { get; set; } = [];
}
public class WritingRevision
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public List<WritingLine> Lines { get; set; } = [];
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class InspirationSong
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Artist { get; set; } = "";
    public string FeaturedArtists { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public int? Year { get; set; }
    public string Producer { get; set; } = "";
    public string CoverFile { get; set; } = "";
    public string AudioFile { get; set; } = "";
    public string AudioMime { get; set; } = "";
    public double AudioDuration { get; set; }
    public DateTime AudioUpdated { get; set; }
    public List<float> AudioPeaks { get; set; } = [];
    public string AudioSpectrum { get; set; } = "";
    public List<InspirationLoop> Loops { get; set; } = [];
    public List<InspirationLineNote> LineNotes { get; set; } = [];
    public List<InspirationStemSet> StemSets { get; set; } = [];
    public string Lyrics { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public bool Favourite { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public LibraryTrackMetadata Metadata { get; set; } = new();
}
public class LibraryTrackMetadata
{
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string FeaturedArtists { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public int? Year { get; set; }
    public string Genre { get; set; } = "";
    public string Composer { get; set; } = "";
    public string Producer { get; set; } = "";
    public uint? Track { get; set; }
    public uint? TrackTotal { get; set; }
    public uint? Disc { get; set; }
    public uint? DiscTotal { get; set; }
    public string Isrc { get; set; } = "";
    public string Comment { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public string CoverFile { get; set; } = "";
    public string Source { get; set; } = "";
    public DateTime Updated { get; set; }
}
public class InspirationStemSet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Mode { get; set; } = "clean";
    public string Model { get; set; } = "htdemucs";
    public double MasterGain { get; set; } = 1;
    public List<InspirationStem> Stems { get; set; } = [];
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class InspirationStem
{
    public string Name { get; set; } = "other";
    public string File { get; set; } = "";
    public long Size { get; set; }
    public double Duration { get; set; }
    public List<float> Peaks { get; set; } = [];
    public string Spectrum { get; set; } = "";
    public double Gain { get; set; } = 1;
    public bool Muted { get; set; }
    public bool Solo { get; set; }
}
public class InspirationLoop
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Practice loop";
    public double Start { get; set; }
    public double End { get; set; }
}
public class InspirationLineNote
{
    public int Line { get; set; }
    public int? Syllables { get; set; }
    public string Note { get; set; } = "";
}
public class SocialCampaign
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled campaign";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class SocialAsset
{
    // Retain newer library fields across edits and backup restores.
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,System.Text.Json.JsonElement>? AdditionalData { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled asset";
    public string File { get; set; } = "";
    public string Kind { get; set; } = "image";
    public string Mime { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Duration { get; set; }
    public string? CampaignId { get; set; }
    public string Status { get; set; } = "idea";
    public string Caption { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public string? SourceId { get; set; }
    public string Variant { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class VideoPlan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Untitled video";
    public string? LinkedProjectId { get; set; }
    public string Notes { get; set; } = "";
    public string View { get; set; } = "storyboard";
    public double Playhead { get; set; }
    public List<VideoScene> Scenes { get; set; } = [];
    public List<VideoAsset> Assets { get; set; } = [];
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Updated { get; set; } = DateTime.UtcNow;
}
public class AppProfile
{
    public bool Deleted { get; set; }
    public string GoogleSubject { get; set; } = "";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordSalt { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public int PasswordIterations { get; set; } = 210_000;
    public string HomeCountry { get; set; } = "";
    public string HomeCity { get; set; } = "";
    public string HomeTerritoryId { get; set; } = "";
    public DateTime? HomeClaimed { get; set; }
    public bool ExploreOnboarded { get; set; }
    public string AvatarFile { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Updated { get; set; } = DateTime.UtcNow;
}
public class VideoScene
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "New scene";
    public double Start { get; set; }
    public double Duration { get; set; } = 4;
    public string Aspect { get; set; } = "landscape";
    public string Notes { get; set; } = "";
    public string? AssetId { get; set; }
    public string DrawingJson { get; set; } = "[]";
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public class VideoAsset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Untitled visual";
    public string File { get; set; } = "";
    public string Kind { get; set; } = "image";
    public string Mime { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Duration { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
public record RecordingJournal(string ProjectId, Take Take);
public static class RecordingTake
{
    // Apply defaults only to newly captured takes; loading older unchecked takes must not tick them.
    public static Take Create(Project project,Writing? source,string? words=null)
    {
        var take=new Take{Name=TakeNames.Next(project),Anchor=project.Anchor,Start=project.Anchor,
            Included=true,RecordedBpm=project.Bpm,WritingId=source?.Id,Words=source==null?"":words??source.Text,Effects=Json.Clone(project.NewTakeEffects)};
        take.WordSyllables=LyricWriting.Passage(source,take.Words);
        take.File=$"projects/{project.Id}/takes/{take.Id}.wav";
        return take;
    }
}
public static class TakeNames
{
    public static int Number(string name)
    {
        var match=System.Text.RegularExpressions.Regex.Match(name,@"^(?:Take\s+)?(\d+)(?:\s*·.*)?$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if(!match.Success)match=System.Text.RegularExpressions.Regex.Match(name,@"(?:^|\s)(\d+)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success&&int.TryParse(match.Groups[1].Value,out int n)&&n<int.MaxValue?n:0;
    }
    public static string Next(Project project,Take? source=null)
    {
        var used=project.Takes.Select(t=>Number(t.Name)).ToHashSet();
        int from=source==null?0:Number(source.Name);
        int next=from>0?from+1:Math.Max(project.Takes.Count,used.DefaultIfEmpty().Max())+1;
        while(used.Contains(next))next++;
        return "Take "+next.ToString("D2");
    }
}
public static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };
    public static string Encode<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Decode<T>(string value) => JsonSerializer.Deserialize<T>(value, Options) ?? throw new InvalidDataException("Empty data.");
    public static T Clone<T>(T value) => Decode<T>(Encode(value));
}
