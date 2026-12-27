using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    sealed record MetadataUndoItem(string Kind,string Id,string ModelJson,string AudioFile,string BackupFile,string NewCover);
    List<MetadataUndoItem>? metadataUndo;

    LibraryTrackMetadata ProjectMetadata(Project project,bool readTags=false)
    {
        project.Metadata??=new();var m=project.Metadata;
        if(readTags&&(string.IsNullOrWhiteSpace(m.Source)||m.Source=="Filename")&&File.Exists(store.PathFor(project.BeatFile)))
        {
            var embedded=TryReadTags(store.PathFor(project.BeatFile));if(!string.IsNullOrWhiteSpace(embedded.Title)){string cover=m.CoverFile;var tags=m.Tags;project.Metadata=embedded;m=project.Metadata;m.CoverFile=cover;m.Tags=tags;}
        }
        if(string.IsNullOrWhiteSpace(m.Title))
        {
            var bits=project.Name.Split(" - ",2,StringSplitOptions.TrimEntries);if(bits.Length==2){m.Artist=bits[0];m.Title=bits[1];}else m.Title=project.Name;
        }
        if(string.IsNullOrWhiteSpace(m.Artist))m.Artist="First Draft";if(string.IsNullOrWhiteSpace(m.Album))m.Album="My songs";
        if(string.IsNullOrWhiteSpace(m.Source))m.Source="Filename";return m;
    }

    LibraryTrackMetadata InspirationMetadata(InspirationSong song,bool readTags=false)
    {
        song.Metadata??=new();var m=song.Metadata;
        if(readTags&&(string.IsNullOrWhiteSpace(m.Source)||m.Source=="Inspo details")&&!string.IsNullOrWhiteSpace(song.AudioFile)&&File.Exists(store.PathFor(song.AudioFile)))MergeMissing(m,TryReadTags(store.PathFor(song.AudioFile)));
        if(string.IsNullOrWhiteSpace(m.Title))m.Title=song.Title;if(string.IsNullOrWhiteSpace(m.Artist))m.Artist=song.Artist;
        if(string.IsNullOrWhiteSpace(m.FeaturedArtists))m.FeaturedArtists=song.FeaturedArtists;
        if(string.IsNullOrWhiteSpace(m.Album))m.Album=song.Album;if(m.Year==null)m.Year=song.Year;if(string.IsNullOrWhiteSpace(m.Producer))m.Producer=song.Producer;
        if(m.Tags.Count==0)m.Tags=[..song.Tags];if(string.IsNullOrWhiteSpace(m.CoverFile))m.CoverFile=song.CoverFile;
        if(string.IsNullOrWhiteSpace(m.Source))m.Source="Inspo details";return m;
    }

    static LibraryTrackMetadata TryReadTags(string path){try{return AudioMetadataService.Read(path);}catch{return new();}}
    static void MergeMissing(LibraryTrackMetadata target,LibraryTrackMetadata source)
    {
        if(string.IsNullOrWhiteSpace(target.Title))target.Title=source.Title;if(string.IsNullOrWhiteSpace(target.Artist))target.Artist=source.Artist;
        if(string.IsNullOrWhiteSpace(target.Album))target.Album=source.Album;if(string.IsNullOrWhiteSpace(target.AlbumArtist))target.AlbumArtist=source.AlbumArtist;
        target.Year??=source.Year;if(string.IsNullOrWhiteSpace(target.Genre))target.Genre=source.Genre;if(string.IsNullOrWhiteSpace(target.Composer))target.Composer=source.Composer;
        target.Track??=source.Track;target.TrackTotal??=source.TrackTotal;target.Disc??=source.Disc;target.DiscTotal??=source.DiscTotal;
        if(string.IsNullOrWhiteSpace(target.Comment))target.Comment=source.Comment;if(!string.IsNullOrWhiteSpace(source.Source))target.Source=source.Source;
    }

    object ProjectLibraryState(Project p,IReadOnlyDictionary<string,Writing>? notes)
    {
        var m=ProjectMetadata(p);return new{p.Id,p.Name,p.WritingId,library=notes==null?null:LibrarySummary(p,notes),lyricTakes=mode is "record" or "write"?p.Takes.Where(t=>!t.Deleted).Select(t=>new{t.Id,t.Name,t.AssignedWritingId,t.RecordedBpm}):null,p.Duration,p.Bpm,key=p.Analysis?.Key,takes=p.Takes.Count(t=>!t.Deleted),included=p.Takes.Count(t=>t.Included&&!t.Deleted),audioUrl=LibraryMediaUrl(p.BeatFile),metadata=MetadataState(m,p.BeatFile)};
    }
    object InspirationLibraryState(InspirationSong x)
    {
        var m=InspirationMetadata(x);return new{x.Id,hasLyrics=!string.IsNullOrWhiteSpace(x.Lyrics),x.Artist,x.FeaturedArtists,x.Title,x.Album,x.Year,x.Producer,x.Tags,x.Favourite,x.AudioDuration,x.AudioUpdated,x.Created,detailVersion=InspirationDetailVersion(x),coverUrl=VersionedLibraryMediaUrl(m.CoverFile),audioUrl=VersionedLibraryMediaUrl(x.AudioFile,x.AudioUpdated),stemSets=x.StemSets.Select(set=>new{set.Id,set.Mode,set.Model,set.MasterGain,set.Created,stems=set.Stems.Select(stem=>new{stem.Name,stem.Size,stem.Duration,stem.Gain,stem.Muted,stem.Solo,url=LibraryMediaUrl(stem.File)})}),metadata=MetadataState(m,x.AudioFile)};
    }
    object MetadataState(LibraryTrackMetadata m,string audioFile)=>new{m.Title,m.Artist,m.FeaturedArtists,m.Album,m.AlbumArtist,m.Year,m.Genre,m.Composer,m.Producer,m.Track,m.TrackTotal,m.Disc,m.DiscTotal,m.Isrc,m.Comment,m.Tags,m.Source,m.Updated,coverUrl=VersionedLibraryMediaUrl(m.CoverFile),embeddedWritable=!string.IsNullOrWhiteSpace(audioFile)&&AudioMetadataService.CanWrite(audioFile)};

    async Task<(bool Handled,object? Result)> HandleLibraryMetadata(string command,JsonElement a)
    {
        switch(command)
        {
            case "libraryWaves":return (true,LibraryWaves(a));
            case "libraryLyrics":return (true,LibraryLyrics(a));
            case "libraryMetadataDetail":
            {
                var entry=GetMetadataEntry(S(a,"kind"),S(a,"id"),true);store.Save();return (true,MetadataState(entry.Metadata,entry.AudioFile));
            }
            case "libraryMetadataSearch":
                return (true,await MetadataLookupService.Find(S(a,"artist"),S(a,"title"),S(a,"album")));
            case "libraryCoverSearch":
                return (true,await CoverArtService.Find(S(a,"artist"),S(a,"album"),S(a,"title")));
            case "libraryCoverChoose":
            {
                using var dialog=new OpenFileDialog{Filter="Cover images|*.jpg;*.jpeg;*.png",Title="Choose album cover"};if(dialog.ShowDialog(this)!=DialogResult.OK)return (true,null);
                byte[] bytes=await File.ReadAllBytesAsync(dialog.FileName);if(bytes.Length>4_000_000)throw new InvalidDataException("Choose a JPG or PNG cover under 4 MB.");string mime=Path.GetExtension(dialog.FileName).Equals(".png",StringComparison.OrdinalIgnoreCase)?"image/png":"image/jpeg";
                return (true,$"data:{mime};base64,{Convert.ToBase64String(bytes)}");
            }
            case "libraryMetadataApply":return (true,ApplyLibraryMetadata(a));
            case "libraryMetadataUndo":return (true,UndoLibraryMetadata());
            case "libraryMetadataExport":return (true,ExportLibraryMetadata(a));
            default:return (false,null);
        }
    }

    sealed record MetadataEntry(string Kind,string Id,Project? Project,InspirationSong? Inspiration,LibraryTrackMetadata Metadata,string AudioFile);
    MetadataEntry GetMetadataEntry(string kind,string id,bool readTags=false)
    {
        if(kind=="project")
        {
            var p=store.Data.Projects.Find(x=>x.Id==id)??throw new InvalidDataException("That song is no longer in your library.");return new(kind,id,p,null,ProjectMetadata(p,readTags),p.BeatFile);
        }
        if(kind=="inspo")
        {
            var x=store.Data.Inspirations.Find(v=>v.Id==id)??throw new InvalidDataException("That reference is no longer in your library.");return new(kind,id,null,x,InspirationMetadata(x,readTags),x.AudioFile);
        }
        throw new InvalidDataException("Unknown library track type.");
    }

    object ApplyLibraryMetadata(JsonElement a)
    {
        if(!a.TryGetProperty("updates",out var updates)||updates.ValueKind!=JsonValueKind.Array||updates.GetArrayLength()==0)throw new InvalidDataException("Choose at least one track to update.");
        engine?.Stop();cache.Clear();CleanupMetadataUndo();var undoItems=new List<MetadataUndoItem>();var changed=new List<MetadataEntry>();var warnings=new List<string>();
        try
        {
            foreach(var update in updates.EnumerateArray())
            {
                var entry=GetMetadataEntry(S(update,"kind"),S(update,"id"),true);string model=entry.Kind=="project"?Json.Encode(entry.Project!):Json.Encode(entry.Inspiration!);
                string backup="";bool embed=B(a,"embed",true)&&!string.IsNullOrWhiteSpace(entry.AudioFile)&&AudioMetadataService.CanWrite(entry.AudioFile);
                if(B(a,"embed",true)&&!string.IsNullOrWhiteSpace(entry.AudioFile)&&!embed)warnings.Add($"{entry.Metadata.Title}: saved in First Draft; embedded writing is disabled for {Path.GetExtension(entry.AudioFile).ToUpperInvariant()} safety.");
                if(embed)
                {
                    string source=store.PathFor(entry.AudioFile),folder=store.PathFor("metadata-undo");Directory.CreateDirectory(folder);backup=Path.Combine(folder,Guid.NewGuid().ToString("N")+Path.GetExtension(source));File.Copy(source,backup,true);
                }
                string oldCover=entry.Metadata.CoverFile;ApplyFields(entry.Metadata,update.GetProperty("fields"));entry.Metadata.Updated=DateTime.UtcNow;
                string coverData=S(update,"coverData");if(!string.IsNullOrWhiteSpace(coverData))entry.Metadata.CoverFile=SaveLibraryCover(entry,coverData);
                SyncLegacy(entry);undoItems.Add(new(entry.Kind,entry.Id,model,entry.AudioFile,backup,entry.Metadata.CoverFile==oldCover?"":entry.Metadata.CoverFile));if(embed)
                {
                    string path=store.PathFor(entry.AudioFile);double before=entry.Kind=="project"?entry.Project!.Duration:entry.Inspiration!.AudioDuration;
                    AudioMetadataService.Write(path,entry.Metadata,coverData);var decoded=AudioData.Load(path);if(decoded.Duration<.05||before>0&&Math.Abs(decoded.Duration-before)>Math.Max(1,before*.02))throw new InvalidDataException("The tagged audio did not validate, so the change was rolled back.");
                }
                changed.Add(entry);
            }
            store.Save();metadataUndo=undoItems;return new{changed=changed.Count,warnings=warnings.Distinct().ToArray(),undo=true};
        }
        catch
        {
            foreach(var item in undoItems)RestoreUndoItem(item);store.Save();cache.Clear();throw;
        }
    }

    object UndoLibraryMetadata()
    {
        if(metadataUndo is not { Count:>0 })throw new InvalidOperationException("There is no metadata change to undo.");engine?.Stop();cache.Clear();foreach(var item in metadataUndo)RestoreUndoItem(item);store.Save();int count=metadataUndo.Count;CleanupMetadataUndo();return new{changed=count};
    }

    void RestoreUndoItem(MetadataUndoItem item)
    {
        if(!string.IsNullOrWhiteSpace(item.BackupFile)&&File.Exists(item.BackupFile)&&!string.IsNullOrWhiteSpace(item.AudioFile))File.Copy(item.BackupFile,store.PathFor(item.AudioFile),true);
        if(item.Kind=="project")
        {
            int index=store.Data.Projects.FindIndex(x=>x.Id==item.Id);if(index>=0)store.Data.Projects[index]=Json.Decode<Project>(item.ModelJson);
        }
        else
        {
            int index=store.Data.Inspirations.FindIndex(x=>x.Id==item.Id);if(index>=0)store.Data.Inspirations[index]=Json.Decode<InspirationSong>(item.ModelJson);
        }
        if(!string.IsNullOrWhiteSpace(item.NewCover))try{File.Delete(store.PathFor(item.NewCover));}catch{}
    }
    void CleanupMetadataUndo(){if(metadataUndo==null)return;foreach(var x in metadataUndo)if(!string.IsNullOrWhiteSpace(x.BackupFile))try{File.Delete(x.BackupFile);}catch{}metadataUndo=null;}

    static void ApplyFields(LibraryTrackMetadata m,JsonElement fields)
    {
        foreach(var property in fields.EnumerateObject())switch(property.Name)
        {
            case "title":m.Title=MetaText(property.Value,300);break;case "artist":m.Artist=MetaText(property.Value,200);break;case "featuredArtists":m.FeaturedArtists=MetaText(property.Value,300);break;case "album":m.Album=MetaText(property.Value,300);break;
            case "albumArtist":m.AlbumArtist=MetaText(property.Value,200);break;case "year":m.Year=MetaInt(property.Value,1000,3000);break;case "genre":m.Genre=MetaText(property.Value,120);break;
            case "composer":m.Composer=MetaText(property.Value,300);break;case "producer":m.Producer=MetaText(property.Value,300);break;case "track":m.Track=MetaUInt(property.Value);break;
            case "trackTotal":m.TrackTotal=MetaUInt(property.Value);break;case "disc":m.Disc=MetaUInt(property.Value);break;case "discTotal":m.DiscTotal=MetaUInt(property.Value);break;
            case "isrc":m.Isrc=MetaText(property.Value,40);break;case "comment":m.Comment=MetaText(property.Value,2000);break;case "tags":m.Tags=property.Value.ValueKind==JsonValueKind.Array?property.Value.EnumerateArray().Select(x=>MetaText(x,80)).Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList():[];break;
            case "source":m.Source=MetaText(property.Value,100);break;
        }
    }
    static string MetaText(JsonElement value,int max){string text=value.ValueKind==JsonValueKind.String?value.GetString()??"":"";return new string(text.Where(x=>!char.IsControl(x)||x is '\n' or '\t').Take(max).ToArray()).Trim();}
    static int? MetaInt(JsonElement value,int min,int max)=>value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int n)&&n>=min&&n<=max?n:null;
    static uint? MetaUInt(JsonElement value)=>value.ValueKind==JsonValueKind.Number&&value.TryGetUInt32(out uint n)&&n>0?n:null;

    void SyncLegacy(MetadataEntry entry)
    {
        var m=entry.Metadata;if(entry.Project!=null)entry.Project.Name=string.IsNullOrWhiteSpace(m.Artist)||m.Artist=="First Draft"?m.Title:$"{m.Artist} - {m.Title}";
        if(entry.Inspiration is { } x){x.Title=m.Title;x.Artist=m.Artist;x.FeaturedArtists=m.FeaturedArtists;x.Album=m.Album;x.Year=m.Year;x.Producer=m.Producer;x.Tags=[..m.Tags];x.CoverFile=m.CoverFile;}
    }

    string SaveLibraryCover(MetadataEntry entry,string dataUrl)
    {
        var parsed=AudioMetadataService.ParseCover(dataUrl);string ext=parsed.Mime=="image/png"?".png":".jpg";string relative=$"{(entry.Kind=="project"?"projects":"inspo")}/{entry.Id}/cover-{Guid.NewGuid():N}{ext}";string path=store.PathFor(relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,parsed.Bytes);return relative;
    }

    object ExportLibraryMetadata(JsonElement a)
    {
        if(!a.TryGetProperty("items",out var values)||values.ValueKind!=JsonValueKind.Array||values.GetArrayLength()==0)throw new InvalidDataException("Choose at least one track to export.");var entries=values.EnumerateArray().Select(v=>GetMetadataEntry(S(v,"kind"),S(v,"id"),true)).ToList();
        if(entries.Any(e=>!AudioMetadataService.CanWrite(e.AudioFile)))throw new InvalidOperationException("Tagged-copy export is not enabled for M4A/AAC yet because safe container writing cannot be guaranteed. Your metadata is still saved inside First Draft.");
        string folder;if(entries.Count==1)
        {
            var e=entries[0];string source=store.PathFor(e.AudioFile);using var save=new SaveFileDialog{Title="Export tagged audio copy",Filter=$"{Path.GetExtension(source).Trim('.').ToUpperInvariant()} audio|*{Path.GetExtension(source)}",FileName=SafeExportName($"{e.Metadata.Artist} - {e.Metadata.Title}")+Path.GetExtension(source)};if(save.ShowDialog(this)!=DialogResult.OK)return new{exported=0};folder=Path.GetDirectoryName(save.FileName)!;ExportOne(e,save.FileName);return new{exported=1,folder};
        }
        using(var choose=new FolderBrowserDialog{Description="Choose a folder for tagged audio copies",UseDescriptionForTitle=true}){if(choose.ShowDialog(this)!=DialogResult.OK)return new{exported=0};folder=choose.SelectedPath;}
        int count=0;foreach(var e in entries){string source=store.PathFor(e.AudioFile),name=SafeExportName($"{e.Metadata.Artist} - {e.Metadata.Title}")+Path.GetExtension(source);ExportOne(e,UniqueExportPath(folder,name));count++;}return new{exported=count,folder};
    }
    void ExportOne(MetadataEntry entry,string destination){string source=store.PathFor(entry.AudioFile);File.Copy(source,destination,true);AudioMetadataService.Write(destination,entry.Metadata,ReadCoverData(entry.Metadata.CoverFile));}
    string? ReadCoverData(string relative){if(string.IsNullOrWhiteSpace(relative)||!File.Exists(store.PathFor(relative)))return null;string ext=Path.GetExtension(relative).ToLowerInvariant(),mime=ext==".png"?"image/png":"image/jpeg";return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(store.PathFor(relative)))}";}
    static string UniqueExportPath(string folder,string name){string path=Path.Combine(folder,name);for(int i=2;File.Exists(path);i++)path=Path.Combine(folder,$"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");return path;}
}
