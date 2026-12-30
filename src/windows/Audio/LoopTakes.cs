using NAudio.Wave;

namespace MusicLab;

// Persist the region with the capture journal. An interrupted loop recording
// can be recovered even if the project loop was edited after the session.
public sealed record RecordingLoop(double Start,double End,double Period);

internal static class LoopTakes
{
    internal static IEnumerable<(long Frames,double Start)> Boundaries(long frames,int rate,double first,RecordingLoop loop)
    {
        if(rate<1||frames<0||!(loop.End>loop.Start)||!(loop.Period>0)||!double.IsFinite(first+loop.Period))
            throw new InvalidDataException("Choose a valid recording loop.");
        if(first>=loop.End)first=loop.Start+(first-loop.Start)%(loop.End-loop.Start);
        double start=first;
        // Round absolute positions, not each interval. A fractional sample
        // must not accumulate into an audible timing error across many passes.
        long position=0;
        for(int pass=1;position<frames;pass++){
            long boundary=(long)Math.Round((loop.Start+pass*loop.Period-first)*rate);
            long end=Math.Min(frames,Math.Max(position+1,boundary));
            yield return (end-position,start);
            position=end;start=loop.Start;
        }
    }

    internal static List<Take> Split(LibraryStore store,Take original)
    {
        var loop=original.RecordingLoop??throw new ArgumentException("Missing loop");
        var result=new List<Take>();
        using var source=new WaveFileReader(store.PathFor(original.File));
        int width=source.WaveFormat.BlockAlign,rate=source.WaveFormat.SampleRate;
        var buffer=new byte[65536];
        foreach(var (frames,start) in Boundaries(source.Length/width,rate,original.Start,loop)){
            var take=Json.Clone(original);
            int pass=result.Count+1;
            // The first ID doubles as our recovery marker. File names are
            // deterministic on retry and never overwrite the continuous WAV.
            if(pass>1)take.Id=Guid.NewGuid().ToString("N");
            take.RecordingLoop=null;
            take.File=Path.ChangeExtension(original.File,null)+$"-pass-{pass:D3}.wav";
            take.Name=original.Name+$" · Pass {pass}";
            take.Start=start;take.Anchor=pass==1?original.Anchor:loop.Start;
            take.Included=false;
            take.AssignedWritingId=original.WritingId;
            string path=store.PathFor(take.File),temp=path+".partial";
            try{
                using(var output=new WaveFileWriter(temp,source.WaveFormat)){
                    for(long left=frames*width;left>0;){
                        int count=source.Read(buffer,0,(int)Math.Min(buffer.Length,left));
                        if(count<=0)throw new EndOfStreamException();
                        output.Write(buffer,0,count);left-=count;
                    }
                }
                File.Move(temp,path,true);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            var audio=AudioData.Load(path);
            var wave=audio.Waveform();
            take.Duration=take.TrimEnd=audio.Duration;take.Peaks=wave.Peaks;take.Spectrum=wave.Spectrum;
            result.Add(take);
        }
        return result;
    }
}

public sealed partial class LibraryStore
{
    internal void CommitLoop(Project project,Take original,List<Take> passes)
    {
        if(passes.Count==0)throw new InvalidDataException("No microphone samples arrived.");
        if(project.Takes.Any(t=>t.Id==original.Id))throw new InvalidOperationException("This loop has already been saved.");
        foreach(var take in passes)project.Takes.Insert(0,take);
        try{Save();}
        catch{project.Takes.RemoveAll(passes.Contains);throw;}
        DiscardJournal(original);
        // Every frame now belongs to one of the saved passes.
        try{File.Delete(PathFor(original.File));}catch(IOException){}
    }
}
