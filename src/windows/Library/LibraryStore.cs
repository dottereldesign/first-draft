using System.IO.Compression;
using NAudio.Wave;

namespace MusicLab;

public sealed partial class LibraryStore
{
    public string Root { get; }
    public LibraryData Data { get; private set; }
    public List<string> Notices { get; } = [];
    // Only the recovery path reads journals. Diagnostics use these validated
    // relative file references to distinguish a missing WAV from a live take.
    internal List<(string Journal,string Audio)> MissingJournalFiles { get; private set; }=[];
    readonly object gate = new();
    public LibraryStore(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        var db = PathFor("library.json");
        if (File.Exists(db) || File.Exists(db + ".bak"))
        {
            try { Data = ReadMetadata(db); }
            catch(Exception ex) when (ex is not NotSupportedException && File.Exists(db + ".bak"))
            {
                if(File.Exists(db))File.Copy(db, db + ".damaged-" + Guid.NewGuid().ToString("N"));
                Data = ReadMetadata(db + ".bak");
                Notices.Add("Library metadata was recovered from its previous safe save.");
            }
        }
        else Data = new();
        int loadedVersion=Data.Version,loadedWaveformColourVersion=Data.WaveformColourVersion;
        if(loadedVersion<13 && File.Exists(db)){if(!File.Exists(db+".before-v13"))File.Copy(db,db+".before-v13",false);}
        // v13 preserves community preferences, consent and activity; older apps must not overwrite them.
        Data.Version=Math.Max(13,loadedVersion);
        foreach(var writing in Data.Writings)LyricWriting.Normalize(writing);
        Directory.CreateDirectory(PathFor("inspo"));
        RecoverRecordings();
        bool spectraChanged=EnsureWaveformSpectra(loadedWaveformColourVersion<1);Data.WaveformColourVersion=1;if(loadedVersion<13||loadedWaveformColourVersion<1||spectraChanged)Save();
    }
    public string PathFor(string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||Path.IsPathRooted(relative)||relative.Contains(':')||relative.Split('/','\\').Any(p=>p is "." or ".."))
            throw new InvalidDataException("Use a relative path inside the music library.");
        var path = Path.GetFullPath(Path.Combine(Root, relative));
        if (!path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("File must stay inside the music library.");
        return path;
    }
    public static void AtomicWrite(string path,string text)=>AtomicWrite(path,stream=>
    {
        using var writer=new StreamWriter(stream,leaveOpen:true);
        writer.Write(text);
    });
    static void AtomicWrite(string path,Action<FileStream> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { write(fs);fs.Flush(true); }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
            else File.Move(temp, path);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    static LibraryData ReadMetadata(string path)
    {
        string text=File.ReadAllText(path);
        using var json=System.Text.Json.JsonDocument.Parse(text);
        var root=json.RootElement;
        if(root.ValueKind!=System.Text.Json.JsonValueKind.Object||!root.TryGetProperty("version",out _)
            ||!root.TryGetProperty("projects",out _)||!root.TryGetProperty("writings",out _)||!root.TryGetProperty("settings",out _))
            throw new InvalidDataException("This file is not a First Draft library.");
        var data=Json.Decode<LibraryData>(text);LibraryValidation.Check(data);return data;
    }
    public void Save()
    {
        lock(gate)
        {
            var saveWatch=System.Diagnostics.Stopwatch.StartNew();
            Data.Version=Math.Max(13,Data.Version);
            Data.WaveformColourVersion=1;
            foreach(var writing in Data.Writings)
                if(writing.Lines==null||writing.Lines.Count!=LyricWriting.NormalizeText(writing.Text).Split('\n').Length)LyricWriting.Normalize(writing);
            // Write UTF-8 directly instead of allocating a second multi-MB
            // UTF-16 document and transcoding it through StreamWriter.
            AtomicWrite(PathFor("library.json"),stream=>System.Text.Json.JsonSerializer.Serialize(stream,Data,Json.Options));
            StudioTrace.Timing("librarySave",saveWatch.Elapsed.TotalMilliseconds);
        }
    }
    public Project? Current => Data.Projects.Find(p => p.Id == Data.CurrentProjectId);
    internal void RenameInstrumental(Project project,string name)
    {
        name=name.Trim();
        if(name.Length is 0 or >300||name.Any(char.IsControl))
            throw new InvalidDataException("Enter a single-line name of up to 300 characters.");
        lock(gate)
        {
            if(project!=Current)throw new InvalidOperationException("The instrumental changed. Try again.");
            // Library shows the title separately from the artist. Leave the audio and its embedded tags alone.
            var metadata=project.Metadata;
            var previous=(project.Name,metadata.Title,metadata.Source,metadata.Updated);
            string prefix=metadata.Artist+" - ";
            project.Name=name;
            metadata.Title=name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?name[prefix.Length..]:name;
            if(string.IsNullOrWhiteSpace(metadata.Source)||metadata.Source=="Filename")metadata.Source="Manual";
            metadata.Updated=DateTime.UtcNow;
            try{Save();}
            catch{(project.Name,metadata.Title,metadata.Source,metadata.Updated)=previous;throw;}
        }
    }
    public string? SelectedWritingId=>Current?.WritingId??Data.ActiveWritingId??Data.Writings.FirstOrDefault()?.Id;
    public Take? SelectWriting(string id)
    {
        var note=Data.Writings.Find(w=>w.Id==id)??throw new InvalidDataException("Writing not found.");
        var owner=Current?.WritingId==id?Current:Data.Projects.Find(p=>p.Takes.Any(t=>t.DraftWritingId==id&&!t.Deleted))??Current;
        Data.ActiveWritingId=note.Id;
        if(owner!=null){Data.CurrentProjectId=owner.Id;owner.WritingId=note.Id;}
        Save();return owner?.Takes.Find(t=>t.DraftWritingId==id&&!t.Deleted);
    }
    public Project Import(string source)
    {
        var prepared=PrepareImport(source);
        CommitImport(prepared.Project,source);
        return prepared.Project;
    }
    // Analysis runs off the UI thread. It never touches the current song.
    internal static (Project Project,AudioData Audio) PrepareImport(string source,string? youtubeTitle=null,CancellationToken token=default)
    {
        var audio=AudioData.Load(source,token);
        if(audio.Duration<.05)throw new InvalidDataException("This audio file is empty.");
        token.ThrowIfCancellationRequested();
        var analysis=InstrumentalAnalyzer.Analyze(audio);
        token.ThrowIfCancellationRequested();
        var waveform=audio.WaveformRange(0,audio.Duration,1600,token);
        var p=new Project{Name=youtubeTitle??Path.GetFileNameWithoutExtension(source),Duration=audio.Duration,
            Peaks=waveform.Peaks,Spectrum=waveform.Spectrum,Bpm=analysis.Bpm,
            GridOffset=analysis.Downbeats.FirstOrDefault(),Grid=true,Analysis=analysis};
        if(youtubeTitle!=null){p.Metadata.Title=p.Name;p.Metadata.Source="YouTube";}
        else try{p.Metadata=AudioMetadataService.Read(source);}catch{}
        if(string.IsNullOrWhiteSpace(p.Metadata.Title))p.Metadata.Title=p.Name;
        if(string.IsNullOrWhiteSpace(p.Metadata.Source))p.Metadata.Source="Filename";
        p.BeatFile=$"projects/{p.Id}/beat{Path.GetExtension(source).ToLowerInvariant()}";
        return (p,audio);
    }
    internal void CommitImport(Project p,string source,bool moveTemporaryFile=false,bool select=true)
    {
        lock(gate)
        {
            if(Data.Projects.Any(existing=>existing.Id==p.Id))
                throw new InvalidOperationException("This project has already been added.");
            string beat=PathFor(p.BeatFile),folder=Path.GetDirectoryName(beat)!;
            Directory.CreateDirectory(folder);
            string? previous=Data.CurrentProjectId;
            bool written=false;
            try
            {
                if(moveTemporaryFile)File.Move(source,beat);
                else File.Copy(source,beat,false);
                written=true;
                Data.Projects.Add(p);if(select)Data.CurrentProjectId=p.Id;Save();
            }
            catch
            {
                Data.Projects.Remove(p);Data.CurrentProjectId=previous;
                if(written)File.Delete(beat);
                try{Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}
                throw;
            }
        }
    }
    public void Journal(Project project, Take take) => AtomicWrite(PathFor($"pending/{take.Id}.json"), Json.Encode(new RecordingJournal(project.Id, take)));
    public void DiscardJournal(Take take)
    {
        foreach(var suffix in new[]{".json",".json.bak"})
        {
            var path=PathFor($"pending/{take.Id}{suffix}");
            if(File.Exists(path))File.Delete(path);
        }
    }
    public void Finish(Project project,Take take)
    {
        var audio=AudioData.Load(PathFor(take.File));
        CommitTake(project,take,audio,audio.Waveform(),createDraft:true,selectDraft:false);
    }
    internal void CommitTake(Project project,Take take,AudioData audio,WaveformData waveform,bool createDraft,bool selectDraft)
    {
        if(audio.Samples.Length==0)throw new InvalidDataException("No microphone samples arrived. Check Audio devices and try a longer hold.");
        // Recovery must not reset a previously saved trim, lyric draft or mix.
        var saved=project.Takes.FirstOrDefault(t=>t.Id==take.Id);
        if(saved==null)
        {
            take.Duration=take.TrimEnd=audio.Duration;take.Peaks=waveform.Peaks;take.Spectrum=waveform.Spectrum;
            project.Takes.Insert(0,take);saved=take;
        }
        if(!saved.Deleted&&createDraft)
        {
            if(selectDraft)TakeLyrics.Select(Data,project,saved);
            else TakeLyrics.Open(Data,saved);
        }
        Save();
        DiscardJournal(take);
    }
    public Take Duplicate(Project project,Take source)
    {
        int index=project.Takes.IndexOf(source);
        if(index<0||source.Deleted)throw new InvalidOperationException("Choose a recording outside Trash to duplicate.");
        var copy=Json.Clone(source);
        copy.Id=Guid.NewGuid().ToString("N");copy.Name=TakeNames.Next(project,source);
        copy.File=$"projects/{project.Id}/takes/{copy.Id}.wav";
        string sourceClean=copy.CleanFile;if(!string.IsNullOrWhiteSpace(sourceClean)&&!File.Exists(PathFor(sourceClean))){sourceClean="";copy.UseClean=false;}copy.CleanFile=string.IsNullOrWhiteSpace(sourceClean)?"":$"projects/{project.Id}/takes/{copy.Id}-speaker-clean.wav";
        copy.Created=DateTime.UtcNow;copy.Included=false;copy.Recovered=false;
        var originalDraft=Data.Writings.Find(w=>w.Id==(source.AssignedWritingId??source.DraftWritingId));
        var draft=new Writing{Title=copy.Name+" — lyrics",Text=originalDraft?.Text??source.Words,OwnerProfileId=originalDraft?.OwnerProfileId??Data.ActiveProfileId};
        draft.Syllables=LyricWriting.Targets(draft.Text,originalDraft?.Syllables??source.WordSyllables);
        if(originalDraft!=null)draft.Lines=Json.Clone(originalDraft.Lines);
        LyricWriting.Normalize(draft);
        copy.AssignedWritingId=null;copy.DraftWritingId=draft.Id;
        // A separate file lets either copy be permanently deleted without losing the other.
        var destination=PathFor(copy.File);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(PathFor(source.File),destination,false);
        if(copy.CleanFile.Length>0)File.Copy(PathFor(sourceClean),PathFor(copy.CleanFile),false);
        project.Takes.Insert(index+1,copy);Data.Writings.Insert(0,draft);
        try{Save();}
        catch{project.Takes.Remove(copy);Data.Writings.Remove(draft);File.Delete(destination);if(copy.CleanFile.Length>0)File.Delete(PathFor(copy.CleanFile));throw;}
        return copy;
    }
    void RecoverRecordings()
    {
        var folder = PathFor("pending");
        if (!Directory.Exists(folder)) return;
        foreach(var file in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                var journal = Json.Decode<RecordingJournal>(File.ReadAllText(file));
                var project = Data.Projects.Find(p => p.Id == journal.ProjectId);
                if (project == null) continue;
                var take = journal.Take;
                var wav = PathFor(take.File);
                if(!File.Exists(wav))
                {
                    MissingJournalFiles.Add((Path.GetRelativePath(Root,file),take.File));
                    continue;
                }
                // A crash after the library commit but before journal cleanup must not reset trim or timing.
                if(project.Takes.Any(t=>t.Id==take.Id)){DiscardJournal(take);continue;}
                RepairWave(wav);
                take.Recovered = true;take.TimingWarning=true;take.Name += " · recovered";
                if(take.RecordingLoop!=null)CommitLoop(project,take,LoopTakes.Split(this,take));
                else Finish(project, take);
                Notices.Add("An interrupted take was recovered. Listen to check it; its saved song selection was preserved.");
            }
            catch(Exception e) { Notices.Add("A pending take needs recovery: " + e.Message); }
        }
    }
    public static void RepairWave(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new BinaryReader(fs, System.Text.Encoding.ASCII, true);
        using var writer = new BinaryWriter(fs, System.Text.Encoding.ASCII, true);
        if (fs.Length < 44 || fs.Length>uint.MaxValue || new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("Invalid recording header.");
        fs.Position=8;if(new string(reader.ReadChars(4))!="WAVE")throw new InvalidDataException("Invalid recording header.");
        fs.Position = 4; writer.Write((uint)(fs.Length - 8)); fs.Position = 12;
        while(fs.Position + 8 <= fs.Length)
        {
            var id = new string(reader.ReadChars(4)); var size = reader.ReadUInt32();
            if (id == "data") { fs.Position -= 4; writer.Write((uint)(fs.Length - fs.Position - 4)); fs.Flush(true); return; }
            fs.Position += size + (size % 2);
        }
        throw new InvalidDataException("Recording has no audio chunk.");
    }
    public void Backup(string destination)
    {
        Save();
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        if (Path.GetFullPath(destination).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save the backup outside the library folder.");
        try
        {
            using(var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
                foreach(var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(Root, file);
                    if (rel.EndsWith(".tmp") || rel.StartsWith("cache") || rel.StartsWith("_app"+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) continue;
                    zip.CreateEntryFromFile(file, rel.Replace('\\','/'), CompressionLevel.Fastest);
                }
            File.Move(temp, destination, true);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    public void Restore(string source)
    {
        var stage = Root + ".restore-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
        using(var zip = ZipFile.OpenRead(source))
        {
            long total = 0;
            foreach(var entry in zip.Entries)
            {
                if(Path.IsPathRooted(entry.FullName)||entry.FullName.Contains(':')||entry.FullName.Split('/','\\').Any(p=>p is "." or ".."))throw new InvalidDataException("Unsafe backup path.");
                var target = Path.GetFullPath(Path.Combine(stage, entry.FullName));
                if (!target.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe backup path.");
                total += entry.Length;
                if (total > 100L * 1024 * 1024 * 1024) throw new InvalidDataException("Backup exceeds the 100 GB restore limit.");
                if (entry.Name.Length == 0) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!); entry.ExtractToFile(target, false);
            }
        }
        if(!File.Exists(Path.Combine(stage,"library.json")))throw new InvalidDataException("Backup is missing library.json. Your library was not changed.");
        var restored = new LibraryStore(stage);
        foreach(var p in restored.Data.Projects)
        {
            if (!File.Exists(restored.PathFor(p.BeatFile))) throw new InvalidDataException("Backup is missing an instrumental.");
            if(Math.Abs(AudioData.Load(restored.PathFor(p.BeatFile)).Duration-p.Duration)>.1)throw new InvalidDataException("Backup instrumental duration does not match its saved timeline.");
            foreach(var t in p.Takes)
            {
                if (!File.Exists(restored.PathFor(t.File))) throw new InvalidDataException("Backup is missing a recording.");
                if (!string.IsNullOrWhiteSpace(t.CleanFile)&&!File.Exists(restored.PathFor(t.CleanFile))) throw new InvalidDataException("Backup is missing a Speaker Clean recording.");
                if(Math.Abs(AudioData.Load(restored.PathFor(t.File)).Duration-t.Duration)>.01)throw new InvalidDataException("Backup recording duration does not match its saved timing.");
            }
        }
        foreach(var region in restored.Data.Projects.SelectMany(p=>p.Comp.Concat(p.Takes.SelectMany(t=>t.Derivation?.Sources??[])).Concat(p.Takes.Where(t=>t.Transcript!=null).Select(t=>t.Transcript!.Source))))DerivedAudio.Load(restored,region);
        TerritoryValidation.CheckFiles(restored);
        foreach(var pad in restored.Data.Projects.SelectMany(p=>p.PhonePads))
            if(!File.Exists(restored.PathFor(pad.File))||AudioData.Load(restored.PathFor(pad.File)).Duration<=0)throw new InvalidDataException("Backup is missing a playable First Draft Pocket pad sample.");
        var previous = Root + ".before-restore-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
        Directory.Move(Root, previous);
        try { Directory.Move(stage, Root); } catch { Directory.Move(previous, Root); throw; }
        Data = restored.Data;MissingJournalFiles=restored.MissingJournalFiles;
        Notices.Add("Backup restored. Your previous library remains at " + previous);
        }
        finally { if(Directory.Exists(stage))Directory.Delete(stage,true); }
    }
    public void EmptyTrash()
    {
        var originals=Data.Projects.ToDictionary(p=>p,p=>p.Takes);
        var removed=Data.Projects.SelectMany(p=>p.Takes).Where(t=>t.Deleted).ToArray();
        foreach(var p in Data.Projects)p.Takes=p.Takes.Where(t=>!t.Deleted).ToList();
        try{Save();}catch{foreach(var (p,takes) in originals)p.Takes=takes;throw;}
        // Commit metadata first. A failed save must never leave saved entries pointing to deleted files.
        var retained=Data.Projects.SelectMany(p=>p.Takes).SelectMany(t=>new[]{t.File,t.CleanFile}.Where(x=>!string.IsNullOrWhiteSpace(x))).Concat(DerivedAudio.References(Data)).Select(PathFor).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var take in removed)foreach(string relative in new[]{take.File,take.CleanFile}.Where(x=>!string.IsNullOrWhiteSpace(x)))if(!retained.Contains(PathFor(relative)))File.Delete(PathFor(relative));
    }
}
