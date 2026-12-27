namespace MusicLab;

public sealed record WritingLinkChange(string ProjectId, string? PreviousWritingId, bool Linked, string? TakeId=null);

public sealed partial class LibraryStore
{
    // This is the writing's reusable tempo. Recording snapshots and song
    // analysis stay intact even when this writing is linked to several beats.
    public void SetWritingTempo(string writingId,double bpm)
    {
        if(!double.IsFinite(bpm)||bpm<1||bpm>300||Math.Round(bpm,1)!=bpm)
            throw new InvalidDataException("Enter a BPM from 1 to 300 with up to one decimal place.");
        lock(gate)
        {
            var note=Data.Writings.Find(w=>w.Id==writingId)
                ?? throw new InvalidOperationException("That writing is no longer available.");
            if(note.OriginalBpm==bpm)return;
            var previous=(note.OriginalBpm,note.Updated);
            try
            {
                note.OriginalBpm=bpm;
                note.Updated=DateTime.UtcNow;
                Save();
            }
            catch
            {
                (note.OriginalBpm,note.Updated)=previous;
                throw;
            }
        }
    }

    // Keep recording snapshots and private drafts independent from shared links.
    public void UpdateWritingLinks(string writingId, IReadOnlyList<WritingLinkChange> changes)
    {
        lock(gate)
        {
            var note=Data.Writings.Find(w=>w.Id==writingId)
                ?? throw new InvalidOperationException("That writing is no longer available.");
            if(changes.Count==0)throw new InvalidDataException("Choose songs or takes to update.");

            var projects=Data.Projects.ToDictionary(p=>p.Id);
            var seen=new HashSet<(string,string?)>();
            var pending=new List<(Project Project,Take? Take,WritingLinkChange Change)>();
            foreach(var change in changes)
            {
                if(change==null||string.IsNullOrWhiteSpace(change.ProjectId)||
                   !projects.TryGetValue(change.ProjectId,out var project)||!seen.Add((project.Id,change.TakeId)))
                    throw new InvalidOperationException("Reopen the links and check your selection.");
                var take=change.TakeId==null?null:project.Takes.Find(t=>t.Id==change.TakeId&&!t.Deleted);
                var before=take==null?project.WritingId:take.AssignedWritingId;
                if((change.TakeId!=null&&take==null)||before!=change.PreviousWritingId||(!change.Linked&&before!=writingId))
                    throw new InvalidOperationException("Links changed. Close this window and open it again.");
                pending.Add((project,take,change));
            }
            var previousActive=Data.ActiveWritingId;
            var previousBpm=note.OriginalBpm;
            void Apply(bool restore)
            {
                foreach(var (project,take,change) in pending)
                {
                    var id=restore?change.PreviousWritingId:change.Linked?writingId:null;
                    if(take==null)project.WritingId=id;
                    else take.AssignedWritingId=id;
                }
            }
            try
            {
                Apply(false);
                if(pending.Any(item=>item.Take==null&&item.Project.Id==Data.CurrentProjectId))Data.ActiveWritingId=writingId;
                if(previousBpm<=0)note.OriginalBpm=WritingTempos().GetValueOrDefault(writingId);
                Save();
            }
            catch
            {
                note.OriginalBpm=previousBpm;
                Data.ActiveWritingId=previousActive;
                Apply(true);
                throw;
            }
        }
    }

    // Older takes predate tempo snapshots. Use the earliest known recording,
    // even when the same writing is later used on another beat.
    public Dictionary<string,double> WritingTempos()
    {
        var tempos=new Dictionary<string,double>();
        foreach(var (project,take) in Data.Projects.SelectMany(p=>p.Takes.Select(t=>(p,t))).OrderBy(x=>x.t.Created))
        {
            double bpm=take.RecordedBpm>0?take.RecordedBpm:project.Bpm;
            if(bpm<=0)continue;
            if(take.AssignedWritingId!=null)tempos.TryAdd(take.AssignedWritingId,bpm);
            if(take.DraftWritingId!=null)tempos.TryAdd(take.DraftWritingId,bpm);
            if(take.WritingId!=null)tempos.TryAdd(take.WritingId,bpm);
        }
        return tempos;
    }
}
