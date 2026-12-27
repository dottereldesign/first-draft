namespace MusicLab;

public static class CommunityExperienceValidation
{
    public static void Check(LibraryData data)
    {
        static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok) { if (!ok) throw new InvalidDataException("Invalid library: damaged community preferences or workspace."); }
        static bool Id(string? id) => Guid.TryParseExact(id, "N", out _);
        static bool Text(string? text, int max) => text != null && text.Length <= max;
        var world = data.Territories; var x = world.Experience;
        Require(x != null && x.Preferences != null && x.Listens != null && x.Audit != null && x.Appeals != null && x.Grants != null && x.Items != null && x.Agreements != null);
        Require(x.LastFounderSeat is >=0 and <=100 && x.ErasureFiles!=null && x.ErasureFiles.Count<=100000 && x.ErasureFiles.All(f=>f!=null&&f.StartsWith("territories/",StringComparison.Ordinal)&&!Path.IsPathRooted(f)&&!f.Contains(':')&&!f.Split('/','\\').Any(p=>p is "." or "..")));
        bool Profile(string id) => data.Profiles.Any(p => p.Id == id);
        bool Area(string id) => id.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(id, "^linz-[0-9]{1,10}$");
        Require(x.Rematches!=null&&x.Rematches.Count<=100000&&x.Rematches.Select(r=>r.Id).Distinct().Count()==x.Rematches.Count);
        foreach(var r in x.Rematches)Require(r!=null&&Id(r.Id)&&Profile(r.SenderId)&&Profile(r.RecipientId)&&r.SenderId!=r.RecipientId&&Text(r.Title,120)&&r.Title.Length>0&&r.Status is "pending" or "accepted" or "declined" or "cancelled"&&r.Expires>r.Created&&r.Starts>=r.Expires&&r.ItemId!=null&&(r.ItemId.Length==0||x.Items.Any(i=>i.Id==r.ItemId)));
        Require(x.GuestPasses!=null&&x.GuestPasses.Count<=100000&&x.GuestPasses.Select(p=>p.Id).Distinct().Count()==x.GuestPasses.Count);
        foreach(var pass in x.GuestPasses)Require(pass!=null&&Id(pass.Id)&&Profile(pass.ProfileId)&&x.Items.Any(i=>i.Id==pass.ItemId)&&pass.Hash!=null&&System.Text.RegularExpressions.Regex.IsMatch(pass.Hash,"^[A-F0-9]{64}$")&&pass.Expires>pass.Created);
        Require(x.Stems!=null&&x.Stems.Count<=100000&&x.Stems.Select(s=>s.Id).Distinct().Count()==x.Stems.Count);
        foreach(var stem in x.Stems)Require(stem!=null&&Id(stem.Id)&&Profile(stem.ProfileId)&&x.Items.Any(i=>i.Id==stem.ItemId)&&Id(stem.SourceUploadId)&&stem.File=="territories/stems/"+stem.Id+".wav"&&stem.Sha256!=null&&System.Text.RegularExpressions.Regex.IsMatch(stem.Sha256,"^[a-f0-9]{64}$")&&Text(stem.Title,80)&&double.IsFinite(stem.Duration)&&stem.Duration is >=3 and <=30);
        Require(x.BeatVotes!=null&&x.BeatVotes.Count<=100000&&x.BeatVotes.All(v=>v!=null&&Profile(v.ProfileId)&&x.Items.Any(i=>i.Id==v.ItemId&&i.Kind=="beat-shortlist")&&TerritoryAudio.Beats.Any(b=>b.Id==v.BeatId))&&x.BeatVotes.Select(v=>(v.ItemId,v.ProfileId)).Distinct().Count()==x.BeatVotes.Count);
        Require(x.Preferences.Count <= data.Profiles.Count && x.Preferences.Select(p => p.ProfileId).Distinct().Count() == x.Preferences.Count);
        foreach (var p in x.Preferences)
        {
            Require(p != null && Profile(p.ProfileId) && p.Suburbs != null && p.Artists != null && p.Suburbs.Count <= 88 && p.Artists.Count <= 200);
            Require(p.Suburbs.All(s => s != null && Area(s) && s.Length > 0) && p.Suburbs.Distinct().Count() == p.Suburbs.Count && p.Artists.All(Profile) && p.Artists.Distinct().Count() == p.Artists.Count);
            Require(p.MapView is "map" or "list" && p.Theme is "mint" or "gold" or "violet" or "mono" && p.LastRecordingId != null && (p.LastRecordingId.Length == 0 || world.Recordings.Any(r => r.Id == p.LastRecordingId)) && double.IsFinite(p.LastPosition) && p.LastPosition is >= 0 and <= 31 && p.QuietStart is >= 0 and <= 23 && p.QuietEnd is >= 0 and <= 23);
        }
        Require(x.Listens.Count <= 20000 && x.Audit.Count <= 10000 && x.Items.Count <= 100000 && x.Grants.Count <= 10000 && x.Appeals.Count <= 100000 && x.Agreements.Count <= 100000);
        foreach (var l in x.Listens) Require(l != null && Profile(l.ProfileId) && world.Recordings.Any(r => r.Id == l.RecordingId) && double.IsFinite(l.Seconds) && l.Seconds is >= 0 and <= 31);
        Require(x.Audit.Select(a => a.Id).Distinct().Count() == x.Audit.Count);
        foreach (var a in x.Audit) Require(a != null && Id(a.Id) && Profile(a.ActorId) && Text(a.Action, 80) && Text(a.SubjectId, 128) && Text(a.Reason, 1000));
        Require(x.Appeals.Select(a => a.Id).Distinct().Count() == x.Appeals.Count);
        foreach (var a in x.Appeals) Require(a != null && Id(a.Id) && Profile(a.ProfileId) && world.Reports.Any(r => r.Id == a.ReportId) && Text(a.Reason, 1000) && Text(a.Response, 1000) && a.Outcome is "" or "reinstated" or "upheld");
        Require(x.Grants.Select(g => g.Id).Distinct().Count() == x.Grants.Count && x.Grants.Where(g => g.Benefit == "founder-core").Select(g => g.Seat).Distinct().Count() == x.Grants.Count(g => g.Benefit == "founder-core"));
        foreach (var g in x.Grants) Require(g != null && Id(g.Id) && Profile(g.ProfileId) && g.Benefit == "founder-core" && g.Source == "local-pilot" && g.Seat is >= 1 and <= 100 && Text(g.Reason, 500));
        Require(x.Items.Select(i => i.Id).Distinct().Count() == x.Items.Count);
        foreach (var i in x.Items)
        {
            Require(i != null && Id(i.Id) && Profile(i.OwnerId) && Text(i.Kind, 40) && Text(i.Title, 120) && i.Title.Length > 0 && Text(i.Text, 12000) && i.TerritoryId != null && Area(i.TerritoryId) && i.RecordingId != null && (i.RecordingId.Length == 0 || world.Recordings.Any(r => r.Id == i.RecordingId)) && Text(i.BeatId, 100));
            Require(i.Visibility is "private" or "crew" or "community" && i.Status is "draft" or "ready" or "cancelled" or "removed" && i.Revision > 0 && i.Participants != null && i.Participants.Count <= 30 && i.Participants.All(Profile) && i.Participants.Distinct().Count() == i.Participants.Count && i.CrewId != null && (i.CrewId.Length == 0 || world.Crews.Any(c => c.Id == i.CrewId)));
        }
        Require(x.Agreements.Select(a => (a.ItemId, a.ProfileId, a.Revision)).Distinct().Count() == x.Agreements.Count);
        foreach (var a in x.Agreements) Require(a != null && x.Items.Any(i => i.Id == a.ItemId && a.Revision <= i.Revision) && Profile(a.ProfileId) && a.Revision > 0 && Text(a.Credit, 120) && a.Scope is "practice" or "publication" or "withdrawn");
        foreach (var r in world.Recordings) Require(Text(r.Genre, 40) && Text(r.Credits, 500));
        foreach (var r in world.Reports) Require(Text(r.Response, 1000));
    }
}
