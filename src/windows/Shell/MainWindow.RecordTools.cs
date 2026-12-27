using System.Text.Json;
using NAudio.Wave;

namespace MusicLab;

public sealed partial class MainWindow
{
    readonly AudioJobs audioJobs=new();
    CancellationTokenSource? recordToolCancel;
    Task recordToolTask=Task.CompletedTask;
    string recordToolStatus="",recordToolKind="";
    AudioSourceRegion? recordToolSource;
    TakeTranscript? transcriptCandidate;
    MelodyDocument? melodyCandidate;
    AudioData? melodyPreview;
    string? recordToolDirectory;
    RecordEngines? recordEngines;
    void CancelRecordTool(){recordToolCancel?.Cancel();audioJobs.Cancel();}
    object ToolStatus()=>new{running=!recordToolTask.IsCompleted,status=recordToolStatus,kind=recordToolKind,transcript=transcriptCandidate,melody=melodyCandidate,source=recordToolSource};
    async Task<(bool Handled,object? Result)> HandleRecordTools(string command,JsonElement a,Project? p)
    {
        if(command is "recentArm" or "recentKeep")
        {
            if(p==null)throw new InvalidOperationException("Open a song first.");
            if(command=="recentArm")
            {
                CancelRecordTool();
                engine!.ArmRecent(B(a,"armed"),store.Data.Settings.OffsetMs,(int)N(a,"seconds",10));
                return(true,new{armed=engine.RecentArmed});
            }
            if(TryRemoteRecordTransport(out _,out _))throw new InvalidOperationException("Remember currently captures this computer's microphone. Switch to desktop playback first.");
            var snapshot=engine!.KeepRecent();
            var kept=DerivedAudio.Keep(store,p,new AudioData(snapshot.Samples,snapshot.Rate,1),snapshot.SongStart,"Remembered phrase",new(){Kind="recent"},timingWarning:snapshot.TimingWarning);
            engine.CommitRecent(snapshot);
            undo.Push(()=>{kept.Deleted=true;kept.Included=false;});
            return(true,new{kept.Id});
        }
        if(!command.StartsWith("tools",StringComparison.Ordinal))return(false,null);
        if(command=="toolsStatus")return(true,ToolStatus());
        if(command=="toolsCancel"){CancelRecordTool();transcriptCandidate=null;melodyCandidate=null;melodyPreview=null;return(true,null);}
        if(p==null)throw new InvalidOperationException("Open a song first.");
        if(command=="toolsRun")
        {
            if(!recordToolTask.IsCompleted)throw new InvalidOperationException("Cancel the current task first.");
            if(engine!.RecentArmed)throw new InvalidOperationException("Turn Remember off before processing a take.");
            string kind=S(a,"kind");if(kind is not ("whisper" or "pitch"))throw new InvalidOperationException("This tool is not available.");
            var take=p.Takes.Find(x=>x.Id==S(a,"id")&&!x.Deleted)??throw new InvalidDataException("Take not found.");
            var selected=Json.Clone(take);if(kind=="whisper"&&!B(a,"clean"))selected.UseClean=false;
            var source=DerivedAudio.Select(store,p,selected,N(a,"first",take.TrimStart),N(a,"last",take.TrimEnd));
            if(source.Duration>600)throw new InvalidOperationException("Select a phrase shorter than ten minutes.");
            recordToolCancel?.Dispose();recordToolCancel=new();recordToolSource=source;recordToolKind=kind;transcriptCandidate=null;melodyCandidate=null;melodyPreview=null;
            recordToolTask=RunRecordTool(kind,source,S(a,"language","auto"),recordToolCancel.Token);return(true,ToolStatus());
        }
        if(!recordToolTask.IsCompleted)throw new InvalidOperationException("Wait for the current task to finish.");
        if(command=="toolsOpen")
        {
            var take=p.Takes.Find(x=>x.Id==S(a,"id")&&!x.Deleted)??throw new InvalidDataException("Take not found.");
            transcriptCandidate=take.Transcript==null?null:Json.Clone(take.Transcript);melodyCandidate=take.Melody==null?null:Json.Clone(take.Melody);recordToolSource=transcriptCandidate?.Source??take.Derivation?.Sources.FirstOrDefault();melodyPreview=null;return(true,ToolStatus());
        }
        var region=recordToolSource??throw new InvalidOperationException("Select a take and run a tool first.");
        var owner=store.Data.Projects.Find(x=>x.Id==region.ProjectId)??throw new InvalidOperationException("The source song was removed.");
        var original=owner.Takes.Find(x=>x.Id==region.TakeId&&!x.Deleted);
        if(owner.Id!=p.Id)throw new InvalidOperationException("Return to the source song first.");
        if(command=="toolsSaveTranscript")
        {
            if(original==null)throw new InvalidOperationException("Restore the source take before saving its words.");
            var candidate=transcriptCandidate??throw new InvalidOperationException("No transcript to save.");
            var corrections=a.GetProperty("corrections").Deserialize<List<string>>(Json.Options)??[];
            if(corrections.Count!=candidate.Segments.Count||corrections.Any(x=>x==null||x.Length>10000))throw new InvalidDataException("Invalid transcript edits.");
            DerivedAudio.Load(store,region);RememberTake(owner,original);var saved=Json.Clone(candidate);
            for(int i=0;i<saved.Segments.Count;i++)saved.Segments[i].Correction=corrections[i];original.Transcript=saved;store.Save();transcriptCandidate=Json.Clone(saved);return(true,null);
        }
        if(command=="toolsMelodyPreview")
        {
            var doc=a.GetProperty("melody").Deserialize<MelodyDocument>(Json.Options)??throw new InvalidDataException("Invalid notes.");
            Melody.Validate(doc,region.Duration);melodyCandidate=Json.Clone(doc);melodyPreview=await Task.Run(()=>Melody.Render(doc,region.Duration));
            engine!.Play(new MixSnapshot(Audio(p.BeatFile),p.BeatGain,[new Voice(melodyPreview,region.SongStart,0,melodyPreview.Duration,1){Instrument=true}],p.VocalGain),Math.Max(0,region.SongStart),Math.Min(p.Duration,region.SongEnd));playKind="instrument";return(true,null);
        }
        if(command=="toolsMelodyKeep")
        {
            var edited=a.GetProperty("melody").Deserialize<MelodyDocument>(Json.Options);
            if(melodyPreview==null||melodyCandidate==null||Json.Encode(edited)!=Json.Encode(melodyCandidate))throw new InvalidOperationException("Preview the current notes before keeping them.");
            DerivedAudio.Load(store,region);var child=DerivedAudio.Keep(store,p,melodyPreview,region.SongStart,"Melody - "+melodyCandidate.Instrument,new(){Kind="midi",Revision=melodyCandidate.Revision,Sources=[region]},"instrument",melodyCandidate);
            undo.Push(()=>{child.Deleted=true;child.Included=false;});melodyPreview=null;return(true,new{child.Id});
        }
        if(command=="toolsMidiExport")
        {
            var doc=a.GetProperty("melody").Deserialize<MelodyDocument>(Json.Options)??throw new InvalidDataException("Invalid notes.");
            double bpm=N(a,"bpm",p.Bpm);using var dialog=new SaveFileDialog{Filter="MIDI file|*.mid",FileName=DerivedAudioName(original?.Name??"Melody")+".mid"};if(dialog.ShowDialog(this)!=DialogResult.OK)return(true,null);
            string destination=Path.GetFullPath(dialog.FileName);if(destination.StartsWith(store.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Export outside the managed library.");
            string temp=destination+"."+Guid.NewGuid().ToString("N")+".partial";try{using(var file=File.Create(temp))Melody.Export(file,doc,region.Duration,bpm,B(a,"songPosition")?region.SongStart:0);File.Move(temp,destination,true);}finally{if(File.Exists(temp))File.Delete(temp);}return(true,null);
        }
        return(false,null);
    }
    static string DerivedAudioName(string name)=>ProducerExport.SafeName(name);
    async Task RunRecordTool(string kind,AudioSourceRegion source,string language,CancellationToken token)
    {
        try
        {
            recordToolStatus="Preparing local audio…";recordEngines??=new();await recordEngines.Install(kind,audioJobs,message=>recordToolStatus=message,token);
            recordToolDirectory=store.PathFor("cache/record-jobs/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(recordToolDirectory);
            string input=Path.Combine(recordToolDirectory,"input.wav");
            await Task.Run(()=>
            {
                var audio=DerivedAudio.Load(store,source);const int rate=16000;using var writer=new WaveFileWriter(input,new WaveFormat(rate,16,1));
                for(int i=0;i<(int)Math.Round(source.Duration*rate);i++){if(i%4096==0)token.ThrowIfCancellationRequested();double time=source.First/(double)source.Rate+i/(double)rate,value=0;for(int c=0;c<audio.Channels;c++)value+=audio.At(time,c)/audio.Channels;writer.WriteSample((float)Math.Clamp(value,-1,1));}
            },token);
            string root=recordEngines.DirectoryFor(kind),output=Path.Combine(recordToolDirectory,"result");recordToolStatus=kind=="whisper"?"Finding the words on this computer…":"Finding the notes on this computer…";
            if(kind=="whisper")
            {
                if(language.Length>8||language.Any(c=>!char.IsAsciiLetter(c)&&c!='-'))throw new InvalidDataException("Invalid language code.");
                await audioJobs.Run(Path.Combine(root,"Release","whisper-cli.exe"),["-m",Path.Combine(root,"ggml-base.bin"),"-f",input,"-l",language,"-oj","-of",output,"-t","4"],root,token);
                using var json=JsonDocument.Parse(await File.ReadAllTextAsync(output+".json",token));var segments=new List<TranscriptSegment>();
                foreach(var segment in json.RootElement.GetProperty("transcription").EnumerateArray())
                {
                    string text=segment.GetProperty("text").GetString()?.Trim()??"";var offsets=segment.GetProperty("offsets");double start=offsets.GetProperty("from").GetDouble()/1000,end=offsets.GetProperty("to").GetDouble()/1000;
                    if(text.Length>0&&!text.StartsWith('[')&&!text.StartsWith('(')&&start<source.Duration)segments.Add(new(){Start=Math.Max(0,start),End=Math.Clamp(end,start,source.Duration),Text=text});
                }
                token.ThrowIfCancellationRequested();transcriptCandidate=new(){Source=source,Language=language,Revision=recordEngines.Revision(kind),Segments=segments};
            }
            else
            {
                await audioJobs.Run(Path.Combine(root,"python.exe"),["-X","utf8",Path.Combine(AppContext.BaseDirectory,"tools","pitch-worker.py"),input,output+".json"],root,token);
                var doc=Json.Decode<MelodyDocument>(await File.ReadAllTextAsync(output+".json",token));Melody.Validate(doc,source.Duration);token.ThrowIfCancellationRequested();melodyCandidate=doc;
            }
            recordToolStatus="Ready to review. The original is unchanged.";
        }
        catch(OperationCanceledException){recordToolStatus="Cancelled. Your recording is unchanged.";transcriptCandidate=null;melodyCandidate=null;}
        catch(Exception ex){recordToolStatus="Could not finish: "+ex.Message;AppLog.Error("record-tool",ex);}
        finally{if(recordToolDirectory!=null&&Directory.Exists(recordToolDirectory))try{Directory.Delete(recordToolDirectory,true);}catch(IOException){}recordToolDirectory=null;}
    }
}
