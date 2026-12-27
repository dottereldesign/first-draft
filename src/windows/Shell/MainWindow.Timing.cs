using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    CancellationTokenSource? checkingTiming;
    async Task<object> CheckTiming(JsonElement args)
    {
        var settings=store.Data.Settings;
        if(S(args,"pair")!=settings.Pair)throw new InvalidOperationException("Your devices changed. Check the current pair again.");
        using var cancel=new CancellationTokenSource();
        checkingTiming=cancel;
        try
        {
            var measured=await engine!.MeasureTimingAsync(cancel.Token);
            return new{measured.Reliable,measured.DelayMs,measured.SpreadMs,measured.Matches,pair=settings.Pair};
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){return new{cancelled=true};}
        finally{checkingTiming=null;}
    }

    void TakeTiming(Project? project,JsonElement args,bool preview)
    {
        if(project==null||project.Id!=S(args,"projectId")||mode!="record")
            throw new InvalidOperationException("Open the take in Record first.");
        var take=project.Takes.Find(t=>t.Id==S(args,"id")&&!t.Deleted)
            ??throw new InvalidOperationException("This take is no longer available.");
        if(take.TimingCorrectionMs!=N(args,"previousMs",double.NaN))
            throw new InvalidOperationException("This take changed. Close the details and open them again.");
        var adjusted=take.WithTimingCorrection(N(args,"ms",double.NaN));
        var range=PlaybackMix.Range(project,adjusted);
        if(preview)
        {
            var mix=Mix(project,"take",adjusted);
            engine!.Play(mix,Math.Max(0,range.Start-.6),Math.Min(project.Duration,range.End+.25));
            currentTake=take.Id;playKind="timingPreview";
            return;
        }
        engine!.Stop();
        if(take.TimingCorrectionMs==adjusted.TimingCorrectionMs)return;
        double start=take.Start;
        double? original=take.UnadjustedStart;
        take.Start=adjusted.Start;take.UnadjustedStart=adjusted.UnadjustedStart;
        try{store.Save();}
        catch{take.Start=start;take.UnadjustedStart=original;throw;}
        undo.Push(()=>
        {
            var saved=store.Data.Projects.Find(p=>p.Id==project.Id)?.Takes.Find(t=>t.Id==take.Id);
            if(saved!=null){saved.Start=start;saved.UnadjustedStart=original;}
        });
    }
}
