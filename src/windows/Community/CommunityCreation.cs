using System.Text.Json;
namespace MusicLab;

public sealed partial class TerritoryService
{
    object BeginReceipt(Session s,JsonElement a,string operation)
    {
        var u=World.Uploads.Find(u=>u.Id==operation);
        var r=World.Recordings.Find(r=>r.Id==operation);
        if(u==null&&r==null)return new { found=false };
        if((u?.ProfileId??r!.ProfileId)!=s.ProfileId)throw new InvalidDataException("That recording operation is unavailable.");
        if((u?.TerritoryId??r!.TerritoryId)!=S(a,"territoryId")||(u?.BeatId??r!.BeatId)!=S(a,"beatId")||(u?.Title??r!.Title)!=Clean(S(a,"title"),80,"track title")||(u?.Voice??r!.Voice).Preset!=S(a,"voice","dry")||(u?.EntryRoute??r!.EntryRoute)=="practice"!=B(a,"practice"))throw new InvalidDataException("That operation was already used for different recording details.");
        if(u?.EntryRoute=="visit"&&u.Captured==null&&u.Started<Now.AddMinutes(-5))throw new InvalidOperationException("That visitor permit expired. Start a new recording after checking your location.");
        return new {found=true,uploadId=operation,completed=r!=null,maximumSeconds=TerritoryAudio.MaximumSeconds};
    }
    object EditDraft(Session s,JsonElement a,bool undo)
    {
        var u=Upload(s,a);
        if(undo){if(u.Edits.Count==0)throw new InvalidOperationException("There is no earlier edit to restore.");var old=u.Edits[^1];u.Edits.RemoveAt(u.Edits.Count-1);u.Voice=old.Voice;u.BeatGain=old.BeatGain;u.VocalGain=old.VocalGain;u.TrimStart=old.TrimStart;u.TrimEnd=old.TrimEnd;}
        else{
            var voice=Json.Clone(u.Voice);voice.Preset=S(a,"voice",voice.Preset);if(!VocalEffects.Valid(voice))throw new InvalidDataException("Choose an available voice effect.");
            double beat=N(a,"beatGain",u.BeatGain),vocal=N(a,"vocalGain",u.VocalGain),start=N(a,"trimStart",u.TrimStart),end=N(a,"trimEnd",u.TrimEnd);
            if(!double.IsFinite(beat)||!double.IsFinite(vocal)||!double.IsFinite(start)||!double.IsFinite(end)||beat is <0 or >1.5||vocal is <0 or >2||start is <0 or >27||end is <3 or >30||end-start<3)throw new InvalidDataException("Keep a 3–30 second range and use the provided level controls.");
            u.Edits.Add(new(){Voice=Json.Clone(u.Voice),BeatGain=u.BeatGain,VocalGain=u.VocalGain,TrimStart=u.TrimStart,TrimEnd=u.TrimEnd});if(u.Edits.Count>20)u.Edits.RemoveAt(0);
            u.Voice=voice;u.BeatGain=beat;u.VocalGain=vocal;u.TrimStart=start;u.TrimEnd=end;
        }
        AfterCommit(()=>{if(previewIds.Remove(u.Id,out var preview))revoke(preview);});
        return new {u.BeatGain,u.VocalGain,u.TrimStart,u.TrimEnd,voice=u.Voice.Preset,undoAvailable=u.Edits.Count>0};
    }
    object Practice(Session s)=>new{
        nonRanked=true,historyEnabled=Preferences(s.ProfileId).PracticeHistory,
        practiceDays=Preferences(s.ProfileId).PracticeHistory?World.Uploads.Where(u=>u.ProfileId==s.ProfileId&&u.EntryRoute=="practice"&&u.Captured>=Now.AddDays(-28)).Select(u=>u.Captured!.Value.Date).Distinct().Count():0,
        drafts=World.Uploads.Where(u=>u.ProfileId==s.ProfileId&&u.EntryRoute=="practice").OrderByDescending(u=>u.Started).Take(100).Select(u=>new{id=u.Id,title=u.Title,territoryId=u.TerritoryId,beatId=u.BeatId,voice=u.Voice.Preset,created=u.Started,ready=u.Captured!=null,bytes=u.Bytes,sha256=u.Sha256,offset=u.Offset})};
}
