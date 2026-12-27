using System.Diagnostics;
using System.Text.Json;

namespace MusicLab;

internal static class StudioTests
{
    internal static void Run(string root,Action<bool,string> check)
    {
        const int rate=48000;
        string folder=Path.Combine(root,"record-studio");
        var store=new LibraryStore(folder);
        var writing=new Writing{Title="PRIVATE TITLE",Text="NOT FOR THE REPORT"};
        var song=new Project{Duration=90,Anchor=8,WritingId=writing.Id,Name="PRIVATE PROJECT"};
        store.Data.Projects.Add(song);store.Data.CurrentProjectId=song.Id;store.Data.Writings.Add(writing);
        var take=RecordingTake.Create(song,writing);
        string path=store.PathFor(take.File);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pcm=Enumerable.Range(0,rate*2).Select(i=>(float)(.15*Math.Sin(i*.07))).ToArray();
        var lead=new PendingPunch(rate);
        lead.Start(7,10_050_000);
        lead.Add(pcm,480,10_000_000,false);
        check(lead.Matches(7,10_100_000)&&!lead.Matches(8,10_100_000)&&lead.Frames==240&&lead.FirstQpc==10_050_000&&
            lead.Samples.Take(240).SequenceEqual(pcm.Skip(240).Take(240)),"Live punch keeps only frames at or after the exact key-down timestamp for this gesture");
        lead.Add(pcm,480,10_300_000,true);
        check(lead.Warning&&lead.Silence==960&&lead.Frames==1680&&lead.Samples.Skip(240).Take(960).All(x=>x==0),
            "Interrupted microphone packets preserve the gap during hold recognition");
        lead.Clear();
        check(!lead.Matches(7,10_400_000)&&lead.Frames==0&&lead.Samples.All(x=>x==0),"A tap wipes provisional audio without opening a take");
        lead.Start(8,10_400_000);
        lead.Add(pcm,480,10_400_000,false);lead.Add(pcm,480,20_400_000,false);
        check(lead.Token==0&&lead.Frames==0&&lead.Samples.All(x=>x==0),"A lost key-up or blocked interface cannot buffer longer than one second");
        lead.Start(9,30_050_000);
        lead.Add(pcm,480,30_000_000,false);
        lead.Add(pcm,480,30_200_000,true);
        check(lead.Frames==1200&&lead.Silence==480&&lead.Samples.Skip(240).Take(480).All(v=>v==0)&&
            lead.Samples.Skip(720).Take(480).SequenceEqual(pcm.Take(480)),
            "One missing 10 ms packet during a partial punch is padded exactly once");
        var timeline=lead.Timeline;lead.Clear();
        (int,int,int) Next(long stamp,bool gap=false,bool invalid=false)=>
            timeline.Slice(rate,30_050_000,long.MaxValue,stamp,480,gap,invalid);
        check(Next(30_350_000,true)==(0,480,240)&&Next(30_700_000)==(0,480,0),
            "A flagged 5 ms gap across punch handover is preserved without padding ordinary jitter");
        check(Next(30_700_000)==(0,480,0)&&Next(30_675_000)==(0,480,0)&&Next(30_875_000)==(0,480,0),
            "Repeated or overlapping timestamps never discard delivered microphone audio");
        check(Next(30_975_000,false,true)==(0,480,0)&&Next(31_175_000,true)==(0,480,0)&&timeline.Warning,
            "An invalid timestamp cannot invent missing frames for the next packet");
        var source=new float[500];
        store.Journal(song,take);
        var writer=new TakeWriter(path,rate);
        bool accepted=true;
        for(int position=0;position<pcm.Length;position+=480)
        {
            Array.Copy(pcm,position,source,10,480);
            accepted&=writer.Append(source,10,480,position==rate?24:0);
            Array.Clear(source);
        }
        writer.CompleteAsync().GetAwaiter().GetResult();
        var audio=AudioData.Load(path);
        check(accepted&&!writer.Failed&&writer.Queued==0&&writer.HighWater is >0 and <=513,"Take writer drains a bounded queue and releases every block");
        check(audio.Rate==rate&&audio.Channels==1&&audio.Samples.Take(rate).SequenceEqual(pcm.Take(rate))&&
            audio.Samples.Skip(rate).Take(24).All(x=>x==0)&&audio.Samples.Skip(rate+24).SequenceEqual(pcm.Skip(rate)),
            "Synthetic capture is sample-exact across reused buffers, silence insertion and WAV checkpoints");
        store.CommitTake(song,take,audio,audio.Waveform(),false,false);
        var saved=new LibraryStore(folder);
        check(saved.Current!.Takes.Single().Words==writing.Text&&saved.Data.Writings.Count==1&&saved.Current.WritingId==writing.Id&&
            !File.Exists(store.PathFor($"pending/{take.Id}.json")),"Saving a desktop take retains the lyric snapshot, selection and one writing, then clears recovery");
        take.TrimStart=.1;store.CommitTake(song,Json.Clone(take),audio,audio.Waveform(),true,true);
        check(song.Takes.Count==1&&take.TrimStart==.1&&store.Data.Writings.Count==2&&take.DraftWritingId==song.WritingId,
            "Optional per-take drafts reopen without duplicating or overwriting the saved trim");
        var missingTake=RecordingTake.Create(song,writing);
        store.Journal(song,missingTake);
        var verify=new LibraryStore(folder);
        var status=JsonSerializer.SerializeToElement(MainWindow.InspectStorage(folder,verify.MissingJournalFiles.ToArray()),Json.Options);
        check(status.GetProperty("pending").GetInt32()==1&&status.GetProperty("pendingWithoutWav").GetInt32()==1&&
            File.Exists(store.PathFor($"pending/{missingTake.Id}.json")),"Recovery distinguishes a journal without WAV audio and leaves it untouched");
        store.DiscardJournal(missingTake);
        verify.Current!.BeatFile="missing-instrumental.wav";
        verify.Current.Takes.Add(Json.Clone(take)); // Same file must count only once.
        var files=LibraryHealth.CheckFiles(verify).GetAwaiter().GetResult();
        check(files.Count==2&&files.Unavailable==1&&files.Bytes==new FileInfo(path).Length&&
            files.Groups.Single(g=>g.Kind=="Instrumentals").Unavailable==1&&!Json.Encode(files).Contains("missing-instrumental"),
            "Library check flags unavailable media, counts shared files once and returns no user paths");
        var stereo=new AudioData(Enumerable.Range(0,rate*4).Select(i=>i%2==0?pcm[i/2]:pcm[(i/2+37)%pcm.Length]).ToArray(),rate,2);
        var voices=Enumerable.Range(0,91).Select(i=>new Voice(i%4==0?stereo:audio,i*.47-.15,.035,1.675,.45){Instrument=i%3==0}).ToList();
        var samples=new float[rate*46*2];stereo.Samples.CopyTo(samples,0);
        var backing=new AudioData(samples,rate,2);
        var mix=new MixSnapshot(backing,.8,voices,.6);
        float Reference(double time,int channel)
        {
            double result=backing.At(time,channel)*.8;
            foreach(var voice in voices)
            {
                double local=time-voice.Start;
                if(local>=voice.TrimStart&&local<voice.TrimEnd)
                    result+=voice.Audio.At(local,channel)*voice.Gain*(voice.Instrument?1:.6);
            }
            return (float)result;
        }
        var positions=Enumerable.Range(0,46000).Select(i=>i/1000d).Concat(voices.SelectMany(v=>new[]{v.Start+v.TrimStart,v.Start+v.TrimEnd}));
        check(positions.All(at=>{
            mix.Stereo(at,out float left,out float right);
            return left==Reference(at,0)&&right==Reference(at,1)&&left==mix.Sample(at,0)&&right==mix.Sample(at,1)
                &&(left+right)*.5f==mix.OutputSample(at,0,1);
        }),"Stereo 91-voice mix matches full scan, per-channel and mono at every millisecond and exact trim boundary");
        var loop=new AudioEngine.Playback(mix,1,3,true);
        loop.ResumeAt(2.375,rate);
        check(loop.PositionAt(42_000_000)==2.375&&loop.Frames==66000,"Paused loop retains the exact frame before output starts");
        loop.StartOutput(42_000_000,rate);
        check(loop.PositionAt(42_000_000)==2.375&&loop.PositionAt(49_500_000)==1.125,"Resuming a loop keeps the original repeat boundaries and device clock");
        var buffer=new float[104];
        int count=new MixProvider(mix,.75).Read(buffer,2,101);
        check(count==100&&buffer[0]==0&&buffer[^1]==0&&Enumerable.Range(0,count).All(i=>buffer[2+i]==(float)(Reference((i/2)/48000d,i%2)*.75)),
            "Export writes complete interleaved stereo frames with the requested gain and buffer offset");
        float[] beatSamples=[1,-1,0,0,0,0,0,0,1,1,-1,-1,1,1,-1,-1];
        var displayAudio=new AudioData(beatSamples,48000,2);
        var display=displayAudio.WaveformRange(0,displayAudio.Duration,2,beatDisplay:true);
        check(display.Peaks.SequenceEqual(new float[]{1,1})&&display.Rms is [128,255]&&
            displayAudio.WaveformRange(0,4d/48000,1,beatDisplay:true).Rms is [128]&&
            displayAudio.Waveform(2).Rms==null&&beatSamples.SequenceEqual(new float[]{1,-1,0,0,0,0,0,0,1,1,-1,-1,1,1,-1,-1}),
            "Beat display separates transient and sustained stereo energy at identical peaks without editing samples");
        bool cancelled=false;
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        try{audio.WaveformRange(0,1,512,cancellation.Token);}catch(OperationCanceledException){cancelled=true;}
        check(cancelled,"A superseded waveform exits before scanning audio");
        string stamp=DateTimeOffset.UtcNow.ToString("O")+"\t-1\t";
        var fromError=StudioTrace.HistoryEntry(stamp+"audio-input\tIOException: C:\\PRIVATE\\file.wav?key=SECRET (0x80070490)");
        var fromSlow=StudioTrace.HistoryEntry(stamp+"slow-command\tname=recordEnd elapsedMs=423 inputChars=921 PRIVATE");
        var fromClick=StudioTrace.HistoryEntry(stamp+"studio\tkind=marker stage=recording code=flag ms=0 wait=0");
        var fromMessage=StudioTrace.HistoryEntry(stamp+"command:PRIVATE\tlyrics and private recording path");
        check(fromError is {Stage:"audio-input",Code:"0x80070490"}&&fromSlow is {Stage:"recordEnd",Ms:423}&&
            fromClick is {Kind:"marker"}&&fromMessage?.Stage=="other","Past diagnostics keep operation, timestamp and error code while dropping raw text and unknown actions");
        var history=StudioTrace.HistoryEntry(stamp+"interface-error\tPRIVATE · app.js?v=studio1:98:79 · C:\\PRIVATE\\song.txt");
        var burst=StudioTrace.Summarise(Enumerable.Range(0,500).Select(i=>history! with{At=history!.At.AddMilliseconds(-110*i)})
            .Concat([history! with{Location="app.js · line 32"},fromClick!,fromClick!]));
        check(burst.Length==4&&burst[0].Count==500&&burst[0].Location=="app.js · line 98"&&burst[1].Count==1&&
            !Json.Encode(burst).Contains("PRIVATE"),"A burst of errors keeps one safe source location, its count, other faults and repeated F8 flags");
        for(int i=0;i<380;i++)StudioTrace.Timing("seek",i%50,i%8);
        var trace=JsonSerializer.SerializeToElement(StudioTrace.Snapshot(),Json.Options);
        check(trace.GetProperty("events").GetArrayLength()==180&&trace.GetProperty("metrics").EnumerateArray().Single(m=>m.GetProperty("stage").GetString()=="seek").GetProperty("p95Ms").GetDouble() is >40 and <50,
            "Flight recorder keeps a bounded event history and recent percentile timings");
        var args=JsonSerializer.SerializeToElement(new{note="one test flag",ui=new{frames=42,lyrics=writing.Text,title=writing.Title,device="SECRET",pending=-4,recent=new[]{
            new{second=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),frames=51,frameMs=67.19,title="PRIVATE"},
            new{second=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-90,frames=51,frameMs=212.12,title="PRIVATE"}}},audioPath=path});
        var report=Json.Encode(MainWindow.BuildReport(new{trace,storage=MainWindow.InspectStorage(folder),history=new[]{fromError,fromSlow,fromClick,fromMessage}},args));
        check(report.Contains("one test flag")&&report.Contains("67.19")&&!report.Contains("212.12")&&report.Contains("\"frames\":42")&&report.Contains("\"pending\":0")&&
            !report.Contains("PRIVATE")&&!report.Contains(writing.Text)&&!report.Contains("SECRET")&&!report.Contains("file.wav")&&!report.Contains("record-studio"),
            "Report allows only explicit notes, numeric UI metrics and sanitised history, with no document, paths or device payload");
    }
}
