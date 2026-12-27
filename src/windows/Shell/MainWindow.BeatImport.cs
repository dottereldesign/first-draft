using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    CancellationTokenSource? beatImport;
    bool beatToolsReady=BeatImportTools.Local.Installed;

    async Task<object> ImportYouTubeBeat(JsonElement args)
    {
        string url=YouTubeBeat.VideoUrl(S(args,"url"));
        using var cancel=new CancellationTokenSource();
        var folder=Directory.CreateTempSubdirectory("FirstDraft-Beat-");
        beatImport=cancel;
        var progress=new Progress<string>(message=>
        {
            if(!closing&&beatImport==cancel&&!cancel.IsCancellationRequested)
                Post(new{type="beatImportProgress",message});
        });
        try
        {
            engine!.Stop();
            var prepared=await Task.Run(()=>YouTubeBeat.PrepareAsync(url,folder.FullName,BeatImportTools.Local,progress,cancel.Token),cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            // No awaits between the final cancellation check and the metadata commit.
            // The old song remains selected if preparation or the atomic save fails.
            var project=prepared.Project;
            store.CommitImport(project,Path.Combine(folder.FullName,"beat.wav"),moveTemporaryFile:true);
            StopRemoteStudioIfChanged("record",project.Id);
            CancelRecordTool();
            engine.ResetPosition();engine.ArmRecent(false);engine.Monitor=false;
            currentTake=null;writingTakeId=null;comparison=null;
            cache.Clear();vocalCache.Clear();CacheAudio(project.BeatFile,prepared.Audio);
            mode="record";timer.Interval=100;
            return new{project.Id,project.Name,cancelled=false};
        }
        catch(OperationCanceledException) when(cancel.IsCancellationRequested){return new{cancelled=true};}
        catch(OperationCanceledException){throw new InvalidOperationException("The import timed out. Please try again.");}
        finally
        {
            beatImport=null;
            beatToolsReady=BeatImportTools.Local.Installed;
            try{folder.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
