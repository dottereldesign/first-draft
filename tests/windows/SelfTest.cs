using System.Security.Cryptography;
using NAudio.Wave;

namespace MusicLab;

public static class SelfTest
{
    static readonly List<string> lines=[];
    static void Check(bool condition,string description)
    {
        lines.Add((condition?"PASS ":"FAIL ")+description);
        if(!condition)throw new Exception(description);
    }
    public static void Run(string[] args)
    {
        string root=Path.Combine(Path.GetTempPath(),"MusicLab-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            // Negative tests deliberately generate faults. Keep them out of the
            // musician's activity history and local diagnostic reports.
            AppLog.Initialize(Path.Combine(root,"Logs"));
            Check(AppLog.CurrentFile==Path.Combine(root,"Logs","app.log"),"Self-test diagnostics stay inside the isolated test folder");
            var beat=new AudioData(Enumerable.Repeat(.2f,48000*2*2).ToArray(),48000,2);
            var vocal=new AudioData(Enumerable.Repeat(.3f,4800).ToArray(),48000,1);
            var mix=new MixSnapshot(beat,.5,[new Voice(vocal,.7,.02,.08,2),new Voice(vocal,.7,.02,.08,1)],.5);
            Check(Math.Abs(mix.Sample(.71,0)-.1)<.0001,"Trim excludes removed audio without moving the take");
            Check(Math.Abs(mix.Sample(.74,0)-.55)<.0001,"Overlapping chosen takes combine with independent gains");
            Check(Math.Abs(mix.Sample(.79,1)-.1)<.0001,"Trim end excludes audio on the shared song timeline");
            Check(vocal.Samples.All(x=>x==.3f),"Trimming leaves original samples unchanged");
            PlaybackSelection(beat,vocal);
            TabPlayback(beat,vocal);
            PunchInTiming(beat);
            RecordingPathTests.Run(root,Check);
            TimingProbeTests.Run(Check);
            if(args.Contains("--recording-only"))
            {
                lines.Add("Recording checks passed using simulated endpoints.");
                Environment.ExitCode=0;
                return;
            }
            NewTakeWorkflow(root,beat,vocal);
            TrimmedWritingWorkflow(root);
            LyricAnnotations(root);
            DuplicateWorkflow(root,beat,vocal);
            DetailedWaveform();
            StudioTests.Run(root,Check);
            ProjectToolsTests.Run(root,Check);
            StashTests.Run(root,Check);
            StudioPassTests.Run(root,Check);
            AuditTests.Run(root,Check);
            FeatureTests.Run(root,Check);
            AppearanceTests.Run(root,Check);
            GoogleIdentityTests.Run(root,Check);
            CommunityExperienceTests.Run(root,Check);
            CommunityCreationTests.Run(root,Check);
            CommunityProgressTests.Run(root,Check);
            AnalysisTests.Run(Check);
            var store=new LibraryStore(Path.Combine(root,"library"));
            var wav=Path.Combine(root,"source.wav");
            using(var writer=new WaveFileWriter(wav,WaveFormat.CreateIeeeFloatWaveFormat(48000,2)))writer.WriteSamples(beat.Samples,0,beat.Samples.Length);
            var p=store.Import(wav);p.Anchor=.7;
            var writing=new Writing{Title="Test words",Text="first line\nsecond line"};store.Data.Writings.Add(writing);p.WritingId=writing.Id;
            var take=RecordingTake.Create(p,writing);take.Start=.67;take.File=$"projects/{p.Id}/takes/recovery.wav";
            Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(take.File))!);
            store.Journal(p,take);
            using(var writer=new WaveFileWriter(store.PathFor(take.File),WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))writer.WriteSamples(vocal.Samples,0,vocal.Samples.Length);
            var damaged=File.ReadAllBytes(store.PathFor(take.File));
            int dataOffset=System.Text.Encoding.ASCII.GetString(damaged,0,Math.Min(128,damaged.Length)).IndexOf("data",StringComparison.Ordinal);
            Array.Clear(damaged,4,4);Array.Clear(damaged,dataOffset+4,4);File.WriteAllBytes(store.PathFor(take.File),damaged);
            store.Save();var recovered=new LibraryStore(store.Root);
            Check(recovered.Current!.Takes.Count==1 && recovered.Current.Takes[0].Recovered && Math.Abs(recovered.Current.Takes[0].Duration-.1)<.0001,"Interrupted recording journal and unfinished WAV sizes recover the complete take");
            Check(recovered.Current.Takes[0].Included&&recovered.Current.Takes[0].DraftWritingId!=null,"Recovered new recordings retain their tick and receive an attached lyric draft");
            var originalHash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(store.PathFor(take.File))));
            recovered.Data.Writings.First(w=>w.Id==writing.Id).Text="revised lyrics";recovered.Save();
            Check(recovered.Current.Takes[0].Words=="first line\nsecond line","Editing writing preserves the take’s captured words");
            var lyrics=TakeLyrics.Open(recovered.Data,recovered.Current.Takes[0]);lyrics.Text="future version with spaces";recovered.Save();
            recovered=new LibraryStore(recovered.Root);
            var reopened=TakeLyrics.Open(recovered.Data,recovered.Current!.Takes[0]);
            Check(reopened.Text=="future version with spaces"&&recovered.Data.Writings.Count==2,"A take’s lyric draft reopens after restart without creating duplicates");
            Check(recovered.Current.Takes[0].Words=="first line\nsecond line","Writing a future version leaves original recorded words untouched");
            var backup=Path.Combine(root,"backup.musiclab");recovered.Backup(backup);recovered.Current.Name="changed";recovered.Save();recovered.Restore(backup);
            Check(recovered.Current!.Name!="changed" && recovered.Current.Anchor==.7,"Portable backup restores project state and fixed anchor");
            Check(recovered.Current.Analysis is { Version:1 },"Portable backup retains instrumental beat, key and loudness analysis");
            Check(originalHash==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(recovered.PathFor(take.File)))),"Backup round trip preserves the exact vocal file");
            int backupIndex=Array.IndexOf(args,"--backup");
            if(backupIndex>=0 && backupIndex+1<args.Length)
            {
                var supplied=new LibraryStore(Path.Combine(root,"supplied-backup"));supplied.Restore(args[backupIndex+1]);
                using var archive=System.IO.Compression.ZipFile.OpenRead(args[backupIndex+1]);
                foreach(var file in supplied.Data.Projects.SelectMany(project=>project.Takes.Select(t=>t.File).Append(project.BeatFile)).Distinct())
                {
                    var entry=archive.Entries.Single(e=>e.FullName.Replace('\\','/')==file.Replace('\\','/'));
                    using var originalAudio=entry.Open();using var restoredAudio=File.OpenRead(supplied.PathFor(file));
                    if(!SHA256.HashData(originalAudio).SequenceEqual(SHA256.HashData(restoredAudio)))throw new InvalidDataException("Supplied backup audio changed during restore.");
                }
                Check(true,"Supplied existing-library backup restores in isolation with every original audio file unchanged");
            }
            bool blocked=false;try{recovered.PathFor("../escape");}catch(InvalidDataException){blocked=true;}
            Check(blocked,"Library paths cannot escape their managed root");
            var sine=new float[48000*2*2];for(int f=0;f<96000;f++)sine[f*2]=sine[f*2+1]=(float)(.05*Math.Sin(2*Math.PI*440*f/48000));
            var export=Path.Combine(root,"export.mp3");MainWindow.EncodeMp3(new MixSnapshot(new AudioData(sine,48000,2),1,[],1),export);
            var encoded=AudioData.Load(export);Check(Math.Abs(encoded.Duration-2)<.08 && encoded.Peaks().Max()>.02,"Windows MP3 encoder creates playable 320 kbps audio");
            int beatIndex=Array.IndexOf(args,"--beat");
            if(beatIndex>=0 && beatIndex+1<args.Length)
            {
                var actual=AudioData.Load(args[beatIndex+1]);var song=new MixSnapshot(actual,.75,[new Voice(vocal,16,0,.1,.5)],1);
                var fullExport=Path.Combine(root,"full-song.mp3");MainWindow.EncodeMp3(song,fullExport);
                var fullDecoded=AudioData.Load(fullExport);
                Check(Math.Abs(fullDecoded.Duration-actual.Duration)<.1 && fullDecoded.Peaks().Max()>.02,"Full supplied instrumental plus aligned vocal exports and decodes at its original duration");
            }
            if(args.Contains("--hardware"))Hardware(root).GetAwaiter().GetResult();
            if(args.Contains("--punch-check"))LivePunchIn(root).GetAwaiter().GetResult();
            lines.Add("All checks passed. Test files: "+root);
            Environment.ExitCode=0;
        }
        catch(Exception e){lines.Add(e.ToString());Environment.ExitCode=1;}
        finally
        {
            AppLog.Flush();
            int ri=Array.IndexOf(args,"--report");
            string report=ri>=0?args[ri+1]:Path.Combine(root,"report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(report))!);
            File.WriteAllLines(report,lines);
        }
    }
    static void PunchInTiming(AudioData beat)
    {
        var song=new MixSnapshot(beat,.5,[],1);var recordMix=new MixSnapshot(beat,.75,[],1);
        AudioEngine.Playback Stall(bool capture,bool transient=false,int ticks=200_000)
        {
            var output=new AudioEngine.Playback(song,.2,2,false);
            output.StartOutput(10_000_000,48000);
            for(int i=0;i<12;i++)
            {
                var qpc=10_000_000+i*100_000+(i>=4&&(!transient||i==4)?ticks:0);
                output.SyncOutput(qpc,480,48000,capture);
                output.Frames+=480;
            }
            return output;
        }
        var before=Stall(false);var during=Stall(true);var jitter=Stall(true,true);
        Check(before.Qpc==10_200_000&&before.Frames==5760&&Math.Abs(before.PunchIn(recordMix,11_400_000,48000).Anchor-.32)<1e-8,"A short output stall moves the next punch to the audible beat");
        Check(during.Qpc==10_000_000&&during.Frames==6720&&Math.Abs(during.Start+during.Frames/48000d-during.PositionAt(11_400_000))<1e-8,"A stall during a verse catches the beat up to the microphone timeline");
        var advanced=Stall(true,ticks:-50_000);
        Check(advanced.Qpc==10_000_000&&advanced.Frames==5520,"A signed clock correction during recording keeps the microphone origin fixed");
        Check(jitter.Qpc==10_000_000&&jitter.Frames==5760,"A single late timestamp does not skip beat audio");
        var p=new AudioEngine.Playback(song,.4,1.6,false){Qpc=10_000_000,Frames=15360};
        var punch=p.PunchIn(recordMix,13_000_000,48000);
        Check(Math.Abs(punch.Anchor-.7)<1e-9&&punch.BeatQpc==13_000_000,"Live punch-in uses the audible native position, with a timestamp for aligning capture");
        Check(p.Start==.4&&p.Qpc==10_000_000&&p.Frames==15360&&p.Mix==recordMix&&p.End==2,"Punch-in preserves queued beat frames and continues beyond an audition's former end");
        Check(Math.Abs(p.PositionAt(16_000_000)-1)<1e-9,"Playback keeps advancing without rewinding after a punch-in");
        p=new AudioEngine.Playback(song,.2,.6,true){Qpc=10_000_000,Frames=5760};
        punch=p.PunchIn(recordMix,23_000_000,48000);
        Check(Math.Abs(punch.Anchor-.3)<1e-9&&p.Qpc==22_000_000&&p.Frames==5760&&!p.Loop,"Punch-in exits a repeated rehearsal loop at the audible cycle without restarting it");
        Check(Math.Abs(p.PositionAt(27_000_000)-.7)<1e-9,"A live take continues forward past the former rehearsal-loop end");
        p=new AudioEngine.Playback(song,.2,.6,true){Qpc=10_000_000,Frames=480};
        punch=p.PunchIn(recordMix,25_900_000,48000);
        Check(Math.Abs(punch.Anchor-.59)<1e-9&&Math.Abs(p.Start+p.Frames/48000d-.61)<1e-9,"Punching near a loop boundary keeps subsequent render frames ahead of the audible cursor");
        p=new AudioEngine.Playback(song,.4,2,false){Qpc=20_000_000};
        punch=p.PunchIn(recordMix,19_900_000,48000);
        Check(punch.Anchor==.4&&punch.BeatQpc==20_000_000&&p.Qpc==20_000_000,"Punching before the first queued beat is heard keeps its scheduled output timestamp");
        p=new AudioEngine.Playback(song,.4,2,false);
        punch=p.PunchIn(recordMix,19_900_000,48000);
        Check(punch.Anchor==.4&&punch.BeatQpc==0&&p.Qpc==0,"A not-yet-rendered playback leaves timing initialization to the first output packet");
        p=new AudioEngine.Playback(song,1.999,2,false);
        bool blocked=false;try{p.PunchIn(recordMix,30_000_000,48000);}catch(InvalidOperationException){blocked=true;}
        Check(blocked&&p.Mix==song,"The end of the instrumental rejects an empty punch-in instead of jumping to an old anchor");
    }
    static void TrimmedWritingWorkflow(string root)
    {
        var store=new LibraryStore(Path.Combine(root,"trimmed-writing"));
        // Different samples at different times catch accidentally restarting the vocal or beat at zero.
        var beat=new AudioData(Enumerable.Range(0,2000).Select(i=>(float)(i/10000d)).ToArray(),1000,1);
        var vocal=new AudioData(Enumerable.Range(0,1000).Select(i=>(float)(.2+i/10000d)).ToArray(),1000,1);
        void SaveAudio(string relative,AudioData audio)
        {
            var path=store.PathFor(relative);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writer=new WaveFileWriter(path,WaveFormat.CreateIeeeFloatWaveFormat(audio.Rate,audio.Channels));
            writer.WriteSamples(audio.Samples,0,audio.Samples.Length);
        }
        var p=new Project{BeatFile="beat.wav",Duration=2,Anchor=1.25,BeatGain=.5,VocalGain=.8};
        store.Data.Projects.Add(p);store.Data.CurrentProjectId=p.Id;SaveAudio(p.BeatFile,beat);
        Take Record()
        {
            var t=RecordingTake.Create(p,null);t.Start=.5;SaveAudio(t.File,vocal);
            store.Journal(p,t);store.Finish(p,t);return t;
        }
        AudioData Load(string file)=>AudioData.Load(store.PathFor(file));
        var first=Record();var edited=Record();
        var early=edited.WithTimingCorrection(25);
        var late=Json.Clone(early).WithTimingCorrection(-12);
        var original=late.WithTimingCorrection(0);
        Check(Math.Abs(early.Start-.475)<1e-8&&Math.Abs(late.Start-.512)<1e-8&&original.Start==edited.Start&&original.UnadjustedStart==null&&original.Anchor==edited.Anchor,"Nudges are absolute, reversible and preserve the original punch point after a reload");
        Check(PlaybackMix.Build(p,Load,"take",early,false).Sample(.49,0)>.1&&PlaybackMix.Build(p,Load,"take",late,false).Sample(.49,0)==0&&edited.Start==.5&&first.Start==.5,"Preview moves only the selected vocal over the beat without moving saved takes");
        var lyrics=TakeLyrics.Select(store.Data,p,edited);lyrics.Text="keep these revised words";lyrics.Syllables=[12];
        TakeLyrics.Select(store.Data,p,first);edited.TrimStart=.2;edited.TrimEnd=.6;edited.Gain=.75;
        TakeLyrics.Select(store.Data,p,edited);
        var selected=TakeLyrics.ForWriting(p,first.Id);
        Check(selected==edited&&p.Anchor==1.25&&TakeLyrics.Open(store.Data,edited)==lyrics&&lyrics.Text=="keep these revised words"&&lyrics.Syllables[0]==12,"Write follows a different trimmed take without moving the anchor or replacing its edited lyrics");
        var section=PlaybackMix.WritingSection(p,selected!,Load,true);
        var solo=PlaybackMix.WritingSection(p,selected!,Load,false);
        Check(Math.Abs(section.Start-.7)<.000001&&Math.Abs(section.End-1.1)<.000001&&solo.Start==section.Start&&solo.End==section.End,"Writing playback and looping use the kept interval with the beat on or off");
        var expectedVocal=vocal.At(.35,0)*.75*.8;
        Check(Math.Abs(solo.Mix.Sample(.85,0)-expectedVocal)<.000001&&Math.Abs(section.Mix.Sample(.85,0)-(expectedVocal+beat.At(.85,0)*.5))<.000001,"Trimmed writing plays the original vocal offset and matching beat time, excluding other ticked takes");
        Check(solo.Mix.Sample(.65,0)==0&&solo.Mix.Sample(1.15,0)==0,"Writing playback excludes audio removed from both ends of the take");
        store.Save();var reopened=new LibraryStore(store.Root);var savedProject=reopened.Current!;
        var saved=TakeLyrics.ForWriting(savedProject,null)!;
        var savedSection=PlaybackMix.WritingSection(savedProject,saved,Load,true);
        Check(saved.Id==edited.Id&&savedSection.Start==section.Start&&savedSection.End==section.End&&TakeLyrics.Open(reopened.Data,saved).Text==lyrics.Text,"Reopening resolves the selected draft to its saved trimmed audio without a cached take ID");
        var copy=store.Duplicate(p,edited);copy.TrimStart=.3;copy.TrimEnd=.5;TakeLyrics.Select(store.Data,p,copy);
        var copySection=PlaybackMix.WritingSection(p,TakeLyrics.ForWriting(p,edited.Id)!,Load,false);
        Check(copySection.Start==.8&&copySection.End==1&&edited.TrimStart==.2&&edited.TrimEnd==.6&&copy.DraftWritingId!=edited.DraftWritingId,"Writing uses a duplicate's own trim and draft without changing the source take");
        // Undo replaces a Take object, so the player must resolve it again rather than retain the old object.
        var restored=Json.Clone(edited);restored.TrimStart=0;restored.TrimEnd=restored.Duration;
        p.Takes[p.Takes.IndexOf(edited)]=restored;TakeLyrics.Select(store.Data,p,restored);
        var restoredSelection=TakeLyrics.ForWriting(p,edited.Id)!;
        var restoredSection=PlaybackMix.WritingSection(p,restoredSelection,Load,true);
        Check(ReferenceEquals(restoredSelection,restored)&&restoredSection.Start==.5&&restoredSection.End==1.5&&TakeLyrics.Open(store.Data,restored).Text==lyrics.Text,"Undo or full-length restore resolves fresh trim bounds while preserving the lyric draft");
        var shared=new Writing{Text="shared source"};store.Data.Writings.Add(shared);restored.WritingId=shared.Id;p.WritingId=shared.Id;
        Check(TakeLyrics.ForWriting(p,restored.Id)==restored&&TakeLyrics.ForWriting(p,null)==null,"An explicitly focused recording stays linked to shared writing without choosing a random recording on reopen");
        p.WritingId="unrelated-note";
        Check(TakeLyrics.ForWriting(p,restored.Id)==null,"Unrelated writing does not inherit a stale recording player");
        p.WritingId=restored.DraftWritingId;restored.Deleted=true;
        Check(TakeLyrics.ForWriting(p,restored.Id)==null,"A trashed recording is not selected as a writing reference");
        restored.Deleted=false;restored.Start=-.1;
        var beginning=PlaybackMix.WritingSection(p,restored,Load,false);restored.Start=1.7;
        var ending=PlaybackMix.WritingSection(p,restored,Load,false);
        Check(beginning.Start==0&&Math.Abs(beginning.End-.9)<.000001&&ending.Start==1.7&&ending.End==2,"Writing loop bounds remain inside the instrumental for recordings crossing either end");
        restored.Start=2.1;bool blocked=false;
        try{PlaybackMix.WritingSection(p,restored,Load,true);}catch(InvalidOperationException){blocked=true;}
        Check(blocked&&Load(edited.File).Samples.SequenceEqual(vocal.Samples),"An entirely out-of-range take cannot start a loop, and trim operations never rewrite source audio");
    }
    static void DuplicateWorkflow(string root,AudioData beat,AudioData vocal)
    {
        var store=new LibraryStore(Path.Combine(root,"duplicate-takes"));
        var wav=Path.Combine(root,"duplicate-beat.wav");
        using(var writer=new WaveFileWriter(wav,WaveFormat.CreateIeeeFloatWaveFormat(48000,2)))writer.WriteSamples(beat.Samples,0,beat.Samples.Length);
        var p=store.Import(wav);p.Anchor=.7;
        var source=RecordingTake.Create(p,new Writing{Text="recorded words",Syllables=[8]});source.Name="Take 36";
        Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(source.File))!);
        using(var writer=new WaveFileWriter(store.PathFor(source.File),WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))writer.WriteSamples(vocal.Samples,0,vocal.Samples.Length);
        store.Journal(p,source);store.Finish(p,source);source.TrimStart=.02;source.TrimEnd=.08;source.Gain=.6;source.Favourite=true;
        var lyrics=TakeLyrics.Open(store.Data,source);lyrics.Text="revised draft";lyrics.Syllables=[12];
        p.Takes.Add(new Take{Name="Take 40",Deleted=true});
        var copy=store.Duplicate(p,source);
        Check(copy.Name=="Take 37"&&p.Takes.IndexOf(copy)==p.Takes.IndexOf(source)+1&&p.Anchor==.7,"Duplicate uses the next free source number and sits directly below it without moving the anchor");
        Check(copy.Id!=source.Id&&copy.File!=source.File&&File.ReadAllBytes(store.PathFor(copy.File)).SequenceEqual(File.ReadAllBytes(store.PathFor(source.File))),"Duplicate audio has an independent file with exactly the original bytes");
        Check(copy.Start==source.Start&&copy.TrimStart==.02&&copy.TrimEnd==.08&&copy.Gain==.6&&copy.Favourite&&!copy.Included&&source.Included,"Copy preserves alignment, trim, gain and favourite without doubling the song mix");
        var copiedLyrics=TakeLyrics.Open(store.Data,copy);copiedLyrics.Text="copy revision";copiedLyrics.Syllables[0]=4;copy.TrimStart=.04;
        Check(copy.DraftWritingId!=source.DraftWritingId&&lyrics.Text=="revised draft"&&lyrics.Syllables[0]==12&&source.TrimStart==.02&&copy.Words==source.Words&&copy.WordSyllables.SequenceEqual(source.WordSyllables),"Editing copied lyrics, syllables and trim leaves the original independent");
        copy.Deleted=true;var another=store.Duplicate(p,source);
        Check(another.Name=="Take 38"&&RecordingTake.Create(p,null).Name=="Take 41","Duplicate and recording numbering avoid occupied names including Trash");
        var phoneNames=new Project{Takes=[new(){Name="Take 96 · Jamie"},new(){Name="Jamie 97",Performer="Jamie"}]};
        Check(TakeNames.Next(phoneNames)=="Take 98","Performer-named phone recordings preserve the shared take sequence");
        store.Save();var reopened=new LibraryStore(store.Root);var saved=reopened.Current!.Takes.Single(t=>t.Id==copy.Id);
        Check(saved.TrimStart==.04&&TakeLyrics.Open(reopened.Data,reopened.Current.Takes.Single(t=>t.Id==another.Id)).Text=="revised draft","Copies retain their own trim and lyric drafts after reopening");
        File.Delete(store.PathFor(copy.File));p.Takes.Remove(copy);store.Save();
        Check(File.Exists(store.PathFor(source.File))&&AudioData.Load(store.PathFor(source.File)).Samples.SequenceEqual(vocal.Samples),"Permanently deleting a duplicate leaves the source recording playable");
    }
    static void DetailedWaveform()
    {
        var samples=new float[2000];samples[101*2+1]=.8f;samples[900*2]=1;
        var audio=new AudioData(samples,1000,2);var peaks=audio.PeaksRange(.1,.11,10);
        Check(peaks.Max()==.8f&&peaks.Count(x=>x>.1f)<=2,"Zoomed waveform uses raw samples from the visible range, including both channels");
        Check(audio.PeaksRange(.2,.3,80).All(x=>x==0)&&audio.PeaksRange(-1,2,5000).Length==4096,"Waveform detail excludes outside transients and clamps sample bounds and payload size");
        const int rate=48000,segment=rate/5;var tones=new float[segment*3];double[] frequencies=[90,1000,7000];
        for(int part=0;part<3;part++)for(int i=0;i<segment;i++)tones[part*segment+i]=(float)(.7*Math.Sin(2*Math.PI*frequencies[part]*i/rate));
        var spectral=new AudioData(tones,rate,1).Waveform(3);var colours=Convert.FromBase64String(spectral.Spectrum);
        Check(colours[0]>colours[1]&&colours[0]>colours[2]&&colours[4]>colours[3]&&colours[4]>colours[5]&&colours[8]>colours[6]&&colours[8]>colours[7],"Waveform colour analysis maps bass to red, mids to green and treble to blue");
    }
    static void LyricAnnotations(string root)
    {
        var old=Json.Decode<Writing>("{\"text\":\"existing lyrics\"}");
        Check(old.Syllables.Count==0&&old.Text=="existing lyrics","Older lyrics open without invented syllable targets");
        var draft=new Writing();
        using(var json=System.Text.Json.JsonDocument.Parse("{\"title\":\"Manual targets\",\"text\":\"verse\\n \\nhook\\nextra\\nlast\",\"syllables\":[8,10,20,0,21]}"))LyricWriting.Apply(draft,json.RootElement);
        Check(draft.Syllables.SequenceEqual(new int?[]{8,null,20,null,null}),"Writing saves only manual 1–20 targets and leaves blank lines unset");
        var store=new LibraryStore(Path.Combine(root,"lyric-targets"));store.Data.Writings.Add(draft);store.Save();
        var reopened=new LibraryStore(store.Root).Data.Writings.Single();
        Check(reopened.Text==draft.Text&&reopened.Syllables.SequenceEqual(draft.Syllables),"Line targets persist with their lyrics after reopening the library");
        var archive=Path.Combine(root,"lyric-targets.musiclab");store.Backup(archive);store.Data.Writings[0].Syllables[0]=3;store.Save();store.Restore(archive);
        Check(store.Data.Writings[0].Syllables[0]==8,"Portable backup restores manual line targets");
        var structured=new Writing{Text="# Verse 1 [16 bars]\nfirst glow\nsecond flow",Syllables=[null,8,9]};LyricWriting.Normalize(structured);
        string firstLineId=structured.Lines[1].Id;
        using(var json=System.Text.Json.JsonDocument.Parse($$"""{"id":"{{structured.Id}}","title":"Structured","text":"# Verse 1 [16 bars]\nfirst glow\nsecond flow","lines":[{"id":"{{structured.Lines[0].Id}}","syllables":null,"alternatives":[]},{"id":"{{firstLineId}}","syllables":8,"rhymeGroup":"A","finished":true,"alternatives":["another glow"]},{"id":"{{structured.Lines[2].Id}}","syllables":9,"rhymeGroup":"A","alternatives":[]}]}"""))LyricWriting.Apply(structured,json.RootElement);
        Check(structured.Lines.Count==3&&structured.Lines[1].Id==firstLineId&&structured.Lines[1].RhymeGroup=="A"&&structured.Lines[1].Finished&&structured.Lines[1].Alternatives.Single()=="another glow","Structured line details preserve identity, rhyme, completion and alternatives");
        using(var changed=System.Text.Json.JsonDocument.Parse($$"""{"title":"Structured","text":"# Verse 1 [16 bars]\nchanged line\nsecond flow","lines":[{"id":"{{structured.Lines[0].Id}}","alternatives":[]},{"id":"{{structured.Lines[1].Id}}","syllables":8,"rhymeGroup":"A","finished":true,"alternatives":["another glow"]},{"id":"{{structured.Lines[2].Id}}","syllables":9,"rhymeGroup":"A","alternatives":[]}]}"""))LyricWriting.Apply(structured,changed.RootElement);
        var previous=structured.Revisions.First();LyricWriting.Restore(structured,previous.Id);
        Check(structured.Text.Contains("first glow")&&structured.Lines[1].Alternatives.Contains("another glow")&&structured.Revisions.Any(x=>x.Text.Contains("changed line")),"Restoring writing history recovers line details and keeps the replaced draft as another version");
        var source=new Writing{Text="first line\nsecond line\nthird line",Syllables=[8,12,16]};
        var take=RecordingTake.Create(new Project(),source,"second line\nthird line");
        source.Syllables[1]=4;var lyrics=TakeLyrics.Open(new LibraryData(),take);
        Check(lyrics.Syllables.SequenceEqual(new int?[]{12,16}),"Recording a passage copies its complete-line targets into the new lyric draft");
        lyrics.Syllables[0]=7;
        Check(take.WordSyllables[0]==12&&source.Syllables[1]==4,"Changing a take's targets leaves the source and captured plan independent");
        Check(LyricWriting.Passage(source,"line\nsecond line").SequenceEqual(new int?[]{null,4}),"A partial lyric line does not inherit the full line's syllable target");
        var url=RhymeLookup.Url("don’t");
        Check(url.StartsWith("https://www.rhymezone.com/r/rhyme.cgi?Word=don%E2%80%99t&")&&url.Contains("typeofrhyme=perfect"),"RhymeZone receives an encoded word at a fixed HTTPS search address");
        bool blocked=false;try{RhymeLookup.Url("https://example.com/&run=bad");}catch(InvalidDataException){blocked=true;}
        Check(blocked,"Rhyme lookup rejects arbitrary URLs and shell-like input");
        blocked=false;try{RhymeLookup.Url("flow","https://example.com");}catch(InvalidDataException){blocked=true;}
        Check(blocked,"Rhyme lookup refuses unrecognized providers instead of opening arbitrary destinations");
    }
    static void NewTakeWorkflow(string root,AudioData beat,AudioData vocal)
    {
        var store=new LibraryStore(Path.Combine(root,"new-takes"));
        var wav=Path.Combine(root,"new-takes-beat.wav");
        using(var writer=new WaveFileWriter(wav,WaveFormat.CreateIeeeFloatWaveFormat(48000,2)))writer.WriteSamples(beat.Samples,0,beat.Samples.Length);
        var p=store.Import(wav);p.Anchor=.7;
        var source=new Writing{Title="Shared starting words",Text="original starting words"};store.Data.Writings.Add(source);p.WritingId=source.Id;
        Take Record(Writing? from,string? words=null)
        {
            var t=RecordingTake.Create(p,from,words);store.Journal(p,t);
            Directory.CreateDirectory(Path.GetDirectoryName(store.PathFor(t.File))!);
            using(var writer=new WaveFileWriter(store.PathFor(t.File),WaveFormat.CreateIeeeFloatWaveFormat(48000,1)))writer.WriteSamples(vocal.Samples,0,vocal.Samples.Length);
            store.Finish(p,t);return t;
        }
        var first=Record(source,"chosen passage");var second=Record(source,"chosen passage");
        Check(first.Included&&second.Included,"Every new recording starts included in the song");
        Check(first.DraftWritingId!=null&&second.DraftWritingId!=null&&first.DraftWritingId!=second.DraftWritingId&&first.DraftWritingId!=source.Id,"New recordings automatically get separate lyric drafts instead of sharing an editable note");
        p.LyricsVisible=false;var firstLyrics=TakeLyrics.Select(store.Data,p,first);firstLyrics.Text="first take revision";
        Check(p.LyricsVisible&&p.WritingId==first.DraftWritingId&&p.Anchor==.7,"Selecting a recording opens its lyrics and preserves the recording anchor");
        var secondLyrics=TakeLyrics.Select(store.Data,p,second);
        Check(secondLyrics.Text=="chosen passage"&&source.Text=="original starting words"&&first.Words=="chosen passage","Editing one take’s lyrics leaves other drafts and captured words unchanged");
        var section=PlaybackMix.SongSection(p,first,file=>AudioData.Load(store.PathFor(file)));
        Check(Math.Abs(section.Mix.Sample(.75,0)-.75)<.0001&&Math.Abs(section.Start-.7)<.0001&&Math.Abs(section.End-.8)<.0001,"New-take replay mixes the beat and all ticked vocals over only the recorded section");
        var blank=Record(null);var blankLyrics=store.Data.Writings.Single(w=>w.Id==blank.DraftWritingId);
        Check(blankLyrics.Text==""&&blank.WritingId==null,"Recording without selected words still creates its own empty lyric draft");
        var before=store.Data.Writings.Count;store.Finish(p,Json.Clone(first));
        Check(store.Data.Writings.Count==before&&store.Data.Writings.Single(w=>w.Id==first.DraftWritingId).Text=="first take revision","Retrying recording finalization neither duplicates nor overwrites a lyric draft");
        first.Included=false;store.Save();var reopened=new LibraryStore(store.Root);var reopenedFirst=reopened.Current!.Takes.Single(t=>t.Id==first.Id);
        Check(!reopenedFirst.Included&&TakeLyrics.Select(reopened.Data,reopened.Current,reopenedFirst).Text=="first take revision","Saved tick choices and per-take lyric drafts survive reopening the library");
        Check(!Json.Decode<Take>("{\"included\":false}").Included&&!Json.Decode<Take>("{}").Included,"New recording defaults do not tick older or explicitly unchecked takes on load");
    }
    static void TabPlayback(AudioData beat,AudioData vocal)
    {
        var chosen=new Take{File="vocal",Start=.7,Duration=.1,TrimStart=.02,TrimEnd=.08,Included=true};
        var favourite=new Take{File="vocal",Start=.7,Duration=.1,TrimStart=.02,TrimEnd=.08,Favourite=true,Gain=2};
        var trashed=new Take{File="must-not-load",Start=.7,Duration=.1,TrimEnd=.1,Included=true,Favourite=true,Deleted=true};
        var p=new Project{BeatFile="beat",Duration=2,BeatGain=.5,VocalGain=1,Anchor=1.2,Filter="favourites",Takes=[chosen,favourite,trashed]};
        AudioData Load(string file)=>file switch{"beat"=>beat,"vocal"=>vocal,_=>throw new Exception("Trashed audio was loaded")};
        bool Near(float value,double expected)=>Math.Abs(value-expected)<.0001;
        var favourites=PlaybackMix.Build(p,Load,"timeline");
        Check(Near(favourites.Sample(.74,0),.7),"Favourites playback includes unticked favourites and excludes non-favourite song takes and Trash");
        Check(Near(favourites.Sample(.71,0),.1)&&Near(favourites.Sample(.79,0),.1),"Favourite vocals retain trim boundaries and their original instrumental alignment");
        var seek=PlaybackMix.SeekSection(p,"timeline",.74,Load);
        Check(seek.Start==.74&&seek.End==2&&Near(seek.Mix.Sample(.74,0),.7)&&p.Anchor==1.2,"Seeking in Favourites retains the favourite mix without moving the recording anchor");
        chosen.Favourite=true;
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),1),"Refreshed favourite playback adds newly starred takes once, even when also ticked");
        chosen.Favourite=false;favourite.Favourite=false;
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),.1),"An empty Favourites tab plays only the instrumental and never revives trashed favourites");
        favourite.Favourite=true;p.Filter="song";
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),.4),"Switching to In song restores ticked takes without changing favourite or inclusion flags");
        p.Filter="all";
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),.4),"All takes keeps the song mix instead of playing every alternative recording");
        p.Filter="trash";
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),.1),"Trash browsing never plays deleted recordings");
        p.Filter="favourites";
        Check(Near(PlaybackMix.Build(p,Load,"song").Sample(.74,0),.4)&&Near(PlaybackMix.SongSection(p,chosen,Load).Mix.Sample(.74,0),.4),"Song exports and saved-take replay remain tick-based while browsing Favourites");
        Check(Near(PlaybackMix.Build(p,Load,"timeline").Sample(.74,0),.7)&&Near(PlaybackMix.Build(p,Load,"beat").Sample(.74,0),.1)&&Near(PlaybackMix.Build(p,Load,"take",chosen,false).Sample(.74,0),.3),"Take filters preserve the tab mix; beat-only recording and individual previews stay independent");
    }
    static void PlaybackSelection(AudioData beat,AudioData vocal)
    {
        var chosen=new Take{File="vocal",Start=.7,Duration=.1,TrimStart=.02,TrimEnd=.08,Included=true};
        var rejected=new Take{File="vocal",Start=.7,Duration=.1,TrimEnd=.1};
        var trashed=new Take{File="must-not-load",Start=.7,Duration=.1,TrimEnd=.1,Included=true,Deleted=true};
        var p=new Project{BeatFile="beat",Duration=2,BeatGain=.5,VocalGain=1,Anchor=1.2,Takes=[chosen,rejected,trashed]};
        AudioData Load(string file)=>file switch{"beat"=>beat,"vocal"=>vocal,_=>throw new Exception("Unselected file was loaded")};
        var song=PlaybackMix.Build(p,Load);
        var seekSong=PlaybackMix.SeekSection(p,"song",.74,Load);var seekBeat=PlaybackMix.SeekSection(p,"beat",1.5,Load);
        Check(seekSong.Start==.74&&seekSong.End==2&&Math.Abs(seekSong.Mix.Sample(.74,0)-.4)<.0001,"Timeline seeking keeps included vocals and beat aligned at the clicked time");
        Check(seekBeat.Start==1.5&&seekBeat.End==2&&Math.Abs(seekBeat.Mix.Sample(.74,0)-.1)<.0001&&p.Anchor==1.2,"Beat seeking reaches beyond the last take without moving the recording anchor or adding vocals");
        Check(PlaybackMix.TimelineSeek(p,-5)==0&&Math.Abs(PlaybackMix.TimelineSeek(p,99)-1.999)<.0001,"Timeline jumps clamp safely at the beginning and end of the instrumental");
        Check(Math.Abs(song.Sample(.74,0)-.4)<.0001,"Default song playback includes ticked takes and excludes unchecked / trashed takes");
        Check(Math.Abs(PlaybackMix.Build(p,Load,"remote-song").Sample(.74,0)-.4)<.0001,"First Draft Pocket transport keeps the full ticked song audible on Windows");
        Check(Math.Abs(PlaybackMix.Build(p,Load,"beat").Sample(.74,0)-.1)<.0001,"Beat-only recording mix stays independent of song selection");
        chosen.Included=false;
        Check(Math.Abs(PlaybackMix.Build(p,Load).Sample(.74,0)-.1)<.0001,"Unticking a take removes it from refreshed song audio");
        chosen.Included=true;rejected.Included=true;
        Check(Math.Abs(PlaybackMix.Build(p,Load).Sample(.74,0)-.7)<.0001,"Ticking overlapping recordings adds every chosen voice to playback");
        var range=PlaybackMix.Range(p,chosen);
        Check(PlaybackMix.AuditionStart(p,chosen,.75)==.75&&p.Anchor==1.2,"A one-shot preview can start at an explicit song time without moving the recording anchor");
        Check(Math.Abs(PlaybackMix.AuditionStart(p,chosen,0)-.72)<.0001&&Math.Abs(PlaybackMix.AuditionStart(p,chosen,99)-.779)<.0001&&Math.Abs(PlaybackMix.AuditionStart(p,chosen,null)-.72)<.0001,"One-shot previews respect trim edges and default to the take beginning");
        var solo=PlaybackMix.Build(p,Load,"take",chosen,false);
        var withBeat=PlaybackMix.Build(p,Load,"take",chosen,true);
        Check(Math.Abs(range.Start-.72)<.0001&&Math.Abs(range.End-.78)<.0001&&p.Anchor==1.2,"Writing loop uses the exact trimmed take interval without moving the recording anchor");
        Check(Math.Abs(solo.Sample(.74,0)-.3)<.0001&&Math.Abs(withBeat.Sample(.74,0)-.4)<.0001,"Writing playback solos one take and toggles only its aligned instrumental");
        chosen.Start=-.01;chosen.TrimStart=0;
        Check(PlaybackMix.Range(p,chosen).Start==0,"Loop bounds safely handle a take starting slightly before the instrumental");
    }
    static async Task LivePunchIn(string root)
    {
        // Output loopback only: no physical microphone or user input is recorded.
        var samples=new float[48000*2*3];
        for(int f=0;f<144000;f++){double t=f/48000d;float v=t>=1.05&&t<1.09?(float)(.06*Math.Sin(2*Math.PI*700*t)):0;samples[f*2]=samples[f*2+1]=v;}
        var mix=new MixSnapshot(new AudioData(samples,48000,2),1,[],1);
        var store=new LibraryStore(Path.Combine(root,"live-punch"));var project=new Project{Duration=3,Anchor=.05};
        store.Data.Projects.Add(project);store.Data.CurrentProjectId=project.Id;store.Save();
        using var engine=new AudioEngine(null,null,true);
        await engine.WaitReady();Check(engine.InputReady&&engine.OutputReady,"Live-punch loopback endpoints initialize without opening a physical microphone");
        engine.Play(mix,.4,1.2);await Task.Delay(230);
        var before=engine.Position;var take=RecordingTake.Create(project,null);var path=store.PathFor(take.File);
        var live=engine.Begin(take,path,mix,0,true,true,t=>{store.Journal(project,t);Thread.Sleep(25);});
        Check(live&&take.Anchor>=before&&take.Anchor<before+.15&&take.Anchor>.5,"Recording during playback adopts the live position instead of the old 0.05-second marker");
        Check(engine.Position>=take.Anchor+.02&&engine.Position<take.Anchor+.2,"The beat keeps running while the punch-in journal is saved");
        var pending=Json.Decode<RecordingJournal>(File.ReadAllText(store.PathFor($"pending/{take.Id}.json")));
        Check(pending.Take.Anchor==take.Anchor&&pending.Take.Start==take.Anchor,"Recovery journal contains the actual live punch point before capture begins");
        await Task.Delay(650);take=(await engine.End())!;
        var captured=AudioData.Load(path);int first=Array.FindIndex(captured.Samples,x=>Math.Abs(x)>.008);
        double onset=take.Start+first/(double)captured.Rate/captured.Channels;
        lines.Add($"Live punch: anchor={take.Anchor:F5}s, first sample={take.Start:F5}s, pulse={onset:F5}s, expected=1.05000s, duration={captured.Duration:F5}s");
        Check(first>=0&&Math.Abs(onset-1.05)<.035,"A captured live-punch beat pulse stays aligned with the original song within 35 ms");
        Check(captured.Duration>.55&&captured.Duration<.8,"Live-punch saved audio follows the held interval, not the earlier playback duration");
        project.Anchor=take.Anchor;store.Finish(project,take);
        var reopened=new LibraryStore(store.Root);var saved=reopened.Current!.Takes.Single();
        Check(saved.Anchor==take.Anchor&&saved.Start==take.Start&&saved.Included&&saved.DraftWritingId!=null,"A saved live punch preserves timing, inclusion, its own lyric draft, and the new retry marker");
        var retry=RecordingTake.Create(project,null);var retryPath=store.PathFor(retry.File);
        Check(!engine.Begin(retry,retryPath,mix,0,true)&&retry.Anchor==take.Anchor,"A new hold while stopped still starts at the saved retry marker");
        await Task.Delay(100);await engine.End();File.Delete(retryPath);
        var failed=RecordingTake.Create(project,null);var failedPath=store.PathFor(failed.File);
        bool rejected=false;try{engine.Begin(failed,failedPath,mix,0,true,true);}catch(InvalidOperationException){rejected=true;}
        Check(rejected&&!engine.IsRecording&&!File.Exists(failedPath),"A stale playing request after playback ends leaves no recording or empty WAV");
        engine.Play(mix,.4,3);await Task.Delay(60);
        rejected=false;try{engine.Begin(failed,failedPath,mix,0,true,true,t=>{store.Journal(project,t);throw new IOException("Simulated journal failure");});}catch(IOException){rejected=true;store.DiscardJournal(failed);}
        Check(rejected&&engine.IsPlaying&&!engine.IsRecording&&!File.Exists(failedPath)&&!File.Exists(store.PathFor($"pending/{failed.Id}.json")),"A failed journal leaves playback running and removes only the failed take's empty files");
        engine.Stop();File.Delete(path);
    }
    static async Task Hardware(string root)
    {
        var samples=new float[48000*2*2];
        for(int f=0;f<96000;f++){var t=f/48000d;bool pulse=t>=.2&&t<.24||t>=.5&&t<.54||t>=.8&&t<.84;float v=pulse?(float)(.06*Math.Sin(2*Math.PI*700*t)):0;samples[f*2]=samples[f*2+1]=v;}
        var mix=new MixSnapshot(new AudioData(samples,48000,2),1,[],1);
        using(var engine=new AudioEngine(null,null,true))
        {
            await engine.WaitReady();Check(engine.InputReady&&engine.OutputReady,"WASAPI render and loopback endpoints initialize");
            engine.Play(mix,.1,1.9);await Task.Delay(40);var backgroundPosition=engine.Position;
            Check(!engine.RequestEndForDeactivation()&&engine.IsPlaying&&engine.Position>=backgroundPosition,"Switching to another app preserves background playback");
            engine.Stop();
            var take=new Take();var path=Path.Combine(root,"loopback.wav");engine.Begin(take,path,mix,0);await Task.Delay(1100);take=(await engine.End())!;
            var captured=AudioData.Load(path);int first=Array.FindIndex(captured.Samples,x=>Math.Abs(x)>.008);double onset=take.Start+first/(double)captured.Rate/captured.Channels;
            lines.Add($"Loopback: samples={captured.Samples.Length}, onset={onset:F5}s, expected=0.20000s, render queue={engine.LastRenderLatencyMs:F2}ms, saved offset={take.Start:F5}s");
            Check(first>=0 && Math.Abs(onset-.2)<.035,"Rendered beat and timestamped capture align within 35 ms on this output device");
            Check(Math.Abs(captured.Duration-1.1)<.1,"Hold duration controls saved recording length");
        }
        using(var engine=new AudioEngine(null,null))
        {
            await engine.WaitReady();Check(engine.InputReady&&engine.OutputReady,"Physical microphone and output initialize");
            var take=new Take();var path=Path.Combine(root,"microphone.wav");engine.Begin(take,path,new MixSnapshot(new AudioData(new float[96000*2],48000,2),1,[],1),0);await Task.Delay(250);await engine.End();
            var captured=AudioData.Load(path);Check(captured.Duration>.18&&captured.Duration<.4,"Physical microphone writes a separate short vocal WAV");
            File.Delete(path);
        }
    }
}
