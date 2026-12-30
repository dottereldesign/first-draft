using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

// A saved passage is a copy. Renaming, unlinking or deleting its source
// must never remove it or silently change its original tempo.
public sealed record StashEntry(string Id, string Text, List<int?> Syllables,
    string Title, string Song, string WritingId, string TargetId, double Bpm, bool Pinned=false)
{
    public List<StashVoice> Voices {get;init;}=[];
}

public sealed record StashReceipt(string Id,string EntryId);
public sealed class LyricStash
{
    public string Revision { get; set; } = "empty";
    public List<StashEntry> Entries { get; set; } = [];
    // Retried requests (including a dropped response after a successful
    // write) must not replay a removal, duplicate an insert or undo a pin.
    public List<StashReceipt> Receipts { get; set; } = [];
}

internal sealed class StashAction
{
    public string Action { get; set; } = "";
    public StashVoice? Voice {get;set;}
    public string VoiceAudio {get;set;}="";
    public string VoiceId {get;set;}="";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string EntryId { get; set; } = "";
    public string Revision { get; set; } = "";
    public string Text { get; set; } = "";
    public List<int?>? Syllables { get; set; }
    public string Title { get; set; } = "";
    public string Song { get; set; } = "";
    public string WritingId { get; set; } = "";
    public string TargetId { get; set; } = "";
    public double Bpm { get; set; }
    public bool Pinned { get; set; }
    public string AnchorId { get; set; } = "";
    public string Anchor { get; set; } = "";
    public int Line { get; set; }
}

internal sealed record StashInsertion(Writing Original, Writing Next, int At, int Count, bool FilledBlank);

public sealed partial class LibraryStore
{
    LyricStash? undoStash;
    string undoStashRevision="";
    static string StashKey(string text)=>Regex.Replace(text.Trim(),@"\s+"," ");
    internal object StashSnapshot(string entryId="",bool duplicate=false)
    {
        var book=Data.Stash;
        // The HTTP server uses its own serializer. Keep the wire format
        // identical to WebView without exposing receipts or undo state.
        return new { revision=book.Revision,entryId,duplicate,
            entries=book.Entries.Select(e=>new {id=e.Id,text=e.Text,syllables=e.Syllables,
                title=e.Title,song=e.Song,writingId=e.WritingId,targetId=e.TargetId,bpm=e.Bpm,pinned=e.Pinned,
                voices=e.Voices.Select(v=>new{id=v.Id,audioId=v.AudioId,targetId=v.TargetId,label=v.Label,start=v.Start,duration=v.Duration,bpm=v.Bpm}).ToArray()}).ToArray() };
    }

    internal StashReceipt? StashApplied(string id)=>Data.Stash.Receipts.Find(r=>r.Id==id);

    static void CheckStashId(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid Stash change ID.");
    }

    static LyricStash ChangedBook(LyricStash book,List<StashEntry> entries,StashReceipt? receipt)
    {
        var receipts=book.Receipts;
        if(receipt!=null)receipts=[receipt,..receipts.Take(511)];
        return new(){Revision=Guid.NewGuid().ToString("N"),Entries=entries,Receipts=receipts};
    }

    internal object ChangeStash(StashAction op,bool phone=false)
    {
        lock(gate)
        {
            var book=Data.Stash;
            if(op.Action=="list")return StashSnapshot();
            CheckStashId(op.Id);
            if(phone&&StashApplied(op.Id) is {} prior)return StashSnapshot(prior.EntryId);
            var entries=new List<StashEntry>(book.Entries);
            string id=op.EntryId;
            bool duplicate=false;
            switch(op.Action)
            {
                case "save":
                    string text=LyricWriting.NormalizeText(op.Text);
                    if(string.IsNullOrWhiteSpace(text)||text.Length>500_000)
                        throw new InvalidDataException("Choose a non-empty passage up to 500,000 characters.");
                    string key=StashKey(text);
                    var found=entries.Find(e=>string.Equals(StashKey(e.Text),key,StringComparison.OrdinalIgnoreCase));
                    if(found!=null)
                    {
                        duplicate=true;
                        entries.Remove(found);
                        entries.Insert(0,found);
                        id=found.Id;
                    }
                    else
                    {
                        id=op.Id;
                        if(entries.Any(e=>e.Id==id))throw new InvalidDataException("That Stash change ID is already in use.");
                        if(op.Title.Length>1000||op.Song.Length>1000||op.WritingId.Length>128||op.TargetId.Length>128)
                            throw new InvalidDataException("This source is too long to save.");
                        double bpm=op.Bpm is >0 and <=300?Math.Round(op.Bpm,1):0;
                        entries.Insert(0,new(id,text,LyricWriting.Targets(text,op.Syllables),op.Title,op.Song,op.WritingId,op.TargetId,bpm));
                    }
                    if(op.Voice!=null)
                    {
                        var existing=entries.SelectMany(e=>e.Voices).FirstOrDefault(v=>v.Id==op.Id);
                        if(existing!=null&&!entries[0].Voices.Contains(existing))
                            throw new InvalidOperationException("Voice clip ID is already in use.");
                        if(existing==null)
                        {
                            var clip=SaveVoice(op,phone);
                            entries[0]=entries[0] with {Voices=[clip,..entries[0].Voices]};
                            duplicate=false;
                        }
                    }
                    break;
                case "removeVoice":
                    CheckStashId(id);CheckStashId(op.VoiceId);
                    int voiceEntry=entries.FindIndex(e=>e.Id==id);
                    if(voiceEntry>=0)
                        entries[voiceEntry]=entries[voiceEntry] with {Voices=entries[voiceEntry].Voices.Where(v=>v.Id!=op.VoiceId).ToList()};
                    break;
                case "pin":
                case "remove":
                    CheckStashId(id);
                    int index=entries.FindIndex(e=>e.Id==id);
                    if(index>=0)
                    {
                        if(op.Action=="remove")entries.RemoveAt(index);
                        else entries[index]=entries[index] with {Pinned=op.Pinned};
                    }
                    else if(!phone)throw new InvalidOperationException("That entry was already removed.");
                    break;
                case "undo" when !phone:
                    if(undoStash==null||op.Revision!=book.Revision||undoStashRevision!=book.Revision)
                        throw new InvalidOperationException("Stash has changed since then. Open it to check your lines.");
                    entries=undoStash.Entries;
                    break;
                default: throw new InvalidDataException("Unknown Stash action.");
            }
            // Older builds discard unknown fields on save. Protect a library
            // only once it actually uses Stash, keeping the pre-Stash metadata.
            var version=Data.Version;
            if(version<14)
            {
                string path=PathFor("library.json");
                if(File.Exists(path)&&!File.Exists(path+".before-v14"))File.Copy(path,path+".before-v14");
                Data.Version=14;
            }
            if(op.Voice!=null&&Data.Version<15)
            {
                string path=PathFor("library.json");
                if(File.Exists(path)&&!File.Exists(path+".before-v15"))File.Copy(path,path+".before-v15");
                Data.Version=15;
            }
            Data.Stash=ChangedBook(book,entries,phone?new(op.Id,id):null);
            try { Save(); }
            catch { Data.Stash=book;Data.Version=version;throw; }
            var previousUndo=undoStash;
            undoStash=phone||op.Action=="undo"?null:book;
            var keep=entries.Concat(undoStash?.Entries??[]).SelectMany(e=>e.Voices).Select(v=>v.Id).ToHashSet();
            foreach(var old in book.Entries.Concat(previousUndo?.Entries??[]).SelectMany(e=>e.Voices))
                if(!keep.Contains(old.Id))try{File.Delete(PathFor(VoicePath(old.Id)));}catch(IOException){}
            undoStashRevision=Data.Stash.Revision;
            return StashSnapshot(id,duplicate);
        }
    }

    // Only accept inserts into a linked page, and only at the chosen logical
    // line. Moving an unrelated verse on the PC must not move a phone insert
    // to the same numeric index in the wrong verse.
    internal StashInsertion? PlanStashInsert(StashAction op)
    {
        CheckStashId(op.Id);
        var project=Data.Projects.Find(p=>p.Id==op.TargetId);
        var note=Data.Writings.Find(w=>w.Id==op.WritingId);
        var entry=Data.Stash.Entries.Find(e=>e.Id==op.EntryId);
        if(project==null||note==null||entry==null||op.Action!="insert")return null;
        if(project.WritingId!=note.Id&&!project.Takes.Any(t=>!t.Deleted&&
            (t.AssignedWritingId??t.DraftWritingId??t.WritingId)==note.Id))return null;
        var next=Json.Clone(note);
        LyricWriting.Normalize(next);
        var rows=next.Text.Split('\n').ToList();
        var meta=next.Lines.ToList();
        int index=op.AnchorId.Length>0?meta.FindIndex(l=>l.Id==op.AnchorId):op.Line;
        if(index<0||index>=rows.Count||rows[index]!=op.Anchor)return null;
        if(op.AnchorId.Length==0&&rows.Count(row=>row==op.Anchor)!=1)return null;
        var passage=entry.Text.Split('\n');
        bool empty=string.IsNullOrWhiteSpace(rows[index])&&meta[index].Alternatives.Count==0;
        int at=empty?index:index+1;
        if(empty){rows.RemoveAt(at);meta.RemoveAt(at);}
        rows.InsertRange(at,passage);
        meta.InsertRange(at,passage.Select((_,i)=>new WritingLine{Id=op.Id+"_"+i,Syllables=entry.Syllables.ElementAtOrDefault(i)}));
        string text=string.Join('\n',rows);
        if(text.Length>500_000)return null;
        LyricWriting.Apply(next,JsonSerializer.SerializeToElement(new{text,lines=meta},Json.Options));
        return new(note,next,at,passage.Length,empty);
    }

    internal void CommitStashInsert(StashAction op,StashInsertion edit)
    {
        lock(gate)
        {
            int index=Data.Writings.IndexOf(edit.Original);
            if(index<0)throw new InvalidOperationException("The writing changed.");
            var book=Data.Stash;
            // Only the lyrics changed. Preserve the drawer revision so other
            // phones don't fetch the whole collection for a text edit.
            Data.Stash=new(){Revision=book.Revision,Entries=book.Entries,
                Receipts=[new(op.Id,op.EntryId),..book.Receipts.Take(511)]};
            Data.Writings[index]=edit.Next;
            try{Save();}
            catch{Data.Writings[index]=edit.Original;Data.Stash=book;throw;}
        }
    }
}
