namespace MusicLab;

// A manual file check only stats paths referenced by the library. It never
// decodes recordings, scans for unrelated files, writes or removes anything.
internal static class LibraryHealth
{
    internal sealed record Group(string Kind,int Count,int Unavailable,long Bytes);
    internal sealed record Result(DateTimeOffset At,int Count,int Unavailable,long Bytes,Group[] Groups);

    public static Task<Result> CheckFiles(LibraryStore library)
    {
        var data=library.Data;
        // Snapshot references on the UI thread. Enumerating mutable takes or
        // lyrics from the worker would race edits while the check is running.
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Add(string kind,string? relative)
        {
            if(!string.IsNullOrWhiteSpace(relative))files.TryAdd(relative.Replace('\\','/'),kind);
        }
        foreach(var project in data.Projects)
        {
            Add("Instrumentals",project.BeatFile);Add("Artwork",project.Metadata?.CoverFile);
            foreach(var take in project.Takes)
            {
                Add(take.Deleted?"Trash":"Takes",take.File);Add("Speaker Clean",take.CleanFile);
            }
            foreach(var pad in project.PhonePads)Add("Archived media",pad.File);
        }
        foreach(var song in data.Inspirations)
        {
            Add("Reference audio",song.AudioFile);Add("Artwork",song.CoverFile);Add("Artwork",song.Metadata?.CoverFile);
            foreach(var stem in song.StemSets.SelectMany(set=>set.Stems))Add("Stems",stem.File);
        }
        foreach(var source in DerivedAudio.References(data))Add("Edit sources",source);
        foreach(var asset in data.SocialAssets)Add("Archived media",asset.File);
        foreach(var asset in data.VideoPlans.SelectMany(plan=>plan.Assets))Add("Archived media",asset.File);

        return Task.Run(()=>
        {
            var groups=files.GroupBy(item=>item.Value).Select(group=>
            {
                long bytes=0;int unavailable=0;
                foreach(var file in group)
                {
                    try
                    {
                        var info=new FileInfo(library.PathFor(file.Key));
                        if(info.Exists&&info.Length>0)bytes+=info.Length;
                        else unavailable++;
                    }
                    catch(Exception error) when(error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or NotSupportedException)
                    { unavailable++; }
                }
                return new Group(group.Key,group.Count(),unavailable,bytes);
            }).ToArray();
            return new Result(DateTimeOffset.Now,files.Count,groups.Sum(group=>group.Unavailable),groups.Sum(group=>group.Bytes),groups);
        });
    }
}
