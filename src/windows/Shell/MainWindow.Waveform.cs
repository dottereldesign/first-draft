using System.Diagnostics;
using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    readonly SemaphoreSlim waveformSlot=new(1,1);
    CancellationTokenSource? detailRequest;

    // Resolve paths and grab references to immutable audio on the UI thread.
    // A worker may still be running while the user trims, switches or records.
    // Never let it read a changing project or update the playback dictionary.
    sealed record WaveSource(string Path, AudioData? Cached)
    {
        public WaveformData Read(double start,double end,int count,CancellationToken token,bool beatDisplay=false)
        {
            token.ThrowIfCancellationRequested();
            return (Cached??AudioData.Load(Path,token)).WaveformRange(start,end,count,token,beatDisplay);
        }
    }
    sealed record WaveClip(string Id,WaveSource Audio,double Offset,double Start,double End);
    WaveSource SourceForDetail(string relative)=>new(store.PathFor(relative),cache.GetValueOrDefault(relative));

    async Task HandleWaveform(JsonElement message)
    {
        string id=S(message,"id");var watch=Stopwatch.StartNew();
        detailRequest?.Cancel();
        using var request=detailRequest=new CancellationTokenSource();
        var token=request.Token;
        bool entered=false;
        try
        {
            var args=message.GetProperty("args");
            var project=store.Current;
            if(closing||mode!="record"||project==null||project.Id!=S(args,"projectId")||engine?.IsRecording==true)
            {
                Post(new{type="result",id});return;
            }
            var projectId=project.Id;
            var start=Math.Clamp(N(args,"start"),0,project.Duration);
            var end=Math.Clamp(N(args,"end",project.Duration),start,project.Duration);
            bool fullBeat=B(args,"fullBeat");
            int count=(int)Math.Clamp(N(args,"count",800),32,4096);
            var requested=args.GetProperty("takeIds").EnumerateArray().Take(64).Select(x=>x.GetString()).ToHashSet();
            var beat=SourceForDetail(project.BeatFile);
            var clips=project.Takes.Where(t=>requested.Contains(t.Id))
                .Select(t=>new WaveClip(t.Id,SourceForDetail(TakeAudioFile(t)),t.Start,
                    Math.Max(start,t.Start+t.TrimStart),Math.Min(end,t.Start+t.TrimEnd))).Where(c=>c.End>c.Start).ToArray();
            await waveformSlot.WaitAsync(token);entered=true;
            var result=await Task.Run(()=>
            {
                var overview=beat.Read(start,end,fullBeat?32768:count,token,beatDisplay:true);
                var takes=clips.Select(clip=>
                {
                    int size=Math.Clamp((int)Math.Ceiling(count*(clip.End-clip.Start)/Math.Max(.001,end-start)),32,count);
                    var wave=clip.Audio.Read(clip.Start-clip.Offset,clip.End-clip.Offset,size,token);
                    return new{clip.Id,clip.Start,clip.End,peaks=CompactPeaks(wave.Peaks),wave.Spectrum};
                }).ToArray();
                return new{projectId,start,end,beat=CompactPeaks(overview.Peaks),beatSpectrum=overview.Spectrum,beatRms=overview.Rms,takes};
            },token);
            token.ThrowIfCancellationRequested();
            Post(new{type="result",id,result});
            StudioTrace.Timing("waveform",watch.Elapsed.TotalMilliseconds);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested)
        {
            if(!closing)Post(new{type="result",id});
        }
        catch(Exception ex)
        {
            // A missing file must not make the existing overview unusable.
            AppLog.Error("waveform",ex);
            if(!closing)Post(new{type="result",id});
        }
        finally
        {
            if(entered)waveformSlot.Release();
            if(ReferenceEquals(detailRequest,request))detailRequest=null;
        }
    }
}
