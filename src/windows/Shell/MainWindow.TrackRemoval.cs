using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    void RemoveLibraryTracks(JsonElement tracks)
    {
        var data = store.Data;
        var keys = tracks.EnumerateArray().Select(x => (S(x,"kind"), S(x,"id"))).ToHashSet();
        var projects = data.Projects.Select((item,index) => (item,index))
            .Where(x => keys.Contains(("project",x.item.Id))).ToList();
        var songs = data.Inspirations.Select((item,index) => (item,index))
            .Where(x => keys.Contains(("inspo",x.item.Id))).ToList();
        if(keys.Count == 0 || projects.Count + songs.Count != keys.Count)
            throw new InvalidOperationException("The library changed. Select the tracks again.");

        var previous = data.CurrentProjectId;
        var removed = projects.Select(x => x.item.Id).ToHashSet();
        var links = data.VideoPlans.Where(v => v.LinkedProjectId != null && removed.Contains(v.LinkedProjectId))
            .Select(v => (plan:v, id:v.LinkedProjectId)).ToList();
        void Restore()
        {
            foreach(var (item,index) in projects) data.Projects.Insert(Math.Min(index,data.Projects.Count),item);
            foreach(var (item,index) in songs) data.Inspirations.Insert(Math.Min(index,data.Inspirations.Count),item);
            foreach(var (plan,id) in links) if(plan.LinkedProjectId == null) plan.LinkedProjectId = id;
            if(previous != null && removed.Contains(previous)) data.CurrentProjectId = previous;
        }

        engine!.Stop();
        StopRemoteStudio();
        StopPhoneShare();
        foreach(var (plan,_) in links) plan.LinkedProjectId = null;
        data.Projects.RemoveAll(x => removed.Contains(x.Id));
        data.Inspirations.RemoveAll(x => keys.Contains(("inspo",x.Id)));
        if(previous != null && removed.Contains(previous)) data.CurrentProjectId = data.Projects.FirstOrDefault()?.Id;
        try
        {
            LibraryValidation.Check(data);
            store.Save();
        }
        catch
        {
            Restore();
            throw;
        }
        libraryPlayingId = libraryPlayingKind = libraryPlayingTitle = null;
        libraryPlayingDuration = 0;
        currentTake = writingTakeId = null;
        comparison = null;
        undo.Push(Restore);
    }

    void TrashSelectedTakes(JsonElement args)
    {
        var project = store.Current;
        if(project == null || project.Id != S(args,"projectId") || engine!.IsRecording || mode != "record")
            throw new InvalidOperationException("Finish recording and select takes in the current project.");
        var ids = args.GetProperty("ids").EnumerateArray().Select(id => id.GetString()).ToHashSet();
        var takes = project.Takes.Where(t => !t.Deleted && ids.Contains(t.Id))
            .Select(t => (take:t, included:t.Included)).ToList();
        if(takes.Count == 0 || takes.Count != ids.Count)
            throw new InvalidOperationException("The takes changed. Select them again.");
        void Restore()
        {
            foreach(var (take,included) in takes)
            {
                take.Deleted = false;
                take.Included = included;
            }
        }
        engine.Stop();
        foreach(var (take,_) in takes)
        {
            take.Deleted = true;
            take.Included = false;
        }
        try { store.Save(); }
        catch { Restore(); throw; }
        if(ids.Contains(writingTakeId)) writingTakeId = null;
        if(ids.Contains(currentTake)) currentTake = null;
        undo.Push(Restore);
    }
}
