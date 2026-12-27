using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MusicLab;

public sealed record MetadataCandidate(
    string Id,string Source,int Confidence,string Title,string Artist,string Album,string AlbumArtist,
    int? Year,string Genre,string Composer,string Producer,uint? Track,uint? TrackTotal,uint? Disc,uint? DiscTotal,
    string Isrc,string Comment,string CoverData);

public static class AudioMetadataService
{
    static readonly HashSet<string> WritableExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".aif", ".aiff" };

    public static bool CanWrite(string path) => WritableExtensions.Contains(Path.GetExtension(path));

    public static LibraryTrackMetadata Read(string path)
    {
        using var file=TagLib.File.Create(path);var tag=file.Tag;
        return new LibraryTrackMetadata
        {
            Title=tag.Title??"",Artist=tag.FirstPerformer??"",Album=tag.Album??"",AlbumArtist=tag.FirstAlbumArtist??"",
            Year=tag.Year==0?null:(int)tag.Year,Genre=tag.FirstGenre??"",Composer=tag.FirstComposer??"",
            Track=tag.Track==0?null:tag.Track,TrackTotal=tag.TrackCount==0?null:tag.TrackCount,
            Disc=tag.Disc==0?null:tag.Disc,DiscTotal=tag.DiscCount==0?null:tag.DiscCount,Comment=tag.Comment??"",
            Source="Embedded tags",Updated=DateTime.UtcNow
        };
    }

    public static void Write(string path,LibraryTrackMetadata metadata,string? coverData=null)
    {
        if(!CanWrite(path))return;
        using var file=TagLib.File.Create(path);var tag=file.Tag;
        tag.Title=metadata.Title;tag.Performers=Values(metadata.Artist);tag.Album=metadata.Album;tag.AlbumArtists=Values(metadata.AlbumArtist);
        tag.Year=(uint)Math.Max(0,metadata.Year??0);tag.Genres=Values(metadata.Genre);tag.Composers=Values(metadata.Composer);
        tag.Track=metadata.Track??0;tag.TrackCount=metadata.TrackTotal??0;tag.Disc=metadata.Disc??0;tag.DiscCount=metadata.DiscTotal??0;tag.Comment=metadata.Comment;
        if(!string.IsNullOrWhiteSpace(coverData))
        {
            var parsed=ParseCover(coverData);tag.Pictures=[new TagLib.Picture(new TagLib.ByteVector(parsed.Bytes)){MimeType=parsed.Mime,Type=TagLib.PictureType.FrontCover,Description="Cover"}];
        }
        file.Save();
    }

    public static (string Mime,byte[] Bytes) ParseCover(string data)
    {
        int comma=data.IndexOf(',');if(!data.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase)||comma<12)throw new InvalidDataException("That cover image was invalid.");
        string mime=data[5..data.IndexOf(';')];byte[] bytes=Convert.FromBase64String(data[(comma+1)..]);
        if(mime is not ("image/jpeg" or "image/png")||bytes.Length is < 32 or > 4_000_000)throw new InvalidDataException("Use a JPG or PNG cover under 4 MB.");
        return (mime,bytes);
    }

    static string[] Values(string value)=>string.IsNullOrWhiteSpace(value)?[]:value.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
}

public static class MetadataLookupService
{
    sealed class DeezerSearch { [JsonPropertyName("data")] public List<DeezerTrack> Data { get; set; }=[]; }
    sealed class DeezerTrack
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("title")] public string Title { get; set; }="";
        [JsonPropertyName("title_short")] public string TitleShort { get; set; }="";
        [JsonPropertyName("track_position")] public uint Track { get; set; }
        [JsonPropertyName("disk_number")] public uint Disc { get; set; }
        [JsonPropertyName("isrc")] public string Isrc { get; set; }="";
        [JsonPropertyName("artist")] public DeezerArtist Artist { get; set; }=new();
        [JsonPropertyName("album")] public DeezerAlbum Album { get; set; }=new();
    }
    sealed class DeezerArtist { [JsonPropertyName("name")] public string Name { get; set; }=""; }
    sealed class DeezerAlbum { [JsonPropertyName("title")] public string Title { get; set; }=""; [JsonPropertyName("cover_big")] public string Cover { get; set; }=""; }
    sealed class MbSearch { [JsonPropertyName("recordings")] public List<MbRecording> Recordings { get; set; }=[]; }
    sealed class MbRecording
    {
        [JsonPropertyName("id")] public string Id { get; set; }="";[JsonPropertyName("title")] public string Title { get; set; }="";
        [JsonPropertyName("score")] public int Score { get; set; }[JsonPropertyName("artist-credit")] public List<MbCredit> Credits { get; set; }=[];
        [JsonPropertyName("releases")] public List<MbRelease> Releases { get; set; }=[];[JsonPropertyName("isrcs")] public List<string> Isrcs { get; set; }=[];
    }
    sealed class MbCredit { [JsonPropertyName("name")] public string Name { get; set; }=""; }
    sealed class MbRelease { [JsonPropertyName("title")] public string Title { get; set; }="";[JsonPropertyName("date")] public string Date { get; set; }="";[JsonPropertyName("release-group")] public MbReleaseGroup Group { get; set; }=new(); }
    sealed class MbReleaseGroup { [JsonPropertyName("id")] public string Id { get; set; }=""; }

    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(20),MaxResponseContentBufferSize=6_000_000};
    static MetadataLookupService()=>Client.DefaultRequestHeaders.UserAgent.ParseAdd("FirstDraft/0.17.0 (+https://github.com/dottereldesign/first-draft)");

    public static async Task<IReadOnlyList<MetadataCandidate>> Find(string artist,string title,string album,CancellationToken token=default)
    {
        artist=Clean(artist,200);title=Clean(title,300);album=Clean(album,300);
        if(string.IsNullOrWhiteSpace(title)&&string.IsNullOrWhiteSpace(album))throw new InvalidDataException("Add a song title or album before finding metadata.");
        var deezer=Try(()=>Deezer(artist,title,album,token));var musicBrainz=Try(()=>MusicBrainz(artist,title,album,token));
        await Task.WhenAll(deezer,musicBrainz);var results=(await deezer).Concat(await musicBrainz)
            .GroupBy(x=>Normalize(x.Artist)+"\n"+Normalize(x.Title)+"\n"+Normalize(x.Album)).Select(x=>x.OrderByDescending(v=>v.Confidence).First())
            .OrderByDescending(x=>x.Confidence).Take(12).ToList();
        if(results.Count==0)throw new InvalidOperationException("No close metadata matches were found. Try a shorter title or correct the artist, then search again.");
        return results;
    }

    static async Task<IReadOnlyList<MetadataCandidate>> Try(Func<Task<IReadOnlyList<MetadataCandidate>>> run){try{return await run();}catch(Exception ex) when(ex is HttpRequestException or JsonException or TaskCanceledException){return [];}}
    static async Task<IReadOnlyList<MetadataCandidate>> Deezer(string artist,string title,string album,CancellationToken token)
    {
        string q=(artist.Length>0?$"artist:\"{artist}\" ":"")+(title.Length>0?$"track:\"{title}\"":$"album:\"{album}\"");
        var found=await Client.GetFromJsonAsync<DeezerSearch>("https://api.deezer.com/search/track?limit=15&q="+Uri.EscapeDataString(q),Json.Options,token)??new();
        var results=new List<MetadataCandidate>();foreach(var x in found.Data)
        {
            int confidence=Score(artist,title,album,x.Artist.Name,x.TitleShort.Length>0?x.TitleShort:x.Title,x.Album.Title);if(confidence<45)continue;
            string cover=await Download(x.Album.Cover,token)??"";
            results.Add(new($"deezer-{x.Id}","Deezer",confidence,Clean(x.TitleShort.Length>0?x.TitleShort:x.Title,300),Clean(x.Artist.Name,200),Clean(x.Album.Title,300),Clean(x.Artist.Name,200),null,"","","",x.Track==0?null:x.Track,null,x.Disc==0?null:x.Disc,null,Clean(x.Isrc,30),"",cover));
            if(results.Count==6)break;
        }return results;
    }
    static async Task<IReadOnlyList<MetadataCandidate>> MusicBrainz(string artist,string title,string album,CancellationToken token)
    {
        string query=(artist.Length>0?$"artist:\"{artist.Replace("\"","\\\"")}\" AND ":"")+$"recording:\"{title.Replace("\"","\\\"")}\"";
        var found=await Client.GetFromJsonAsync<MbSearch>("https://musicbrainz.org/ws/2/recording/?fmt=json&limit=15&query="+Uri.EscapeDataString(query),Json.Options,token)??new();
        var results=new List<MetadataCandidate>();foreach(var x in found.Recordings.Take(10))
        {
            string credited=string.Join(" & ",x.Credits.Select(c=>c.Name).Where(v=>v.Length>0).Distinct(StringComparer.OrdinalIgnoreCase));var release=x.Releases.FirstOrDefault(r=>album.Length==0||Similar(album,r.Title))??x.Releases.FirstOrDefault();
            int confidence=Math.Min(100,Math.Max(x.Score,Score(artist,title,album,credited,x.Title,release?.Title??"")));if(confidence<45)continue;
            string cover="";if(Guid.TryParse(release?.Group.Id,out _))cover=await Download($"https://coverartarchive.org/release-group/{release.Group.Id}/front-500",token,true)??"";
            int? year=release?.Date?.Length>=4&&int.TryParse(release.Date[..4],out int parsed)?parsed:null;
            results.Add(new(x.Id,"MusicBrainz",confidence,Clean(x.Title,300),Clean(credited,200),Clean(release?.Title??"",300),Clean(credited,200),year,"","","",null,null,null,null,Clean(x.Isrcs.FirstOrDefault()??"",30),"",cover));
            if(results.Count==6)break;
        }return results;
    }
    static async Task<string?> Download(string url,CancellationToken token,bool coverArchive=false)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri))return null;if(uri.Scheme=="http"&&(coverArchive||uri.Host.EndsWith(".dzcdn.net",StringComparison.OrdinalIgnoreCase)))uri=new UriBuilder(uri){Scheme="https",Port=-1}.Uri;
        if(uri.Scheme!="https"||!(uri.Host.EndsWith(".dzcdn.net",StringComparison.OrdinalIgnoreCase)||uri.Host.Equals("coverartarchive.org",StringComparison.OrdinalIgnoreCase)))return null;
        using var response=await Client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);if(!response.IsSuccessStatusCode)return null;byte[] bytes=await response.Content.ReadAsByteArrayAsync(token);string mime=response.Content.Headers.ContentType?.MediaType??"image/jpeg";
        return bytes.Length is >31 and <=4_000_000&&mime is "image/jpeg" or "image/png"?$"data:{mime};base64,{Convert.ToBase64String(bytes)}":null;
    }
    static int Score(string wa,string wt,string wl,string fa,string ft,string fl){int score=0;if(Similar(wt,ft))score+=55;if(wa.Length==0||Similar(wa,fa))score+=30;if(wl.Length==0||Similar(wl,fl))score+=15;return score;}
    static bool Similar(string a,string b){a=Normalize(a);b=Normalize(b);return a==b||(a.Length>=5&&b.Length>=5&&(a.Contains(b)||b.Contains(a)));}
    static string Normalize(string value)=>new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    static string Clean(string value,int max)=>new string(value.Where(c=>!char.IsControl(c)).Take(max).ToArray()).Trim();
}
