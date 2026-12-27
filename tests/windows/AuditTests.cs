using System.IO.Compression;
using System.Security.Cryptography;
using System.Diagnostics;
using NAudio.Wave;

namespace MusicLab;

internal static class AuditTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        bool Fails(Action action){try{action();return false;}catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){return true;}}
        var basePath=Path.Combine(root,"audit");Directory.CreateDirectory(basePath);
        var source=Path.Combine(basePath,"source.wav");
        using(var writer=new WaveFileWriter(source,WaveFormat.CreateIeeeFloatWaveFormat(48000,2)))writer.WriteSamples(Enumerable.Repeat(.05f,48000).ToArray(),0,48000);
        var store=new LibraryStore(Path.Combine(basePath,"library"));var p=store.Import(source);
        var note=new Writing{Title="Keep me",Text="Original words"};store.Data.Writings.Add(note);store.Save();
        string db=store.PathFor("library.json"),before=Hash(db);
        var invalid=Path.Combine(basePath,"invalid.musiclab");
        void Zip(params (string Name,byte[] Data)[] entries)
        {
            File.Delete(invalid);using var zip=ZipFile.Open(invalid,ZipArchiveMode.Create);
            foreach(var entry in entries){using var stream=zip.CreateEntry(entry.Name).Open();stream.Write(entry.Data);}
        }
        byte[] Bytes(string value)=>System.Text.Encoding.UTF8.GetBytes(value);
        Zip();check(Fails(()=>store.Restore(invalid))&&Hash(db)==before&&store.Current!.Id==p.Id,"Empty backup is rejected without replacing the existing library");
        foreach(var json in new[]{"{}","null","{\"version\":1,\"projects\":null,\"writings\":[],\"settings\":{}}"})
        {
            Zip(("library.json",Bytes(json)));
            check(Fails(()=>store.Restore(invalid))&&Hash(db)==before,"Malformed backup metadata is rejected without changing saved work: "+json);
        }
        foreach(var name in new[]{"../escape.txt","projects/file.wav:stream","C:/escape.txt"})
        {
            Zip((name,Bytes("unsafe")));
            check(Fails(()=>store.Restore(invalid))&&Hash(db)==before&&!File.Exists(Path.Combine(basePath,"escape.txt")),"Unsafe archive entry is rejected: "+name);
        }
        Zip(("library.json",File.ReadAllBytes(db)),(p.BeatFile,Bytes("This is not an audio file.")));
        bool corruptRejected=false;try{store.Restore(invalid);}catch{corruptRejected=true;}
        check(corruptRejected&&Hash(db)==before,"Backup audio is decoded and validated before the library is replaced");
        check(!Directory.EnumerateDirectories(basePath,"library.restore-*").Any(),"Failed restores clean their staging folders and leave the active library alone");
        check(Fails(()=>store.PathFor("projects/../library.json"))&&Fails(()=>store.PathFor("projects/audio.wav:stream")),"Managed file paths reject traversal and Windows alternate data streams");

        using(var locked=new FileStream(db,FileMode.Open,FileAccess.Read,FileShare.None))
            check(Fails(()=>store.Import(source))&&store.Data.Projects.Count==1&&store.Current!.Id==p.Id,"A failed import commit restores the previous project selection and project list");
        check(Hash(db)==before&&!Directory.EnumerateFiles(store.Root,"*.tmp",SearchOption.AllDirectories).Any(),"Failed atomic saves preserve the committed metadata and clean temporary files");

        var take=RecordingTake.Create(p,null);Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(take.File))!);File.Copy(source,store.PathFor(take.File));
        store.Finish(p,take);var original=Json.Clone(take);take.TrimStart=.1;take.TrimEnd=.3;take.Name="Edited take";store.Save();
        var waveHash=Hash(store.PathFor(take.File));store.Journal(p,original);
        var recovered=new LibraryStore(store.Root);var kept=recovered.Current!.Takes.Single();
        check(kept.Name=="Edited take"&&kept.TrimStart==.1&&kept.TrimEnd==.3&&kept.DraftWritingId==take.DraftWritingId,"A leftover journal after a successful commit cannot reset edited trim, name or lyrics");
        check(Hash(store.PathFor(take.File))==waveHash&&!File.Exists(store.PathFor($"pending/{take.Id}.json")),"Already-saved journal cleanup does not rewrite the original WAV");
        take.Deleted=true;store.Save();before=Hash(db);
        using(var locked=new FileStream(db,FileMode.Open,FileAccess.Read,FileShare.None))
            check(Fails(store.EmptyTrash)&&p.Takes.Contains(take)&&File.Exists(store.PathFor(take.File)),"Empty Trash cannot delete audio if the metadata commit fails");
        check(Hash(db)==before,"Failed Empty Trash leaves the saved library intact");
        store.EmptyTrash();check(!File.Exists(store.PathFor(take.File))&&new LibraryStore(store.Root).Current!.Takes.Count==0,"Successful Empty Trash removes committed references and the intended recording");

        var destination=Path.Combine(basePath,"backup.musiclab");File.WriteAllText(destination+".partial","old interrupted backup");store.Backup(destination);
        check(File.Exists(destination)&&File.ReadAllText(destination+".partial")=="old interrupted backup","An old interrupted backup cannot block a new backup or get overwritten");
        before=Hash(destination);
        using(var locked=new FileStream(destination,FileMode.Open,FileAccess.Read,FileShare.None))check(Fails(()=>store.Backup(destination)),"A locked backup destination reports failure safely");
        check(Hash(destination)==before&&!Directory.EnumerateFiles(basePath,"backup.musiclab.*.partial").Any(),"Failed backup replacement preserves the old backup and cleans its new partial archive");

        var notes=new LibraryStore(Path.Combine(basePath,"notes-only"));var a=new Writing{Title="First"};var b=new Writing{Title="Second",Text="Still here"};notes.Data.Writings.AddRange([a,b]);notes.Save();
        notes.SelectWriting(b.Id);check(notes.SelectedWritingId==b.Id&&notes.Current==null,"A note can be selected before importing any instrumental");
        notes=new LibraryStore(notes.Root);check(notes.SelectedWritingId==b.Id,"The selected standalone note survives reopening");
        notes.Save();File.Delete(notes.PathFor("library.json"));notes=new LibraryStore(notes.Root);
        check(notes.Data.Writings.Count==2&&notes.SelectedWritingId==b.Id,"A missing primary metadata file recovers its previous save instead of opening an empty library");

        var stereo=new AudioData([0,1,0,1],2,2);var mix=new MixSnapshot(stereo,1,[],1);
        check(mix.OutputSample(0,0,1)==.5f&&mix.OutputSample(0,1,2)==1&&mix.OutputSample(0,3,6)==0,"Mono output includes both stereo sides; surround output does not duplicate music into every channel");
        check(stereo.At(double.NaN,0)==0&&stereo.At(double.PositiveInfinity,0)==0&&stereo.At(-.01,0)==0&&stereo.At(1e20,1)==0,"Invalid, extremely large or out-of-range sample positions return silence safely");
        var corrupt=Path.Combine(basePath,"invalid-samples.wav");
        using(var writer=new WaveFileWriter(corrupt,WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))writer.WriteSamples([float.NaN,float.PositiveInfinity],0,2);
        check(Fails(()=>AudioData.Load(corrupt)),"Invalid floating-point audio is rejected before it can poison playback and waveform metadata");
        var mp3=Path.Combine(basePath,"existing.mp3");File.WriteAllText(mp3,"keep old export");before=Hash(mp3);
        using(var locked=new FileStream(mp3,FileMode.Open,FileAccess.Read,FileShare.None))check(Fails(()=>MainWindow.EncodeMp3(new MixSnapshot(AudioData.Load(source),1,[],1),mp3)),"Export reports a locked destination without replacing it");
        check(Hash(mp3)==before&&!Directory.EnumerateFiles(basePath,"existing.mp3.*.partial.mp3").Any(),"Failed MP3 export keeps the previous file and cleans its temporary output");
        var shortBeat=new Project{Duration=.05,LoopStart=8,LoopEnd=1};var loop=PlaybackMix.RehearsalRange(shortBeat);
        check(loop.Start>=0&&loop.End==.05&&loop.End>loop.Start,"Rehearsal bounds remain playable even for short beats and reversed saved endpoints");
        using(var child=Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec")??"cmd.exe")
        {
            UseShellExecute=false,CreateNoWindow=true,Arguments="/d /c ping -4 localhost -n 30 > nul"
        })??throw new InvalidOperationException("Could not start the connector lifecycle check."))
        {
            using(var job=ChildProcessJob.Attach(child)){}
            check(child.WaitForExit(3000),"Closing the app's process job stops its phone connector and child processes");
        }
    }
}
