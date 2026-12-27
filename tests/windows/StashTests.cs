using System.Text.Json;

namespace MusicLab;

internal static class StashTests
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string path=Path.Combine(root,"stash");
        var db=new LibraryStore(path);
        var page=new Writing{Text="Opener\nTail",Title="Verse",OriginalBpm=92.1};
        LyricWriting.Normalize(page);
        page.Lines[1].Syllables=7;page.Lines[1].Alternatives.Add("A different ending");
        var track=new Project{Name="Two",Bpm=69,Duration=60,WritingId=page.Id};
        db.Data.Projects.Add(track);db.Data.Writings.Add(page);db.Save();
        var previous=File.ReadAllText(db.PathFor("library.json"));
        var save=new StashAction{Action="save",Text="A first idea\r\nA second idea",Title="Hook",
            Song="One",Bpm=71.5,Syllables=[4,5]};
        db.ChangeStash(save);var initial=db.Data.Stash.Revision;
        check(db.Data.Version==14&&File.ReadAllText(db.PathFor("library.json.before-v14"))==previous&&
            new LibraryStore(path).Data.Version==14,"Using Stash keeps pre-upgrade metadata and prevents older clients overwriting the collection");
        var first=db.Data.Stash.Entries.Single();
        check(first.Text=="A first idea\nA second idea"&&first.Syllables.SequenceEqual(new int?[]{4,5})&&
            page.Text=="Opener\nTail","Stash preserves a passage and its syllable targets without changing the draft");
        db.ChangeStash(new(){Action="pin",EntryId=first.Id,Pinned=true});
        var extra=new StashAction{Action="save",Text="Other words"};
        db.ChangeStash(extra);
        var duplicate=new StashAction{Action="save",Text=" a FIRST idea\na second idea "};
        db.ChangeStash(duplicate,true);
        var top=db.Data.Stash.Entries[0];
        check(top.Id==first.Id&&top.Pinned&&top.Bpm==71.5&&top.Song=="One"&&db.Data.Stash.Entries.Count==2,
            "A duplicate phone save resurfaces the original Stash entry with its pin and source intact");
        string revision=db.Data.Stash.Revision;
        db=new LibraryStore(path);page=db.Data.Writings.Single();
        db.ChangeStash(duplicate,true);
        check(db.Data.Stash.Revision==revision&&db.StashApplied(duplicate.Id)?.EntryId==first.Id,
            "A lost acknowledgement is safe to retry after restart");
        bool Refused(StashAction op){try{db.ChangeStash(op);return false;}catch(Exception){return true;}}
        check(Refused(new(){Action="undo",Revision=initial})&&Refused(new(){Action="save",Text="  "})&&
            db.Data.Stash.Revision==revision,"Stale undo and empty saves leave the shared collection alone");
        using(var locked=File.Open(db.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.None))
            check(Refused(new(){Action="remove",EntryId=first.Id})&&db.Data.Stash.Entries.Count==2&&db.Data.Stash.Revision==revision,
                "A failed Stash write keeps the previous entries and revision");
        db.ChangeStash(new(){Action="remove",EntryId=first.Id});
        db.ChangeStash(new(){Action="undo",Revision=db.Data.Stash.Revision});
        check(db.Data.Stash.Entries[0].Id==first.Id&&db.Data.Stash.Entries[0].Pinned,
            "Undo restores the removed entry with its order and pin");
        var insert=new StashAction{Action="insert",EntryId=first.Id,WritingId=page.Id,TargetId=track.Id,
            AnchorId=page.Lines[1].Id,Anchor="Tail",Line=1};
        var quick=db.PlanStashInsert(new(){Action="insert",EntryId=extra.Id,WritingId=page.Id,TargetId=track.Id,
            AnchorId=page.Lines[0].Id,Anchor="Opener"})!;
        check(quick.Next.Text=="Opener\nOther words\nTail"&&quick.Next.Syllables.SequenceEqual(new int?[]{null,null,7}),
            "A quick idea does not inherit the following line's syllable target");
        var lead=new WritingLine();
        page.Text="New opening\nOpener\nTail";page.Lines.Insert(0,lead);
        var edit=db.PlanStashInsert(insert)!;
        check(edit.At==3&&edit.Next.Text==page.Text+"\n"+first.Text&&edit.Next.OriginalBpm==92.1&&
            edit.Next.Lines[2].Alternatives.Single()=="A different ending"&&edit.Next.Lines[3].Syllables==4&&
            edit.Next.Lines[4].Id==insert.Id+"_1"&&edit.Next.Lines[0].Id==lead.Id,
            "An offline phone insert follows its anchor through desktop edits and keeps the receiving lyrics and tempo");
        insert.Anchor="Changed";check(db.PlanStashInsert(insert)==null,"A changed anchor asks for a new placement");insert.Anchor="Tail";
        insert.TargetId="wrong";check(db.PlanStashInsert(insert)==null,"Phone inserts cannot target an unrelated song");insert.TargetId=track.Id;
        var before=db.Data.Stash.Revision;
        db.CommitStashInsert(insert,edit);
        db=new LibraryStore(path);
        check(db.StashApplied(insert.Id)!=null&&db.Data.Writings.Single().Text==edit.Next.Text&&
            db.Data.Stash.Revision==before&&db.Data.Writings.Single().Revisions.Any(r=>r.Text==page.Text),
            "Synced lyrics and the insertion receipt survive restart without changing the Stash revision");
        using var sync=JsonDocument.Parse(Json.Encode(StudioSync.Snapshot(track,db.Data.Writings,page.Id,"")));
        check(sync.RootElement.GetProperty("pages")[0].GetProperty("lines")[4].GetProperty("id").GetString()==insert.Id+"_1",
            "The next phone snapshot contains stable line IDs for chained offline placements");
        db.Data.Writings.Clear();db.Data.Projects.Clear();db.Save();
        check(new LibraryStore(path).Data.Stash.Entries[0].Text==first.Text,
            "Removing a writing and song cannot remove saved Stash lines");
        string archive=Path.Combine(root,"stash.musiclab");db.Backup(archive);
        db.ChangeStash(new(){Action="remove",EntryId=first.Id});db.Restore(archive);
        check(db.Data.Version==14&&db.Data.Stash.Entries[0].Text==first.Text&&db.Data.Stash.Entries[0].Pinned,
            "Stash passages and pins come back with a restored library");
    }
}
