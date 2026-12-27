using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService
{
    static readonly string[] WorkspaceKinds = ["practice", "relay", "beat-shortlist", "rehearsal", "event", "venue", "story", "sound-walk", "city-interest", "opportunity", "rematch", "lesson", "rights", "campaign", "experiment"];
    bool CanReadItem(Session s, CommunityWorkspaceItem i) => i.Status != "removed" && (i.OwnerId == s.ProfileId || !Blocked(s.ProfileId,i.OwnerId) && !Blocked(i.OwnerId,s.ProfileId) && (i.Visibility == "community" || i.Visibility == "crew" && CrewFor(s.ProfileId)?.Id == i.CrewId || i.Participants.Contains(s.ProfileId) || HasGuestPass(s.ProfileId,i.Id)));
    object ItemPublic(CommunityWorkspaceItem i, Session s) => new
    {
        i.Id, i.Kind, i.Title, i.Text, i.TerritoryId, i.RecordingId, i.BeatId, i.Visibility, i.Status, i.Created, i.Updated, i.Starts, i.Revision, i.CrewId,
        canContribute = CanContribute(s,i), owner = Artist(store.Data.Profiles.Single(p => p.Id == i.OwnerId)), owned = i.OwnerId == s.ProfileId,
        participants = i.Participants.Select(id => Artist(store.Data.Profiles.Single(p => p.Id == id))),
        guests = Experience.GuestPasses.Where(p=>p.ItemId==i.Id&&p.Revoked==null&&p.Expires>Now).Select(p=>new{artist=Artist(store.Data.Profiles.Single(x=>x.Id==p.ProfileId)),expires=p.Expires,accepted=p.Accepted!=null}),
        myGuestPass = Experience.GuestPasses.FirstOrDefault(p=>p.ItemId==i.Id&&p.ProfileId==s.ProfileId&&p.Accepted!=null&&p.Revoked==null&&p.Expires>Now)?.Id,
        agreements = Experience.Agreements.Where(a => a.ItemId == i.Id && a.Revision == i.Revision).Select(a => new { a.ProfileId, a.Credit, a.Scope, a.At }),
        sharingReady = Contributors(i).All(id => Experience.Agreements.Any(a => a.ItemId == i.Id && a.Revision == i.Revision && a.ProfileId == id && a.Scope == "publication"))
    };
    object Workspace(Session s, JsonElement a)
    {
        string kind = S(a, "kind"), scope = S(a, "scope");
        var items = Experience.Items.Where(i => CanReadItem(s, i) && (kind.Length == 0 || i.Kind == kind) && (scope != "mine" || i.OwnerId == s.ProfileId));
        return new { items = items.OrderByDescending(i => i.Updated).Take(200).Select(i => ItemPublic(i, s)), kinds = WorkspaceKinds, crew = CrewIdentity(s.ProfileId), localOnly = true };
    }
    object SaveWorkspace(Session s, JsonElement a)
    {
        string id = S(a, "id"), kind = S(a, "kind", "practice");
        if (!WorkspaceKinds.Contains(kind)) throw new InvalidDataException("Choose an available workspace type.");
        var item = id.Length == 0 ? null : Experience.Items.FirstOrDefault(i => i.Id == id && i.Status != "removed");
        if (id.Length > 0 && item == null) throw new InvalidDataException("This item is no longer available.");
        if(item!=null&&Experience.Stems.Any(s=>s.ItemId==item.Id)&&(kind is not ("relay" or "rehearsal")||S(a,"visibility","private")=="community"))throw new InvalidOperationException("Remove the private verses before changing this audio project to a public or non-audio workspace.");
        if (item != null && item.OwnerId != s.ProfileId) throw new UnauthorizedAccessException("Only the owner can edit this item.");
        if (item != null && (int)N(a, "revision") != item.Revision) throw new InvalidOperationException("This item changed. Reopen it before saving; your text has not replaced the newer version.");
        string title = Clean(S(a, "title"), 120, "title"), text = S(a, "text").Trim(), visibility = S(a, "visibility", "private"), status = S(a, "status", "draft");
        if (text.Length > 12000) throw new InvalidDataException("Keep notes under 12,000 characters.");
        if (visibility is not ("private" or "crew" or "community") || status is not ("draft" or "ready" or "cancelled")) throw new InvalidDataException("Choose a valid audience and status.");
        var crew = CrewFor(s.ProfileId); if (visibility == "crew" && crew == null) throw new InvalidOperationException("Join a crew before sharing a crew item.");
        if (visibility == "community") { RequireModerator(s); if (!B(a, "reviewed")) throw new InvalidOperationException("Review permissions, safe public details and rights before listing this locally."); }
        string territory = S(a, "territoryId"); if (territory.Length > 0) catalog.Get(territory);
        string recording = S(a, "recordingId"); if (recording.Length > 0) { var r = Recording(recording); if (!VisibleRecording(r, s.ProfileId)) throw new InvalidDataException("Choose an available recording."); }
        string beat = S(a, "beatId"); if (beat.Length > 0 && !TerritoryAudio.Beats.Any(b => b.Id == beat)) throw new InvalidDataException("Choose a bundled beat.");
        DateTime? starts = null; string start = S(a, "starts"); if (start.Length > 0) { if (!DateTimeOffset.TryParse(start, out var value)) throw new InvalidDataException("Choose a valid session date."); starts = value.UtcDateTime; }
        var participants = a.TryGetProperty("participants", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(x => x.GetString() ?? "").Distinct().ToList() : item?.Participants ?? [];
        if (participants.Count > 30 || participants.Any(p => !store.Data.Profiles.Any(x => x.Id == p && !x.Deleted))) throw new InvalidDataException("Choose up to 30 existing participants.");
        // Adding an invitee grants no access to their other projects or private audio.
        if (item == null) { if (Experience.Items.Count(i => i.OwnerId == s.ProfileId && i.Status != "removed") >= 500) throw new InvalidOperationException("Archive an old item before creating another."); item = new() { OwnerId = s.ProfileId, Created = Now }; Experience.Items.Add(item); }
        else {item.Revision++;if(kind!="beat-shortlist")Experience.BeatVotes.RemoveAll(v=>v.ItemId==item.Id);}
        item.Kind = kind; item.Title = title; item.Text = text; item.Visibility = visibility; item.Status = status; item.CrewId = visibility == "crew" ? crew!.Id : "";
        item.TerritoryId = territory; item.RecordingId = recording; item.BeatId = beat; item.Starts = starts; item.Participants = participants; item.Updated = Now;
        AfterCommit(()=>InvalidateRelay(item.Id));Audit(s, "workspace-save", item.Id); return ItemPublic(item, s);
    }
    object RemoveWorkspace(Session s, JsonElement a)
    {
        var item = Experience.Items.FirstOrDefault(i => i.Id == S(a, "id")) ?? throw new InvalidDataException("Item not found.");
        if (item.OwnerId != s.ProfileId && !s.Moderator) throw new UnauthorizedAccessException("Only its owner or host can remove this item.");
        item.Status = "removed"; item.Updated = Now; AfterCommit(()=>InvalidateRelay(item.Id));Audit(s, "workspace-remove", item.Id); return new { ok = true };
    }
    object AgreeWorkspace(Session s, JsonElement a)
    {
        var item = Experience.Items.FirstOrDefault(i => i.Id == S(a, "id")) ?? throw new InvalidDataException("Item not found.");
        if (!CanReadItem(s, item) || !CanContribute(s,item)) throw new UnauthorizedAccessException("Only an invited contributor can agree to this version.");
        if ((int)N(a, "revision") != item.Revision) throw new InvalidOperationException("Read the current version before agreeing.");
        string scope = S(a, "scope"); if (scope is not ("practice" or "publication" or "withdrawn")) throw new InvalidDataException("Choose a permission scope.");
        string credit = Clean(S(a, "credit", Profile(s).DisplayName), 120, "credit");
        Experience.Agreements.RemoveAll(x => x.ItemId == item.Id && x.ProfileId == s.ProfileId && x.Revision == item.Revision);
        Experience.Agreements.Add(new() { ItemId = item.Id, ProfileId = s.ProfileId, Revision = item.Revision, Credit = credit, Scope = scope, At = Now });
        AfterCommit(()=>InvalidateRelay(item.Id));Audit(s, "workspace-consent", item.Id, scope); return ItemPublic(item, s);
    }
}
