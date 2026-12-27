using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using QRCoder;

namespace MusicLab;

public sealed partial class MainWindow
{
    sealed class InspoUpload(string file,string name,long expected,string? targetId=null)
    {
        public string File { get; }=file;
        public string Name { get; }=name;
        public long Expected { get; }=expected;
        public long Written { get; set; }
        public string? TargetId { get; }=targetId;
        public Stopwatch Started { get; }=Stopwatch.StartNew();
    }

    readonly Dictionary<string,InspoUpload> inspoUploads=[];
    const int InspoChunkLimit=768*1024;

    string LibraryMediaUrl(string relative)
    {
        if(string.IsNullOrWhiteSpace(relative))return "";
        return "https://media.musiclab.local/"+string.Join('/',relative.Replace('\\','/').Split('/').Select(Uri.EscapeDataString));
    }

    string VersionedLibraryMediaUrl(string relative,DateTime updated)
    {
        string url=LibraryMediaUrl(relative);
        return string.IsNullOrWhiteSpace(url)?url:$"{url}?v={updated.ToUniversalTime().Ticks}";
    }

    string VersionedLibraryMediaUrl(string relative)
    {
        string url=LibraryMediaUrl(relative);if(string.IsNullOrWhiteSpace(url))return url;
        try
        {
            var info=new FileInfo(store.PathFor(relative));
            return info.Exists?$"{url}?v={info.LastWriteTimeUtc.Ticks:x}-{info.Length:x}":url;
        }
        catch{return url;}
    }

    sealed class MediaSliceStream:Stream
    {
        readonly FileStream source;readonly long length;long remaining;
        public MediaSliceStream(FileStream source,long length){this.source=source;this.length=length;remaining=length;}
        public override bool CanRead=>true;public override bool CanSeek=>false;public override bool CanWrite=>false;public override long Length=>length;public override long Position{get=>length-remaining;set=>throw new NotSupportedException();}
        public override int Read(byte[] buffer,int offset,int count){int read=source.Read(buffer,offset,(int)Math.Min(count,remaining));remaining-=read;return read;}
        public override int Read(Span<byte> buffer){int read=source.Read(buffer[..(int)Math.Min(buffer.Length,remaining)]);remaining-=read;return read;}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){int read=await source.ReadAsync(buffer[..(int)Math.Min(buffer.Length,remaining)],token);remaining-=read;return read;}
        protected override void Dispose(bool disposing){if(disposing)source.Dispose();base.Dispose(disposing);}public override void Flush(){}public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    void ServeLibraryMedia(CoreWebView2Environment environment,CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var uri=new Uri(e.Request.Uri);string relative=Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),file=store.PathFor(relative);
            if(!File.Exists(file)){e.Response=environment.CreateWebResourceResponse(new MemoryStream(),404,"Not Found","Cache-Control: no-store");return;}
            string mime=Path.GetExtension(file).ToLowerInvariant() switch{".jpg" or ".jpeg"=>"image/jpeg",".png"=>"image/png",".webp"=>"image/webp",".gif"=>"image/gif",".mp3"=>"audio/mpeg",".wav"=>"audio/wav",".flac"=>"audio/flac",".m4a"=>"audio/mp4",".aac"=>"audio/aac",".wma"=>"audio/x-ms-wma",".aif" or ".aiff"=>"audio/aiff",_=>"application/octet-stream"};
            var info=new FileInfo(file);long start=0,end=info.Length-1;bool partial=false;string range="";try{range=e.Request.Headers.GetHeader("Range");}catch{}
            if(!string.IsNullOrWhiteSpace(range)&&range.StartsWith("bytes=",StringComparison.OrdinalIgnoreCase))
            {
                var pieces=range[6..].Split('-',2);if(pieces.Length==2&&long.TryParse(pieces[0],out var parsed)&&parsed>=0&&parsed<info.Length){start=parsed;if(pieces[1].Length>0&&long.TryParse(pieces[1],out var parsedEnd))end=Math.Min(end,parsedEnd);partial=end>=start;}
            }
            long length=end-start+1;var source=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);source.Position=start;
            string headers=$"Content-Type: {mime}\r\nContent-Length: {length}\r\nAccept-Ranges: bytes\r\nCache-Control: private, max-age=3600\r\nAccess-Control-Allow-Origin: https://musiclab.local\r\nX-Content-Type-Options: nosniff"+(partial?$"\r\nContent-Range: bytes {start}-{end}/{info.Length}":"");
            e.Response=environment.CreateWebResourceResponse(new MediaSliceStream(source,length),partial?206:200,partial?"Partial Content":"OK",headers);
        }
        catch(Exception ex){AppLog.Error("media-response",ex);e.Response=environment.CreateWebResourceResponse(new MemoryStream(),404,"Not Found","Cache-Control: no-store");}
    }

    static List<string> Tags(JsonElement args,string key,List<string>? fallback=null)
    {
        if(!args.TryGetProperty(key,out var value))return fallback??[];
        IEnumerable<string> values=value.ValueKind==JsonValueKind.Array?value.EnumerateArray().Select(x=>x.GetString()??""):(value.GetString()??"").Split(',');
        return values.Select(x=>x.Trim()).Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).Select(x=>x.Length>80?x[..80]:x).ToList();
    }

    async Task<(bool Handled,object? Result)> HandleCreativeHub(string command,JsonElement a)
    {
        switch(command)
        {
            case "inspoDetail":
            {
                var song=Inspiration(S(a,"id"));return (true,new{song.Lyrics,song.Notes,song.Loops,song.LineNotes,peaks=song.AudioPeaks,spectrum=song.AudioSpectrum,updated=song.AudioUpdated});
            }
            case "inspoCoverSearch":
            {
                var song=Inspiration(S(a,"id"));return (true,await CoverArtService.Find(song.Artist,song.Album,song.Title));
            }
            case "inspoCoverSet":
            {
                var song=Inspiration(S(a,"id"));CommitCover(song,S(a,"coverData"));return (true,null);
            }
            case "inspoAudioPick":
            {
                using var dialog=new OpenFileDialog{Filter="Practice audio|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.wma;*.aif;*.aiff",Title="Attach practice audio"};
                if(dialog.ShowDialog(this)!=DialogResult.OK)return (true,null);
                string targetId=S(a,"id");var target=string.IsNullOrWhiteSpace(targetId)?null:Inspiration(targetId);
                engine?.Stop();Post(new{type="busy",message=target==null?"Creating inspiration from audio…":"Attaching practice audio…"});
                var song=await Task.Run(()=>store.ImportInspirationAudio(dialog.FileName,target));return (true,new{song.Id});
            }
            case "inspoUploadBegin":
            {
                string name=Path.GetFileName(S(a,"name"));long size=(long)Math.Max(0,N(a,"size"));string targetId=S(a,"targetId");
                if(!LibraryStore.InspirationAudioType(name,out _))throw new InvalidDataException("Use MP3, WAV, FLAC, M4A, AAC, WMA or AIFF audio.");
                if(size<=0||size>2L*1024*1024*1024)throw new InvalidDataException("Choose a non-empty audio file under 2 GB.");
                if(!string.IsNullOrWhiteSpace(targetId))_=Inspiration(targetId);
                string uploadId=Guid.NewGuid().ToString("N"),folder=Path.Combine(store.Root,"inspo","incoming");Directory.CreateDirectory(folder);
                string file=Path.Combine(folder,uploadId+Path.GetExtension(name)+".partial");inspoUploads[uploadId]=new InspoUpload(file,name,size,string.IsNullOrWhiteSpace(targetId)?null:targetId);
                return (true,new{id=uploadId,chunkLimit=InspoChunkLimit});
            }
            case "inspoUploadChunk":
            {
                string uploadId=S(a,"id");if(!inspoUploads.TryGetValue(uploadId,out var upload))throw new InvalidOperationException("That audio drop expired. Drop it again.");
                byte[] data;try{data=Convert.FromBase64String(S(a,"data"));}catch{throw new InvalidDataException("An audio file chunk was damaged.");}
                if(data.Length==0||data.Length>InspoChunkLimit||upload.Written+data.Length>upload.Expected)throw new InvalidDataException("That audio upload was invalid.");
                await using(var stream=new FileStream(upload.File,FileMode.Append,FileAccess.Write,FileShare.None,65536,true))await stream.WriteAsync(data);
                upload.Written+=data.Length;return (true,new{upload.Written,upload.Expected});
            }
            case "inspoUploadFinish":
            {
                string uploadId=S(a,"id");if(!inspoUploads.Remove(uploadId,out var upload))throw new InvalidOperationException("That audio drop expired. Drop it again.");
                if(upload.Written!=upload.Expected){try{File.Delete(upload.File);}catch{}throw new InvalidDataException("The audio file did not finish copying. Drop it again.");}
                string complete=upload.File[..^8];File.Move(upload.File,complete,true);AppLog.Transfer("inspo-upload",upload.Expected,upload.Started.Elapsed);
                try{var song=await Task.Run(()=>store.ImportInspirationAudio(complete,upload.TargetId==null?null:Inspiration(upload.TargetId),upload.Name));return (true,new{song.Id});}
                finally{try{File.Delete(complete);}catch{}}
            }
            case "inspoUploadCancel":
                if(inspoUploads.Remove(S(a,"id"),out var abandoned))try{File.Delete(abandoned.File);}catch{}return (true,null);
            case "inspoAudioRemove":store.RemoveInspirationAudio(Inspiration(S(a,"id")));return (true,null);
            case "inspoLoopSave":
            {
                var song=Inspiration(S(a,"id"));if(string.IsNullOrWhiteSpace(song.AudioFile))throw new InvalidOperationException("Attach audio before saving a practice loop.");
                double start=Math.Clamp(N(a,"start"),0,song.AudioDuration),end=Math.Clamp(N(a,"end"),0,song.AudioDuration);if(end<=start+.05)throw new InvalidDataException("Drag across the waveform to select a longer loop.");
                string loopId=S(a,"loopId"),name=Clean(S(a,"name"),100,$"Loop {song.Loops.Count+1:00}");var loop=song.Loops.Find(x=>x.Id==loopId);
                if(loop==null){loop=new InspirationLoop();song.Loops.Add(loop);}loop.Name=name;loop.Start=start;loop.End=end;store.Save();return (true,new{loop.Id});
            }
            case "inspoLoopDelete":
            {
                var song=Inspiration(S(a,"id"));song.Loops.RemoveAll(x=>x.Id==S(a,"loopId"));store.Save();return (true,null);
            }
            case "inspoLineUpdate":
            {
                var song=Inspiration(S(a,"id"));int line=(int)N(a,"line",-1),lineCount=song.Lyrics.Replace("\r\n","\n").Replace('\r','\n').Split('\n').Length;if(line<0||line>=lineCount)throw new InvalidDataException("That lyric line no longer exists.");
                int count=(int)N(a,"syllables");string note=Clean(S(a,"note"),2000,"");var item=song.LineNotes.Find(x=>x.Line==line);
                if((count is <1 or >20)&&string.IsNullOrWhiteSpace(note)){if(item!=null)song.LineNotes.Remove(item);}
                else{item??=new InspirationLineNote{Line=line};if(!song.LineNotes.Contains(item))song.LineNotes.Add(item);item.Syllables=count is >=1 and <=20?count:null;item.Note=note;}
                store.Save();return (true,null);
            }
            case "inspoNotesUpdate":
            {
                var song=Inspiration(S(a,"id"));song.Notes=Clean(S(a,"notes"),50000,"");store.Save();return (true,null);
            }
            case "inspoLoopShare":
                return (true,await ShareInspirationLoop(Inspiration(S(a,"id")),N(a,"start"),N(a,"end"),S(a,"name")));
            case "inspoStemInstall":
            {
                await stemEngine.Install(message=>Post(new{type="stemProgress",message}));return (true,new{installed=true});
            }
            case "inspoStemSeparate":
            {
                var song=Inspiration(S(a,"id"));string stemMode=S(a,"mode")=="detailed"?"detailed":"clean";
                await stemEngine.Separate(store,song,stemMode,message=>Post(new{type="stemProgress",message}));return (true,new{mode=stemMode});
            }
            case "inspoStemMixUpdate":
            {
                var song=Inspiration(S(a,"id"));var set=StemSet(song,S(a,"setId"));set.MasterGain=Math.Clamp(N(a,"masterGain",set.MasterGain),0,2);
                if(a.TryGetProperty("stems",out var stemValues)&&stemValues.ValueKind==JsonValueKind.Array)foreach(var value in stemValues.EnumerateArray())if(set.Stems.Find(x=>x.Name==S(value,"name")) is { } stem){stem.Gain=Math.Clamp(N(value,"gain",stem.Gain),0,2);stem.Muted=B(value,"muted",stem.Muted);stem.Solo=B(value,"solo",stem.Solo);}
                store.Save();return (true,null);
            }
            case "inspoStemDelete":
            {
                var song=Inspiration(S(a,"id"));var set=StemSet(song,S(a,"setId"));song.StemSets.Remove(set);store.Save();try{var folder=store.PathFor($"inspo/{song.Id}/stems/{set.Mode}");if(Directory.Exists(folder))Directory.Delete(folder,true);}catch{}return (true,null);
            }
            case "inspoStemExport":
            {
                var song=Inspiration(S(a,"id"));var set=StemSet(song,S(a,"setId"));string only=S(a,"only");double start=N(a,"start",0),end=N(a,"end",song.AudioDuration);string label=string.IsNullOrWhiteSpace(only)?"custom mix":only;
                using var dialog=new SaveFileDialog{Filter="MP3 audio|*.mp3|WAV audio|*.wav",DefaultExt="mp3",AddExtension=true,FileName=SafeExportName($"{song.Artist} - {song.Title} - {label}")};if(dialog.ShowDialog(this)!=DialogResult.OK)return (true,null);
                Post(new{type="stemProgress",message="Exporting stem mix…"});await Task.Run(()=>ExportStemMix(song,set,start,end,string.IsNullOrWhiteSpace(only)?null:only,dialog.FileName));return (true,new{saved=true});
            }
            case "inspoStemShare":
            {
                var song=Inspiration(S(a,"id"));var set=StemSet(song,S(a,"setId"));string only=S(a,"only");return (true,await ShareStemMix(song,set,N(a,"start",0),N(a,"end",song.AudioDuration),string.IsNullOrWhiteSpace(only)?null:only));
            }
            case "inspoSave":
            {
                string id=S(a,"id");var song=store.Data.Inspirations.Find(x=>x.Id==id);if(song==null){song=new InspirationSong();store.Data.Inspirations.Insert(0,song);}
                song.Artist=Clean(S(a,"artist",song.Artist),200,"Unknown artist");song.FeaturedArtists=Clean(S(a,"featuredArtists",song.FeaturedArtists),300,"");song.Title=Clean(S(a,"title",song.Title),300,"Untitled song");song.Album=Clean(S(a,"album",song.Album),300,"");
                int year=(int)N(a,"year",song.Year??0);song.Year=year is >=1000 and <=3000?year:null;song.Producer=Clean(S(a,"producer",song.Producer),300,"");song.Lyrics=Clean(S(a,"lyrics",song.Lyrics),250000,"");song.Notes=Clean(S(a,"notes",song.Notes),50000,"");song.Tags=Tags(a,"tags",song.Tags);song.Favourite=B(a,"favourite",song.Favourite);
                if(a.TryGetProperty("coverData",out var cover)&&cover.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(cover.GetString()))CommitCover(song,cover.GetString()!);else store.Save();
                return (true,new{song.Id});
            }
            case "inspoDelete":
            {
                var song=store.Data.Inspirations.Find(x=>x.Id==S(a,"id"))??throw new InvalidDataException("Inspiration not found.");store.DeleteInspiration(song);return (true,null);
            }
            default:return (false,null);
        }
    }

    InspirationSong Inspiration(string id)=>store.Data.Inspirations.Find(x=>x.Id==id)??throw new InvalidDataException("Inspiration not found.");
    static InspirationStemSet StemSet(InspirationSong song,string id)=>song.StemSets.Find(x=>x.Id==id)??throw new InvalidDataException("That stem cache is no longer available.");
    static string SafeExportName(string value)=>string.Concat(value.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim();
    static string Clean(string value,int max,string fallback){value=value.Trim();if(value.Length>max)value=value[..max];return string.IsNullOrWhiteSpace(value)?fallback:value;}

    void CommitCover(InspirationSong song,string dataUrl)
    {
        string previous=song.CoverFile,newCover="";
        try{newCover=SaveCover(song,dataUrl);store.Save();}
        catch{if(!string.IsNullOrWhiteSpace(newCover)){song.CoverFile=previous;try{File.Delete(store.PathFor(newCover));}catch{}}throw;}
        if(!string.IsNullOrWhiteSpace(previous)&&!previous.Equals(newCover,StringComparison.OrdinalIgnoreCase))try{File.Delete(store.PathFor(previous));}catch{}
    }

    string SaveCover(InspirationSong song,string dataUrl)
    {
        int comma=dataUrl.IndexOf(',');if(comma<0||!dataUrl.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Use a JPG or PNG cover image.");
        string header=dataUrl[..comma];string ext=header.Contains("png",StringComparison.OrdinalIgnoreCase)?".png":header.Contains("jpeg",StringComparison.OrdinalIgnoreCase)||header.Contains("jpg",StringComparison.OrdinalIgnoreCase)?".jpg":throw new InvalidDataException("Use a JPG or PNG cover image.");
        byte[] bytes;try{bytes=Convert.FromBase64String(dataUrl[(comma+1)..]);}catch{throw new InvalidDataException("That cover image could not be read.");}
        if(bytes.Length is 0 or >20*1024*1024)throw new InvalidDataException("Keep cover art under 20 MB.");
        try{using var stream=new MemoryStream(bytes);using var image=Image.FromStream(stream);if(image.Width<32||image.Height<32)throw new InvalidDataException("Choose cover art at least 32 × 32 pixels.");}
        catch(InvalidDataException){throw;}catch{throw new InvalidDataException("That cover image could not be read.");}
        // A new path for every revision avoids WebView's cached image response and
        // leaves the currently saved cover intact until the metadata commit succeeds.
        string relative=$"inspo/{song.Id}/cover-{Guid.NewGuid():N}{ext}",destination=store.PathFor(relative);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);File.WriteAllBytes(destination,bytes);
        song.CoverFile=relative;return relative;
    }

    async Task<object> ShareInspirationLoop(InspirationSong song,double requestedStart,double requestedEnd,string requestedName)
    {
        if(string.IsNullOrWhiteSpace(song.AudioFile))throw new InvalidOperationException("Attach audio before sending a practice loop.");
        string source=store.PathFor(song.AudioFile);if(!File.Exists(source))throw new FileNotFoundException("That inspiration audio file is missing.",source);
        double start=Math.Clamp(requestedStart,0,song.AudioDuration),end=Math.Clamp(requestedEnd,0,song.AudioDuration);if(end<=start+.05)throw new InvalidDataException("Select a longer section of the waveform first.");
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Shares");Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,Guid.NewGuid().ToString("N")+".mp3"),loopName=Clean(requestedName,100,"Practice loop");
        try
        {
            await Task.Run(()=>
            {
                var audio=AudioData.Load(source);int from=Math.Clamp((int)Math.Floor(start*audio.Rate),0,audio.Samples.Length/audio.Channels),to=Math.Clamp((int)Math.Ceiling(end*audio.Rate),from+1,audio.Samples.Length/audio.Channels);
                var samples=new float[(to-from)*audio.Channels];Array.Copy(audio.Samples,from*audio.Channels,samples,0,samples.Length);
                var clip=new AudioData(samples,audio.Rate,audio.Channels);var mix=new MixSnapshot(clip,1,[],1);double peak=Peak(mix),scale=peak>.98?.98/peak:1;EncodeMp3(mix,file,scale);
            });
            string safe=string.Concat($"{song.Artist} - {song.Title} - {loopName}".Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim()+".mp3";
            PhoneShareServer? next=null;
            try
            {
                next=new PhoneShareServer(file,safe,value=>PhoneShareStatus(next,value));
                byte[] qr=PngByteQRCodeHelper.GetQRCode(next.Url,QRCodeGenerator.ECCLevel.Q,12);var previous=phoneShare;phoneShare=next;previous?.Dispose();
                return new{url=next.Url,qr="data:image/png;base64,"+Convert.ToBase64String(qr),alternatives=next.Urls.Skip(1).ToArray(),expiresMinutes=15,name=safe,loop=true};
            }
            catch{next?.Dispose();throw;}
        }
        catch{try{File.Delete(file);}catch{}throw;}
    }

    void ExportStemMix(InspirationSong song,InspirationStemSet set,double start,double end,string? only,string path)
    {
        if(end<=start+.05){start=0;end=song.AudioDuration;}var audio=StemMixing.Render(store,song,set,start,end,only);float peak=audio.Samples.Select(Math.Abs).DefaultIfEmpty().Max();if(peak>.98f){float scale=.98f/peak;for(int i=0;i<audio.Samples.Length;i++)audio.Samples[i]*=scale;}string partial=path+"."+Guid.NewGuid().ToString("N")+".partial"+Path.GetExtension(path);
        try{if(Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase))StemMixing.WriteWav(audio,partial);else EncodeMp3(new MixSnapshot(audio,1,[],1),partial);File.Move(partial,path,true);}finally{try{File.Delete(partial);}catch{}}
    }
    async Task<object> ShareStemMix(InspirationSong song,InspirationStemSet set,double start,double end,string? only)
    {
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Shares");Directory.CreateDirectory(folder);string file=Path.Combine(folder,Guid.NewGuid().ToString("N")+".mp3"),label=only??"custom stem mix";
        try
        {
            await Task.Run(()=>ExportStemMix(song,set,start,end,only,file));string name=SafeExportName($"{song.Artist} - {song.Title} - {label}")+".mp3";PhoneShareServer? next=null;
            try{next=new PhoneShareServer(file,name,value=>PhoneShareStatus(next,value));byte[] qr=PngByteQRCodeHelper.GetQRCode(next.Url,QRCodeGenerator.ECCLevel.Q,12);var previous=phoneShare;phoneShare=next;previous?.Dispose();return new{url=next.Url,qr="data:image/png;base64,"+Convert.ToBase64String(qr),alternatives=next.Urls.Skip(1).ToArray(),expiresMinutes=15,name,loop=end>start+.05&&end-start<song.AudioDuration-.05};}catch{next?.Dispose();throw;}
        }
        catch{try{File.Delete(file);}catch{}throw;}
    }

    void CancelInspoUploads()
    {
        foreach(var upload in inspoUploads.Values)try{File.Delete(upload.File);}catch{}
        inspoUploads.Clear();
    }
}
