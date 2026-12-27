using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    // Starting, pausing and seeking a preview only changes the player. Avoid
    // serializing every project, reference, cover and tag on each interaction.
    object LibraryPlayerState()=>new{id=libraryPlayingId,kind=libraryPlayingKind,title=libraryPlayingTitle,duration=libraryPlayingDuration};

    void ClearLibraryPlayer()
    {
        libraryPlayingId=libraryPlayingKind=libraryPlayingTitle=null;
        libraryPlayingDuration=0;
    }

    // Show the song's writing first, followed by distinct, non-empty take links.
    // Deleted takes, old snapshots and unused automatic drafts stay out of the book.
    static IEnumerable<(Writing Note,string Source,double Tempo)> LibraryWritingLinks(
        Project project,IReadOnlyDictionary<string,Writing> notes)
    {
        var seen=new HashSet<string>();
        if(project.WritingId is string id&&notes.TryGetValue(id,out var main)&&!string.IsNullOrWhiteSpace(main.Text))
        {
            seen.Add(id);
            yield return (main,"Song",main.OriginalBpm>0?main.OriginalBpm:project.Bpm);
        }
        foreach(var take in project.Takes)
        {
            if(take.Deleted)continue;
            // Match the live Studio sidebar. An explicit assignment supersedes
            // the take's automatic draft, and recorded word snapshots stay frozen.
            var link=take.AssignedWritingId??take.DraftWritingId;
            if(link==null||!seen.Add(link)||!notes.TryGetValue(link,out var note)||string.IsNullOrWhiteSpace(note.Text))continue;
            yield return (note,take.Name,note.OriginalBpm>0?note.OriginalBpm:take.RecordedBpm>0?take.RecordedBpm:project.Bpm);
        }
    }

    void ShowLibraryWriting(Project song,string id)
    {
        if(string.IsNullOrEmpty(id))return;
        if(song.WritingId!=id)
        {
            var take=song.Takes.Find(t=>!t.Deleted&&(t.AssignedWritingId??t.DraftWritingId)==id);
            if(take==null)return;
            auditionLyricsTakeId=writingTakeId=take.Id;
        }
        song.LyricsVisible=true;
    }

    static object LibrarySummary(Project p,IReadOnlyDictionary<string,Writing> notes)
    {
        var linked=LibraryWritingLinks(p,notes).ToList();
        var first=linked.FirstOrDefault();
        var latest=p.Takes.Where(t=>!t.Deleted).MaxBy(t=>t.Created);
        var recent=linked.Select(l=>l.Note.Updated).Append(latest?.Created??default).Append(p.Metadata?.Updated??default).Max();
        string excerpt=first.Note?.Text.Trim()??"";
        if(excerpt.Length>300)excerpt=excerpt[..(char.IsHighSurrogate(excerpt[299])?299:300)].TrimEnd()+"…";
        return new {scale=p.Analysis?.Scale,estimated=p.BpmEstimated,latest=latest?.Name,
            favourites=p.Takes.Count(t=>t.Favourite&&!t.Deleted),notes=linked.Count,title=first.Note?.Title,
            excerpt,tempo=first.Tempo,recent=recent==default?(DateTime?)null:recent};
    }

    object LibraryLyrics(JsonElement args)
    {
        if(mode!="library")return Array.Empty<object>();
        string id=S(args,"id");
        if(S(args,"kind")=="inspo")
        {
            var reference=store.Data.Inspirations.Find(x=>x.Id==id);
            if(reference==null||string.IsNullOrWhiteSpace(reference.Lyrics))return Array.Empty<object>();
            return new[]{new{id,title="Lyrics",text=reference.Lyrics,source="Inspo",tempo=0}};
        }
        var project=store.Data.Projects.Find(p=>p.Id==id);
        if(project==null)return Array.Empty<object>();
        return LibraryWritingLinks(project,store.Data.Writings.ToDictionary(w=>w.Id))
            .Select(l=>new{l.Note.Id,l.Note.Title,l.Note.Text,l.Source,l.Tempo}).ToArray();
    }

    // Requested in small batches as waveforms enter the viewport. Use the
    // saved analysis only. Browsing never opens or decodes an audio file.
    object LibraryWaves(JsonElement args)
    {
        var result=new List<object>();
        if(mode!="library")return result;
        foreach(var track in args.GetProperty("tracks").EnumerateArray().Take(16))
        {
            string id=S(track,"id"),kind=S(track,"kind");
            if(kind=="project"&&store.Data.Projects.Find(p=>p.Id==id) is {} project)
                result.Add(new{id,kind,peaks=CompactPeaks(project.Peaks),project.Spectrum});
            else if(kind=="inspo"&&store.Data.Inspirations.Find(s=>s.Id==id) is {} song)
                result.Add(new{id,kind,peaks=CompactPeaks(song.AudioPeaks),spectrum=song.AudioSpectrum});
        }
        return result;
    }
}
