using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    bool Organises(string profile,string crew)=>World.Memberships.Any(m=>m.ProfileId==profile&&m.CrewId==crew&&m.Left==null&&(m.Leader||m.Organiser));
    object SetCrewRole(Session s,JsonElement a)
    {
        string crew=S(a,"crewId");Lead(s,crew);var m=World.Memberships.SingleOrDefault(m=>m.CrewId==crew&&m.ProfileId==S(a,"profileId")&&m.Left==null)??throw new InvalidDataException("That member left this crew.");
        if(m.Leader)throw new InvalidOperationException("The leader already has organiser permissions.");m.Organiser=B(a,"organiser");Audit(s,"crew-role",m.ProfileId,m.Organiser?"organiser":"member");return MyCrew(s);
    }
    object CrewActivity(Session s)
    {
        var crew=CrewFor(s.ProfileId)??throw new InvalidOperationException("Join a crew first.");var members=Members(crew.Id);var since=Now.AddDays(-28);
        var events=new List<(string id,string title,DateTime at)>();
        foreach(var m in World.Memberships.Where(m=>m.CrewId==crew.Id&&m.Joined>=since))events.Add(("joined-"+m.ProfileId+"-"+m.Joined.Ticks,store.Data.Profiles.Single(p=>p.Id==m.ProfileId).DisplayName+" joined",m.Joined));
        foreach(var r in World.Recordings.Where(r=>members.Contains(r.ProfileId)&&r.Created>=since&&VisibleRecording(r,s.ProfileId)))events.Add(("recording-"+r.Id,ArtistName(store.Data.Profiles.Single(p=>p.Id==r.ProfileId))+" · "+r.Title,r.Created));
        foreach(var crown in World.Crowns.Where(c=>c.CrewId==crew.Id&&c.Since>=since))events.Add(("crown-"+crown.RecordingId+"-"+crown.Since.Ticks,crown.ArtistName+" claimed "+catalog.Get(crown.TerritoryId).Name,crown.Since));
        foreach(var item in Experience.Items.Where(i=>i.CrewId==crew.Id&&i.Updated>=since&&CanReadItem(s,i)))events.Add(("organised-"+item.Id+"-"+item.Revision,ProfileById(item.OwnerId).DisplayName+" organised "+item.Title,item.Updated));
        foreach(var stem in Experience.Stems.Where(x=>x.Created>=since&&Experience.Items.Any(i=>i.Id==x.ItemId&&i.CrewId==crew.Id&&CanReadItem(s,i))))events.Add(("verse-"+stem.Id,ProfileById(stem.ProfileId).DisplayName+" contributed a verse",stem.Created));
        foreach(var receipt in Experience.Audit.Where(e=>e.Action=="crew-listen"&&e.SubjectId==crew.Id&&e.At>=since&&Preferences(e.ActorId).ShareCrewListening&&World.Recordings.Any(r=>r.Id==e.Reason&&VisibleRecording(r,s.ProfileId))))events.Add(("listener-"+receipt.Id,ProfileById(receipt.ActorId).DisplayName+" supported a crew recording with a listen",receipt.At));
        var upcoming=Experience.Items.Where(i=>i.CrewId==crew.Id&&i.Starts>=Now&&i.Status is "draft" or "ready"&&CanReadItem(s,i)).OrderBy(i=>i.Starts).Take(20).ToArray();
        return new{crew=CrewSummary(crew),items=events.OrderByDescending(e=>e.at).Take(100).Select(e=>new{e.id,e.title,e.at}),upcoming=upcoming.Select(i=>ItemPublic(i,s)),windowDays=28,exactLocationStored=false};
    }
    object BeatPoll(Session s,JsonElement a,bool vote)
    {
        var item=Experience.Items.FirstOrDefault(i=>i.Id==S(a,"id")&&i.Kind=="beat-shortlist")??throw new InvalidDataException("That beat shortlist is unavailable.");
        if(!CanReadItem(s,item))throw new UnauthorizedAccessException("Join this workspace before opening its shortlist.");
        if(vote){if(item.Visibility=="community")throw new InvalidOperationException("Public notes do not grant poll membership.");string beat=S(a,"beatId");TerritoryAudio.Get(beat);Experience.BeatVotes.RemoveAll(v=>v.ItemId==item.Id&&v.ProfileId==s.ProfileId);Experience.BeatVotes.Add(new(){ItemId=item.Id,ProfileId=s.ProfileId,BeatId=beat});}
        bool Eligible(string profile)=>profile==item.OwnerId||item.Participants.Contains(profile)||item.Visibility=="crew"&&CrewFor(profile)?.Id==item.CrewId;
        if(vote&&!Eligible(s.ProfileId))throw new UnauthorizedAccessException("Only current workspace participants can choose practice beats.");
        var choices=Experience.BeatVotes.Where(v=>v.ItemId==item.Id&&Eligible(v.ProfileId)).ToArray();
        return new{nonRanked=true,beats=TerritoryAudio.Beats.Select(b=>new{id=b.Id,name=b.Name,votes=choices.Count(v=>v.BeatId==b.Id),selected=choices.Any(v=>v.BeatId==b.Id&&v.ProfileId==s.ProfileId)})};
    }
}
