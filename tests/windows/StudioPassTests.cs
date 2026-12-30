using NAudio.Wave;

namespace MusicLab;

internal static class StudioPassTests
{
    static byte[] Pcm(int frames)
    {
        using var data=new MemoryStream();
        using var writer=new BinaryWriter(data);
        writer.Write("RIFF"u8);writer.Write(36+frames*2);writer.Write("WAVEfmt "u8);
        writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(48000);
        writer.Write(96000);writer.Write((short)2);writer.Write((short)16);writer.Write("data"u8);writer.Write(frames*2);
        for(int i=0;i<frames;i++)writer.Write((short)(i%4000));
        return data.ToArray();
    }
    internal static void Run(string root,Action<bool,string> check)
    {
        string folder=Path.Combine(root,"pocket-recording");
        var store=new LibraryStore(folder);
        string file=Path.Combine(root,"transfer.wav"),id=Guid.NewGuid().ToString("N");
        File.WriteAllBytes(file,Pcm(4*48000));
        PocketInstrumental.ValidateRequest(id,"beat-"+id,new FileInfo(file).Length,RemoteStudioServer.MediaHash(file));
        bool rejected=false;
        try{PocketInstrumental.ValidateRequest("../bad","beat-../bad",1000,new string('a',64));}catch(InvalidDataException){rejected=true;}
        check(rejected,"A phone cannot supply paths for imported instrumentals");
        var bad=Pcm(48000);bad[40]=1;File.WriteAllBytes(file,bad);
        rejected=false;
        try{PocketInstrumental.ValidateWave(file);}catch(InvalidDataException){rejected=true;}
        check(rejected,"Pocket import rejects truncated or mismatched PCM");
        File.WriteAllBytes(file,Pcm(4*48000));
        var current=store.Import(file);
        var phone=PocketInstrumental.Prepare(file,id,"Pocket test");
        store.CommitImport(phone,file,select:false);
        check(store.Current==current&&phone.Id==id&&phone.Name=="Pocket test"&&phone.Duration==4&&
            RemoteStudioServer.MediaHash(store.PathFor(phone.BeatFile))==RemoteStudioServer.MediaHash(file),
            "Pocket instrumentals keep the same samples and identity without changing the active song");
        var page=new Writing{Text="Fixture",Title="Test note"};
        LyricWriting.Normalize(page);store.Data.Writings.Add(page);
        phone.Bpm=94;phone.WritingId=page.Id;
        var capture=RecordingTake.Create(phone,page,"Snapshot");
        capture.Anchor=capture.Start=1.5;capture.RecordingLoop=new(1,2,1);
        capture.Included=false;
        Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(capture.File))!);
        File.WriteAllBytes(store.PathFor(capture.File),Pcm(3*48000));
        store.Journal(phone,capture);
        var passes=LoopTakes.Split(store,capture);
        check(passes.Count==4&&passes[0].Start==1.5&&passes[0].Duration==.5&&passes[^1].Duration==.5&&
            passes.Skip(1).All(t=>t.Start==1)&&passes.All(t=>!t.Included&&t.AssignedWritingId==page.Id&&t.Words=="Snapshot"),
            "Loop takes preserve the first pickup, final partial, original words and linked page without layering");
        using(var stitched=new MemoryStream()){
            foreach(var pass in passes){
                using var wav=new WaveFileReader(store.PathFor(pass.File));wav.CopyTo(stitched);
            }
            check(stitched.ToArray().AsSpan().SequenceEqual(Pcm(3*48000).AsSpan(44)),
                "Stitching the passes recovers every recorded sample in order");
        }
        store.CommitLoop(phone,capture,passes);
        check(!File.Exists(store.PathFor(capture.File))&&new LibraryStore(folder).Data.Projects.Single(x=>x.Id==id).Takes.Count==4,
            "Restart after saving loop takes does not duplicate or drop a pass");
        var many=LoopTakes.Boundaries(48000L*3600,48000,0,new(0,2.3,2.30001)).ToArray();
        check(many.Sum(t=>t.Frames)==48000L*3600&&Math.Abs(many.Take(1200).Sum(t=>t.Frames)-1200*48000*2.30001)<1,
            "An hour of fractional loop boundaries stays within a single sample");
        var interrupted=RecordingTake.Create(phone,page);interrupted.RecordingLoop=new(0,.5,.5);
        File.WriteAllBytes(store.PathFor(interrupted.File),Pcm(48000));store.Journal(phone,interrupted);
        store=new LibraryStore(folder);phone=store.Data.Projects.Single(p=>p.Id==id);
        check(phone.Takes.Count(t=>t.Recovered)==2,"Recovery splits an interrupted capture at the saved loop boundaries");
        var source=phone.Takes.First(t=>t.Duration==1);
        var op=new StashAction{Action="save",Text="Test note",TargetId=id,Bpm=94,WritingId=page.Id,
            Voice=new("",source.Id,id,"Clip",.2,.4,94)};
        store.ChangeStash(op);
        string voice=store.PathFor(LibraryStore.VoicePath(op.Id));
        var clip=AudioData.Load(voice);
        check(Math.Abs(clip.Duration-.4)<.001&&Math.Abs(clip.At(0,0)-AudioData.Load(store.PathFor(source.File)).At(.2,0))<.0001,
            "Voice Stash saves the selected interval of the original take");
        var other=new StashAction{Action="save",Text="Test note",TargetId=id,Bpm=69,
            Voice=new("","phone",id,"Pocket",0,.25,69),VoiceAudio=Convert.ToBase64String(Pcm(12000))};
        store.ChangeStash(other,true);store.ChangeStash(other,true);
        check(store.Data.Version==15&&store.Data.Stash.Entries.Single().Voices.Select(v=>v.Bpm).SequenceEqual(new double[]{69,94}),
            "Two deliveries of the same words retain independent tempos with idempotent sync");
        source.Deleted=true;store.EmptyTrash();
        store=new LibraryStore(folder);
        check(store.FindVoice(op.Id).AudioId==source.Id&&File.Exists(voice)&&store.FindVoice(other.Id).Duration==.25,
            "Both voices play independently of the deleted take after restarting");
        var first=store.Data.Stash.Entries.Single();
        store.ChangeStash(new(){Action="removeVoice",EntryId=first.Id,VoiceId=op.Id});
        check(store.Data.Stash.Entries.Single().Voices.Count==1,"A voice can be removed without removing the words");
        store.ChangeStash(new(){Action="undo",Revision=store.Data.Stash.Revision});
        check(store.Data.Stash.Entries.Single().Voices.Count==2&&File.Exists(voice),"Undo restores a removed voice clip");
        other.Id=Guid.NewGuid().ToString("N");other.VoiceAudio=Convert.ToBase64String(new byte[24044]);
        rejected=false;
        try{store.ChangeStash(other,true);}catch(InvalidDataException){rejected=true;}
        check(rejected&&store.Data.Stash.Entries.Single().Voices.Count==2,"Invalid Pocket clip data cannot corrupt saved deliveries");
    }
}
