namespace MusicLab;

internal static class ProjectToolsTests
{
    internal static void Run(string root,Action<bool,string> check)
    {
        var syncSong=new Project{WritingId="syncSong"};
        syncSong.Takes.Add(new Take{AssignedWritingId="hook",Included=false});
        List<Writing> pages=[new(){Id="syncSong"},new(){Id="hook",Text="Sample row",
            Lines=[new(){Syllables=3,Alternatives=["Red test row"]}]},new(){Id="private"}];
        System.Text.Json.JsonElement Snapshot(string revision)=>
            System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Snapshot(syncSong,pages,"hook",revision));
        var first=Snapshot("");
        var book=first.GetProperty("pages");
        var line=book[1].GetProperty("lines")[0];
        check(book.GetArrayLength()==2&&book[1].GetProperty("id").GetString()=="hook"&&
            first.GetProperty("active").GetString()=="hook"&&line.GetProperty("syllables").GetInt32()==3&&
            line.GetProperty("alternatives")[0].GetString()=="Red test row",
            "Android receives only linked lyrics with line alternatives and targets");
        syncSong.Takes.Add(new Take{DraftWritingId="syncSong",Included=false});
        var autoPage=System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Snapshot(syncSong,pages,null,""));
        check(autoPage.GetProperty("active").GetString()=="hook","An assigned hook opens before an automatic recording draft");
        syncSong.Takes[0].Included=true;
        var catalog=first.GetProperty("takes");
        check(catalog.GetArrayLength()==1&&catalog[0].GetProperty("writingId").GetString()=="hook"&&
            !catalog[0].GetProperty("included").GetBoolean(),"Studio lists excluded takes and their linked lyrics");
        var changed=Snapshot(first.GetProperty("revision").GetString()!);
        check(!changed.TryGetProperty("pages",out _)&&changed.GetProperty("mixId").GetString()!=first.GetProperty("mixId").GetString(),
            "Studio detects desktop mix changes without resending unchanged lyrics");

        var previousTakes=changed.GetProperty("takeRevision").GetString()!;
        var unchanged=System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Snapshot(syncSong,pages,"hook","",previousTakes));
        check(unchanged.GetProperty("takes").ValueKind==System.Text.Json.JsonValueKind.Null,"Phone polls skip unchanged take lists");
        var firstTake=syncSong.Takes[0];
        StudioSync.Move(syncSong,firstTake,1);
        check(StudioSync.TakeRevision(syncSong)!=previousTakes&&
            System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Takes(syncSong))[1].GetProperty("id").GetString()==firstTake.Id,
            "Phone order matches Studio order instead of creation dates");
        StudioSync.Move(syncSong,firstTake,0);
        syncSong.Takes[0].Start=2;syncSong.Takes[0].TrimStart=.5;syncSong.Takes[0].TrimEnd=3;
        syncSong.Takes[1].Deleted=true;
        var trimmed=System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Snapshot(syncSong,pages,"hook","",previousTakes)).GetProperty("takes");
        check(trimmed.GetArrayLength()==1&&trimmed[0].GetProperty("start").GetDouble()==2.5&&trimmed[0].GetProperty("duration").GetDouble()==2.5,
            "Phone loops use the trimmed beat range and omit deleted takes");
        const string video="aB-2_dE3F45",canonical="https://www.youtube.com/watch?v="+video;
        static bool Rejected(Action attempt)
        {
            try{attempt();return false;}
            catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException or IOException or OperationCanceledException){return true;}
        }
        check(new[]{canonical+"&list=abc&index=12"," https://youtu.be/"+video+"?si=share-token ",
            "youtube.com/shorts/"+video,"https://music.youtube.com/watch?t=47&v="+video,
            "https://m.youtube.com/watch?v="+video,"https://youtube.com/embed/"+video}.All(url=>YouTubeBeat.VideoUrl(url)==canonical),
            "YouTube imports use only the single video ID and strip playlist, time and sharing parameters");
        check(new[]{"","file:///C:/test.wav","https://www.youtube.com.invalid/watch?v="+video,
            "https://youtube.com@localhost/"+video,"https://x@youtube.com/watch?v="+video,
            "https://youtu.be:8000/"+video,"https://youtube.com/playlist?list="+video,
            "https://youtube.com/watch?v="+video+"&v="+video,"https://youtu.be/notanid",
            "https://youtu.be/"+video+"/more","--output target","\n--exec=anything"}.All(url=>Rejected(()=>YouTubeBeat.VideoUrl(url))),
            "Malformed, non-video, non-YouTube and command-like inputs are rejected before any network access");
        var args=YouTubeBeat.DownloadArgs(canonical+"&list=private",BeatImportTools.Local);
        check(args[^2]=="--"&&args[^1]==canonical&&args.Contains("--ignore-config")&&args.Contains("--no-playlist")&&
            args.Contains("--no-plugin-dirs")&&args.Contains("--no-remote-components")&&args.Contains("source.media"),
            "The downloader ignores global hooks, uses a fixed output name and receives a single canonical URL");
        check(YouTubeBeat.Title("  A \n   B  ")=="A B"&&YouTubeBeat.Title(null)=="YouTube beat"&&
            YouTubeBeat.Title(new string('A',179)+"🎵").Length==179,"Beat titles preserve Unicode and fit the project label");

        string library=Path.Combine(root,"song-link-check"),fixture=Path.Combine(root,"fixture-beat.wav");
        StemMixing.WriteWav(new AudioData(Enumerable.Range(0,24000).Select(i=>(float)(.1*Math.Sin(i*.07))).ToArray(),24000,1),fixture);
        var store=new LibraryStore(library);
        var old=store.Import(fixture);
        var lyrics=new Writing{Title="Shared chorus",Text="Original chorus"};
        var other=new Writing{Title="Previous lyric",Text="Keep these lines"};
        store.Data.Writings.AddRange([lyrics,other]);old.WritingId=lyrics.Id;old.Anchor=.37;
        var take=new Take{File=$"projects/{old.Id}/old.wav",Duration=1,TrimEnd=1,WritingId=lyrics.Id,DraftWritingId=lyrics.Id,Words="Original chorus"};
        File.Copy(fixture,store.PathFor(take.File));old.Takes.Add(take);store.Save();
        string original=Json.Encode(old);
        using(var cancel=new CancellationTokenSource())
        {
            cancel.Cancel();
            check(Rejected(()=>LibraryStore.PrepareImport(fixture,"Cancelled",cancel.Token))&&store.Current==old,
                "Cancelling beat preparation leaves the original project active");
        }
        var prepared=LibraryStore.PrepareImport(fixture,"New beat");
        check(store.Data.Projects.Count==1&&store.Current==old&&Json.Encode(old)==original,
            "Preparing the next waveform makes no changes to the original song");
        using(var locked=File.Open(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Rejected(()=>store.CommitImport(prepared.Project,fixture))&&store.Current==old&&store.Data.Projects.Count==1&&
                !File.Exists(store.PathFor(prepared.Project.BeatFile)),"A failed beat save restores selection and removes only the uncommitted beat");
        store.CommitImport(prepared.Project,fixture);
        var next=prepared.Project;
        check(store.Current==next&&next.Name=="New beat"&&next.Metadata.Source=="YouTube"&&next.Analysis!=null&&next.Peaks.Length>0&&
            next.Takes.Count==0&&next.WritingId==null&&Json.Encode(old)==original&&
            File.ReadAllBytes(store.PathFor(take.File)).SequenceEqual(File.ReadAllBytes(fixture)),
            "A new beat opens a separate analysed song and preserves earlier takes, lyrics, selection and timing");
        check(Rejected(()=>store.RenameInstrumental(old,"Wrong beat"))&&Rejected(()=>store.RenameInstrumental(next,"   ")),
            "Blank and stale instrumental renames are rejected");
        using(var locked=File.Open(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Rejected(()=>store.RenameInstrumental(next,"Failed edit"))&&next.Name=="New beat"&&next.Metadata.Title=="New beat",
                "Failed instrumental renames restore the Record and Library titles");
        next.Metadata.Artist="Producer";
        store.RenameInstrumental(next,"  Producer - Fixture One  ");
        var renamed=new LibraryStore(library).Current!;
        check(renamed.Name=="Producer - Fixture One"&&renamed.Metadata.Title=="Fixture One"&&renamed.Metadata.Artist=="Producer"&&
            renamed.Metadata.Source=="YouTube"&&renamed.BeatFile==next.BeatFile&&File.ReadAllBytes(store.PathFor(renamed.BeatFile)).SequenceEqual(File.ReadAllBytes(fixture)),
            "Instrumental renames survive restart and preserve the artist, source and original audio");
        var third=store.Import(fixture);third.WritingId=other.Id;store.Save();
        WritingLinkChange[] batch=[new(next.Id,null,true),new(third.Id,other.Id,true)];
        check(Rejected(()=>store.UpdateWritingLinks(lyrics.Id,[batch[0],new(third.Id,null,true)]))&&
            Rejected(()=>store.UpdateWritingLinks(lyrics.Id,[batch[0],batch[0]]))&&
            Rejected(()=>store.UpdateWritingLinks(lyrics.Id,[new(third.Id,other.Id,false)]))&&next.WritingId==null&&third.WritingId==other.Id,
            "Stale, duplicate and unrelated unlink requests cannot change any song");
        using(var locked=File.Open(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Rejected(()=>store.UpdateWritingLinks(lyrics.Id,batch))&&next.WritingId==null&&third.WritingId==other.Id,
                "A failed save rolls back every change to shared lyrics");
        store.UpdateWritingLinks(lyrics.Id,batch);
        store.SelectWriting(lyrics.Id);
        check(store.Current==third,"Selecting an already-linked take draft keeps the current beat");
        lyrics.Text="Updated chorus";store.Save();
        var reopened=new LibraryStore(library);
        check(reopened.Data.Projects.All(p=>p.WritingId==lyrics.Id)&&reopened.Data.Writings.Count==2&&
            reopened.Data.Writings.Single(w=>w.Id==lyrics.Id).Text=="Updated chorus"&&
            reopened.Data.Writings.Single(w=>w.Id==other.Id).Text=="Keep these lines"&&
            reopened.Data.Projects.First().Takes.Single().Words=="Original chorus",
            "Three songs share one editable writing after restart while previous lyrics and take snapshots survive");
        reopened.UpdateWritingLinks(lyrics.Id,[new(third.Id,lyrics.Id,false)]);
        check(reopened.Current?.WritingId==null&&reopened.Data.Projects.Count(p=>p.WritingId==lyrics.Id)==2&&
            reopened.Data.Writings.Count==2,"Unlinking a single song leaves all other links and documents intact");
        old.Bpm=92.1;
        var recorded=RecordingTake.Create(old,null,null);
        check(recorded.RecordedBpm==92.1,"Recording snapshots the instrumental tempo");
        WritingLinkChange assignment=new(old.Id,null,true,take.Id);
        check(Rejected(()=>store.UpdateWritingLinks(other.Id,[assignment,assignment]))&&take.AssignedWritingId==null,
            "Duplicate take links fail before any assignment changes");
        using(var locked=File.Open(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Rejected(()=>store.UpdateWritingLinks(other.Id,[assignment]))&&take.AssignedWritingId==null&&other.OriginalBpm==0,
                "A failed save restores the take link and original tempo");
        store.UpdateWritingLinks(other.Id,[assignment]);
        old.Bpm=130;store.Save();
        var loaded=new LibraryStore(library);
        var song=loaded.Data.Projects.Single(p=>p.Id==old.Id);
        var saved=song.Takes.Single();
        check(saved.AssignedWritingId==other.Id&&saved.DraftWritingId==lyrics.Id&&saved.Words=="Original chorus"&&
            song.WritingId==lyrics.Id&&loaded.Data.Writings.Single(w=>w.Id==other.Id).OriginalBpm==92.1,
            "Separate take lyrics preserve the song, original draft, captured words and source BPM after restart");
        var hook=loaded.Data.Writings.Single(w=>w.Id==other.Id);
        song.Bpm=69;saved.RecordedBpm=92.1;
        loaded.Save();
        var unchangedHook=Json.Encode(hook);
        check(new[]{0,-1,300.1,92.123,double.NaN,double.PositiveInfinity}.All(bpm=>Rejected(()=>loaded.SetWritingTempo(hook.Id,bpm)))&&
            Rejected(()=>loaded.SetWritingTempo("missing",69))&&Json.Encode(hook)==unchangedHook,
            "Invalid lyric tempos and missing writing IDs cannot alter writing data");
        using(var locked=File.Open(loaded.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Rejected(()=>loaded.SetWritingTempo(hook.Id,69))&&Json.Encode(hook)==unchangedHook,
                "An unsuccessful BPM correction rolls back the lyric tempo and modification time");
        System.Text.Json.JsonElement SyncHook(string revision="")=>
            System.Text.Json.JsonSerializer.SerializeToElement(StudioSync.Snapshot(song,loaded.Data.Writings,hook.Id,revision));
        var beforeCorrection=SyncHook();
        loaded.SetWritingTempo(hook.Id,69);
        var corrected=SyncHook(beforeCorrection.GetProperty("revision").GetString()!);
        check(corrected.GetProperty("pages").EnumerateArray().Single(page=>page.GetProperty("id").GetString()==hook.Id)
                .GetProperty("originalBpm").GetDouble()==69&&corrected.GetProperty("mixId").GetString()==beforeCorrection.GetProperty("mixId").GetString(),
            "A corrected writing BPM refreshes the phone lyric page without invalidating the audio mix");
        var restored=new LibraryStore(library);
        var restoredHook=restored.Data.Writings.Single(w=>w.Id==hook.Id);
        check(restoredHook.OriginalBpm==69&&restoredHook.Text==other.Text&&saved.RecordedBpm==92.1&&saved.AssignedWritingId==hook.Id&&
            restored.Data.Writings.Single(w=>w.Id==lyrics.Id).OriginalBpm==lyrics.OriginalBpm,
            "A corrected lyrics BPM survives restart without changing take history, lyrics or other writings");
        loaded.SetWritingTempo(hook.Id,88.5);
        LyricWriting.Apply(hook,System.Text.Json.JsonSerializer.SerializeToElement(new{title="Renamed",originalBpm=92.1}));
        check(hook.OriginalBpm==88.5&&song.Bpm==69&&saved.RecordedBpm==92.1,
            "A custom lyric BPM leaves the beat alone and survives an autosave from an older draft");
        loaded.UpdateWritingLinks(other.Id,[new(song.Id,other.Id,false,saved.Id)]);
        check(saved.AssignedWritingId==null&&song.WritingId==lyrics.Id,"Unlinking the take keeps the song lyrics");
    }
}
