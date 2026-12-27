namespace MusicLab;

public static class RecordFeatureTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var recent=new RecentAudio();recent.Arm(true,8000,5);
        recent.Add(Enumerable.Range(0,48000).Select(x=>(float)x).ToArray(),0,48000,0,false);
        var snapshot=recent.Take(1);
        check(snapshot.Samples.Length==40000&&snapshot.Samples[0]==8000&&snapshot.SongStart==1,"Recent history wraps at its bounded duration with exact source placement");
        check(recent.Take(2).Samples.SequenceEqual(snapshot.Samples),"A failed recent save leaves the phrase available for retry");
        recent.Add([9,10],0,2,6,false);recent.Commit(snapshot);
        check(recent.Take(3).Samples.SequenceEqual(new float[]{9,10}),"Committing a recent save preserves new microphone frames");
        recent.Commit(recent.Take(4));bool empty=false;try{recent.Take(5);}catch(InvalidOperationException){empty=true;}check(empty,"Repeated Keep cannot duplicate already saved recent frames");
        recent.Add([1,2],0,2,1,false);recent.Add([3,4],0,2,5,true);
        check(recent.Take(6).Samples.Length==2&&recent.Take(6).TimingWarning,"A discontinuity discards the previous recent transport epoch");
        recent.Stop(10);empty=false;try{recent.Take(100000011);}catch(InvalidOperationException){empty=true;}check(empty,"Paused recent history expires after ten seconds");
        recent.Arm(false,8000);empty=false;try{recent.Take(12);}catch(InvalidOperationException){empty=true;}check(empty,"Disarming removes microphone history");
        var melody=new MelodyDocument{Notes=[new(){Start=.25,End=.75,Pitch=60,Velocity=100,Bends=[0,1,0]}]};
        var melodyAudio=Melody.Render(melody,1);
        check(melodyAudio.Samples.Take(12000).All(x=>x==0)&&melodyAudio.Samples.Skip(12001).Take(20000).Any(x=>x!=0),"Synthesised notes preserve the rest before the phrase onset");
        using var midi=new MemoryStream();Melody.Export(midi,melody,1,120,2);
        var midiBytes=midi.ToArray();check(System.Text.Encoding.ASCII.GetString(midiBytes,0,4)=="MThd"&&midiBytes[12]==3&&midiBytes[13]==192,"MIDI export declares 960 ticks per quarter note");
        var overlap=Json.Clone(melody);overlap.Notes.Add(new(){Start=.5,End=.9,Pitch=62});bool invalidNotes=false;try{Melody.Render(overlap,1);}catch(InvalidDataException){invalidNotes=true;}check(invalidNotes,"Overlapping monophonic notes are rejected before audition or export");
        string path=Path.Combine(root,"derived-tests");var store=new LibraryStore(path);
        const int rate=48000;var wave=new AudioData(Enumerable.Repeat(.2f,rate*2).ToArray(),rate,1);
        StemMixing.WriteWav(wave,store.PathFor("beat.wav"));StemMixing.WriteWav(wave,store.PathFor("source.wav"));
        var t=new Take{File="source.wav",Duration=2,TrimEnd=2,Start=.25};
        var p=new Project{BeatFile="beat.wav",Duration=2,Takes=[t]};store.Data.Projects.Add(p);store.Save();
        var full=DerivedAudio.Select(store,p,t,0,1.5);p.Comp=[full];
        var child=DerivedAudio.Keep(store,p,wave,.25,"Existing mix",new(){Kind="comp",Sources=[full]});
        check(!child.Included&&child.Derivation!.Sources.Count==1,"Existing combined takes remain independent audio tracks");
        t.Deleted=true;store.EmptyTrash();
        check(File.Exists(store.PathFor(t.File)),"Empty Trash retains the source of a previously combined take");
        var reopened=new LibraryStore(path);var saved=reopened.Data.Projects[0].Takes.Single();
        check(saved.Id==child.Id&&AudioData.Load(reopened.PathFor(saved.File)).Duration==2,"An existing combined take is playable after restart and source-row removal");
        string backup=Path.Combine(root,"derived.musiclab");store.Backup(backup);var restored=new LibraryStore(Path.Combine(root,"derived-restored"));restored.Restore(backup);
        var restoredProject=restored.Data.Projects.Single();
        check(restoredProject.Comp.Single().TakeId==t.Id&&restoredProject.Takes.Single().Derivation!.Sources.Single().File==t.File&&File.Exists(restored.PathFor(t.File)),"Backup retains legacy draft and source audio references");
        var instrument=new Voice(wave,0,0,2,1){Instrument=true};
        check(Math.Abs(new MixSnapshot(wave,0,[instrument],0).Sample(.5,0)-.2)<.00001,"Instrument playback does not disappear when master vocal gain is zero");
        var invalid=Json.Clone(full);invalid.File="../outside.wav";bool rejected=false;try{DerivedAudio.Validate(invalid);}catch(InvalidDataException){rejected=true;}check(rejected,"Derived source paths cannot escape the library");
        var changed=Json.Clone(full);changed.Hash=new string('0',64);rejected=false;try{DerivedAudio.Load(store,changed);}catch(InvalidDataException){rejected=true;}check(rejected,"Changed source audio cannot be silently reused for a derived render");
    }
}
