using System.Text.Json;
namespace MusicLab;

public sealed class CommunityRematch
{
    public bool Duet { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SenderId { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string ItemId { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime Starts { get; set; }
    public DateTime Expires { get; set; }
}

public sealed partial class TerritoryService
{
    bool RematchAvailable(CommunityRematch r)=>!Blocked(r.SenderId,r.RecipientId)&&!Blocked(r.RecipientId,r.SenderId)&&store.Data.Profiles.Any(p=>p.Id==r.SenderId&&!p.Deleted)&&store.Data.Profiles.Any(p=>p.Id==r.RecipientId&&!p.Deleted);
    object Rematches(Session s)=>new{enabled=Preferences(s.ProfileId).RematchInvites,items=Experience.Rematches.Where(r=>(r.SenderId==s.ProfileId||r.RecipientId==s.ProfileId)&&RematchAvailable(r)).OrderByDescending(r=>r.Created).Take(100).Select(r=>new{r.Id,r.Title,r.Starts,r.Expires,r.ItemId,sent=r.SenderId==s.ProfileId,status=r.Status=="pending"&&r.Expires<=Now?"expired":r.Status,artist=Artist(store.Data.Profiles.Single(p=>p.Id==(r.SenderId==s.ProfileId?r.RecipientId:r.SenderId)))})};
    object CreateRematch(Session s,JsonElement a)
    {
        string recipient=S(a,"profileId");var profile=store.Data.Profiles.FirstOrDefault(p=>p.Id==recipient&&!p.Deleted);
        if(profile==null||recipient==s.ProfileId||(B(a,"duet")?(!Preferences(recipient).DuetMatching||!Preferences(s.ProfileId).DuetMatching):!Preferences(recipient).RematchInvites)||Blocked(recipient,s.ProfileId)||Blocked(s.ProfileId,recipient))throw new InvalidOperationException("This artist is not accepting rematches. They can opt in through Settings.");
        string title=Clean(S(a,"title"),120,"session title");if(!DateTimeOffset.TryParse(S(a,"starts"),out var start)||start.UtcDateTime<Now.AddMinutes(15)||start.UtcDateTime>Now.AddDays(14))throw new InvalidDataException("Choose a time between 15 minutes and 14 days from now.");
        var old=Experience.Rematches.FirstOrDefault(r=>r.SenderId==s.ProfileId&&r.RecipientId==recipient&&r.Created>Now.AddDays(-7)&&r.Status is "pending" or "declined");
        if(old!=null)throw new InvalidOperationException("Give this artist a week before sending another invitation. A decline never changes rankings.");
        Limit("rematch:"+s.ProfileId,6,TimeSpan.FromDays(1));var r=new CommunityRematch{Duet=B(a,"duet"),SenderId=s.ProfileId,RecipientId=recipient,Title=title,Created=Now,Starts=start.UtcDateTime,Expires=start.UtcDateTime<Now.AddDays(3)?start.UtcDateTime:Now.AddDays(3)};Experience.Rematches.Add(r);return Rematches(s);
    }
    object ReplyRematch(Session s,JsonElement a)
    {
        var r=Experience.Rematches.FirstOrDefault(r=>r.Id==S(a,"id")&&(r.SenderId==s.ProfileId||r.RecipientId==s.ProfileId))??throw new UnauthorizedAccessException("This invitation is not addressed to you.");string decision=S(a,"decision");
        if(decision=="cancel")
        {
            if(r.Status is "pending" or "accepted"){r.Status="cancelled";var item=Experience.Items.Find(i=>i.Id==r.ItemId);if(item!=null){item.Status="cancelled";item.Revision++;item.Updated=Now;AfterCommit(()=>InvalidateRelay(item.Id));}}return Rematches(s);
        }
        if(r.RecipientId!=s.ProfileId)throw new UnauthorizedAccessException("Only the invited artist can accept or decline.");
        if(r.Status=="accepted"&&decision=="accept")return Rematches(s);
        if(r.Status!="pending"||r.Expires<=Now||!RematchAvailable(r)||(r.Duet?(!Preferences(s.ProfileId).DuetMatching||!Preferences(r.SenderId).DuetMatching):!Preferences(s.ProfileId).RematchInvites))throw new InvalidOperationException("This invitation is no longer available.");
        if(decision=="decline")r.Status="declined";
        else if(decision=="accept")
        {
            r.Status="accepted";var item=new CommunityWorkspaceItem{OwnerId=r.SenderId,Kind="rehearsal",Title=r.Title,Text="Friendly rematch. Agree to the current project version before sharing any audio. This session does not award official suburb votes or change a crown.",Participants=[r.RecipientId],Starts=r.Starts,Created=Now,Updated=Now};Experience.Items.Add(item);r.ItemId=item.Id;
        }
        else throw new InvalidDataException("Choose accept, decline or cancel.");
        Audit(s,"rematch-"+r.Status,r.Id);return Rematches(s);
    }
}
