using System.Security.Cryptography;
using System.Text.Json;

namespace MusicLab;

internal static class StudioSync
{
    internal static string MixId(Project project)
    {
        var takes=project.Takes.Where(t=>!t.Deleted&&t.Included)
            .Select(t=>new{t.Id,t.Name,t.Start,t.TrimStart,t.TrimEnd,t.Gain,t.Effects,t.Role,t.UseClean,t.CleanFile,t.File});
        var mix=JsonSerializer.SerializeToUtf8Bytes(new{project.Bpm,project.VocalGain,takes});
        return Convert.ToHexString(SHA256.HashData(mix));
    }

    internal static object[] Takes(Project project)=>project.Takes.Where(t=>!t.Deleted)
        .Select(t=>new{id=t.Id,name=t.Name,recordedBpm=t.RecordedBpm,included=t.Included,audioId=string.IsNullOrEmpty(t.RemoteUploadId)?t.Id:t.RemoteUploadId,
            writingId=t.AssignedWritingId??t.DraftWritingId??t.WritingId??"",
            start=Math.Max(0,t.Start+t.TrimStart),duration=Math.Max(0,t.TrimEnd-t.TrimStart)}).ToArray();

    internal static string TakeRevision(Project project)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Takes(project))));

    internal static void Move(Project project,Take moving,int destination)
    {
        var live=project.Takes.Where(t=>!t.Deleted).ToList();
        if(destination<0||destination>=live.Count||!live.Remove(moving))
            throw new InvalidOperationException("The take list changed.");
        live.Insert(destination,moving);
        int next=0;
        for(int i=0;i<project.Takes.Count;i++)
            if(!project.Takes[i].Deleted)project.Takes[i]=live[next++];
    }

    internal static object Snapshot(Project project,List<Writing> writings,string? activeWritingId,string previousRevision,string previousTakes="")
    {
        var live=project.Takes.Where(t=>!t.Deleted).ToArray();
        var ids=new List<string?>{project.WritingId};
        foreach(var take in live)ids.Add(take.AssignedWritingId??take.DraftWritingId??take.WritingId);
        var pages=ids.OfType<string>().Distinct().Select(id=>writings.Find(w=>w.Id==id)).OfType<Writing>().ToArray();
        // A recording creates a draft and may select it as the song writing.
        // Prefer a deliberately assigned page when that happens.
        var assigned=live.OrderByDescending(t=>t.Included).Select(t=>t.AssignedWritingId)
            .FirstOrDefault(id=>id!=null&&pages.Any(w=>w.Id==id&&!string.IsNullOrWhiteSpace(w.Text)));
        bool generated=project.WritingId==null||live.Any(t=>t.DraftWritingId==project.WritingId);
        var current=activeWritingId??(generated?assigned:null)??project.WritingId??assigned;
        // Only linked writings are eligible, never the library-wide active draft.
        string revision=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
            current,pages=pages.Select(w=>new{w.Id,w.Updated.Ticks,w.OriginalBpm})})));
        string mixId=MixId(project);
        var rows=Takes(project);
        var takeRevision=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        var takes=previousTakes==takeRevision?null:rows;
        if(revision==previousRevision)return new{mixId,takes,takeRevision,name=project.Name,bpm=project.Bpm,beatGain=project.BeatGain};
        return new{mixId,takes,takeRevision,name=project.Name,bpm=project.Bpm,beatGain=project.BeatGain,revision,active=current??"",
            pages=pages.Select(w=>new{id=w.Id,title=w.Title,originalBpm=w.OriginalBpm,text=w.Text,lines=w.Lines.Select(l=>new{id=l.Id,syllables=l.Syllables,alternatives=l.Alternatives})})};
    }
}
