using System.Buffers.Binary;
using System.Text;

namespace MusicLab;

public sealed partial class LibraryStore
{
    static readonly Dictionary<string,string> InspirationAudioTypes=new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp3"]="audio/mpeg",[".wav"]="audio/wav",[".flac"]="audio/flac",[".m4a"]="audio/mp4",
        [".aac"]="audio/aac",[".wma"]="audio/x-ms-wma",[".aif"]="audio/aiff",[".aiff"]="audio/aiff"
    };
    public static bool InspirationAudioType(string name,out string mime)=>
        InspirationAudioTypes.TryGetValue(Path.GetExtension(name),out mime!);

    public InspirationSong ImportInspirationAudio(string source,InspirationSong? song=null,string? displayName=null)
    {
        if(!File.Exists(source))throw new FileNotFoundException("That audio file is no longer available.",source);
        string name=Path.GetFileName(string.IsNullOrWhiteSpace(displayName)?source:displayName);
        if(!InspirationAudioType(name,out string mime))throw new InvalidDataException("Use MP3, WAV, FLAC, M4A, AAC, WMA or AIFF audio.");
        var info=new FileInfo(source);if(info.Length==0)throw new InvalidDataException("That audio file is empty.");
        if(info.Length>2L*1024*1024*1024)throw new InvalidDataException("Keep each inspiration audio file under 2 GB.");
        var audio=AudioData.Load(source);if(audio.Duration<.05)throw new InvalidDataException("That audio file is too short to practise with.");
        bool added=song==null;if(added)song=new InspirationSong();
        var target=song!;var previousState=added?null:Json.Clone(target);var tags=InspirationAudioMetadata.Read(source);
        string fallback=Path.GetFileNameWithoutExtension(name).Trim(),fallbackArtist="";
        int split=fallback.IndexOf(" - ",StringComparison.Ordinal);
        if(split>0){fallbackArtist=fallback[..split].Trim();fallback=fallback[(split+3)..].Trim();}
        if(added||string.IsNullOrWhiteSpace(target.Title)||target.Title=="Untitled song")target.Title=First(tags.Title,fallback,"Untitled song");
        if(added||string.IsNullOrWhiteSpace(target.Artist)||target.Artist=="Unknown artist")target.Artist=First(tags.Artist,fallbackArtist,"Unknown artist");
        if(string.IsNullOrWhiteSpace(target.Album))target.Album=tags.Album;
        if(target.Year==null)target.Year=tags.Year;
        try
        {
            var embedded=AudioMetadataService.Read(source);target.Metadata??=new();
            if(string.IsNullOrWhiteSpace(target.Metadata.Title))target.Metadata.Title=First(embedded.Title,target.Title);
            if(string.IsNullOrWhiteSpace(target.Metadata.Artist))target.Metadata.Artist=First(embedded.Artist,target.Artist);
            if(string.IsNullOrWhiteSpace(target.Metadata.Album))target.Metadata.Album=First(embedded.Album,target.Album);
            if(string.IsNullOrWhiteSpace(target.Metadata.AlbumArtist))target.Metadata.AlbumArtist=embedded.AlbumArtist;
            target.Metadata.Year??=embedded.Year;if(string.IsNullOrWhiteSpace(target.Metadata.Genre))target.Metadata.Genre=embedded.Genre;
            if(string.IsNullOrWhiteSpace(target.Metadata.Composer))target.Metadata.Composer=embedded.Composer;target.Metadata.Track??=embedded.Track;target.Metadata.TrackTotal??=embedded.TrackTotal;
            target.Metadata.Disc??=embedded.Disc;target.Metadata.DiscTotal??=embedded.DiscTotal;if(string.IsNullOrWhiteSpace(target.Metadata.Comment))target.Metadata.Comment=embedded.Comment;
            if(string.IsNullOrWhiteSpace(target.Metadata.Source))target.Metadata.Source=string.IsNullOrWhiteSpace(embedded.Source)?"Inspo details":embedded.Source;
        }
        catch{}
        string ext=Path.GetExtension(name).ToLowerInvariant(),relative=$"inspo/{target.Id}/audio{ext}",destination=PathFor(relative),partial=destination+"."+Guid.NewGuid().ToString("N")+".partial",replacement=destination+"."+Guid.NewGuid().ToString("N")+".previous";
        string previous=target.AudioFile;bool installed=false;Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            File.Copy(source,partial,false);if(File.Exists(destination))File.Move(destination,replacement,false);File.Move(partial,destination,false);installed=true;
            target.StemSets=[];
            var waveform=audio.Waveform(1800);
            target.AudioFile=relative;target.AudioMime=mime;target.AudioDuration=audio.Duration;target.AudioUpdated=DateTime.UtcNow;target.AudioPeaks=[..waveform.Peaks];target.AudioSpectrum=waveform.Spectrum;
            target.Loops=target.Loops.Where(x=>x.Start>=0&&x.End>x.Start+.05&&x.End<=audio.Duration+.001).ToList();
            if(added)Data.Inspirations.Insert(0,target);Save();RemoveStemFiles(target);
            try{File.Delete(replacement);}catch{}
            if(!string.IsNullOrWhiteSpace(previous)&&!previous.Equals(relative,StringComparison.OrdinalIgnoreCase))try{File.Delete(PathFor(previous));}catch{}
            return target;
        }
        catch
        {
            if(added)Data.Inspirations.Remove(target);else if(previousState!=null){int index=Data.Inspirations.IndexOf(target);if(index>=0)Data.Inspirations[index]=previousState;}
            try{if(installed)File.Delete(destination);if(File.Exists(replacement))File.Move(replacement,destination,true);File.Delete(partial);}catch{}
            throw;
        }
    }
    public void RemoveInspirationAudio(InspirationSong song)
    {
        string previous=song.AudioFile;song.StemSets=[];song.AudioFile="";song.AudioMime="";song.AudioDuration=0;song.AudioUpdated=DateTime.UtcNow;song.AudioPeaks=[];song.AudioSpectrum="";song.Loops=[];Save();RemoveStemFiles(song);
        if(!string.IsNullOrWhiteSpace(previous))try{File.Delete(PathFor(previous));}catch{}
    }
    void RemoveStemFiles(InspirationSong song)
    {
        try{var folder=PathFor($"inspo/{song.Id}/stems");if(Directory.Exists(folder))Directory.Delete(folder,true);}catch{}
    }
    static string First(params string?[] values)=>values.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))?.Trim()??"";
}

public readonly record struct InspirationAudioTags(string Title,string Artist,string Album,int? Year);
public static class InspirationAudioMetadata
{
    public static InspirationAudioTags Read(string path)
    {
        if(!Path.GetExtension(path).Equals(".mp3",StringComparison.OrdinalIgnoreCase))return new("","","",null);
        try
        {
            using var stream=File.OpenRead(path);Span<byte> header=stackalloc byte[10];
            if(stream.Read(header)!=10||header[0]!=(byte)'I'||header[1]!=(byte)'D'||header[2]!=(byte)'3')return new("","","",null);
            int version=header[3],size=Sync(header[6..10]);if(version is <2 or >4||size<=0||size>16*1024*1024)return new("","","",null);
            byte[] data=new byte[size];stream.ReadExactly(data);int offset=0;string title="",artist="",album="",year="";
            while(offset+(version==2?6:10)<=data.Length)
            {
                int idLength=version==2?3:4,sizeLength=version==2?3:4;var id=Encoding.ASCII.GetString(data,offset,idLength);
                if(id.All(x=>x=='\0'))break;
                int frameSize=version switch{2=>(data[offset+3]<<16)|(data[offset+4]<<8)|data[offset+5],4=>Sync(data.AsSpan(offset+4,4)),_=>BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset+4,4))};
                int body=offset+idLength+sizeLength+(version==2?0:2);if(frameSize<=0||body+frameSize>data.Length)break;
                string text=id switch{"TIT2" or "TT2"=>Text(data.AsSpan(body,frameSize)),"TPE1" or "TP1"=>Text(data.AsSpan(body,frameSize)),"TALB" or "TAL"=>Text(data.AsSpan(body,frameSize)),"TYER" or "TYE" or "TDRC"=>Text(data.AsSpan(body,frameSize)),_=>""};
                if(id is "TIT2" or "TT2")title=text;else if(id is "TPE1" or "TP1")artist=text;else if(id is "TALB" or "TAL")album=text;else if(id is "TYER" or "TYE" or "TDRC")year=text;
                offset=body+frameSize;
            }
            int? parsed=year.Length>=4&&int.TryParse(year[..4],out int value)&&value is >=1000 and <=3000?value:null;
            return new(Clean(title),Clean(artist),Clean(album),parsed);
        }
        catch{return new("","","",null);}
    }
    static int Sync(ReadOnlySpan<byte> value){int total=0;foreach(byte next in value)total=(total<<7)|(next&0x7f);return total;}
    static string Text(ReadOnlySpan<byte> value)
    {
        if(value.Length<2)return "";int encoding=value[0];var body=value[1..];string result=encoding switch
        {
            0=>Encoding.Latin1.GetString(body),
            1=>Encoding.Unicode.GetString(body),
            2=>Encoding.BigEndianUnicode.GetString(body),
            3=>Encoding.UTF8.GetString(body),
            _=>""
        };
        return result.Split('\0')[0];
    }
    static string Clean(string value)=>value.Trim('\0',' ','\t','\r','\n').Replace("\0"," / ");
}
