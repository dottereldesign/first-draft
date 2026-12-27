using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService
{
    static string LinkHash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
    object ProgressCommand(string action, Session s, JsonElement a)
    {
        switch(action)
        {
            case "queue": return QueueState(s);
            case "saveQueue": return SaveQueue(s,a);
            case "createLink": return CreateCommunityLink(s,a);
            case "acceptLink": return AcceptCommunityLink(s,a);
            case "revokeLink":
                var link=Experience.Links.Find(l=>l.Id==S(a,"id")&&l.OwnerId==s.ProfileId)??throw new UnauthorizedAccessException("Only the sender can revoke this link.");
                link.Revoked??=Now;return new{ok=true};
            case "growth": return Growth(s);
            case "activateReferral": return ActivateReferral(s,a);
            case "credits": return CreditState(s,a);
            case "inviteCredit": return InviteCredit(s,a);
            case "replyCredit": return ReplyCredit(s,a);
            case "exposure":
                if(!Preferences(s.ProfileId).Measurement)return new{saved=false};
                var r=Recording(S(a,"recordingId"));if(!VisibleRecording(r,s.ProfileId))throw new InvalidDataException("That recording is unavailable.");
                Experience.Exposures.RemoveAll(e=>e.Day<Now.Date.AddDays(-28));
                if(!Experience.Exposures.Any(e=>e.ProfileId==s.ProfileId&&e.RecordingId==r.Id&&e.Day==Now.Date)&&Experience.Exposures.Count<20000)Experience.Exposures.Add(new(){ProfileId=s.ProfileId,RecordingId=r.Id,Day=Now.Date});
                return new{saved=true};
            case "archiveSeason":
                RequireModerator(s);if(Experience.Seasons.Count>=120)throw new InvalidOperationException("The local archive has reached 120 snapshots. Export the existing archive first.");
                var archive=new CommunitySeason{Title=Clean(S(a,"title"),80,"snapshot title"),At=Now,BoundaryVersion=World.BoundaryVersion};
                foreach(var area in catalog.Areas){var c=Champion(area.Id);archive.Rows.Add(new(){TerritoryId=area.Id,RecordingId=c?.Id??"",Artist=c==null?"":store.Data.Profiles.Single(p=>p.Id==c.ProfileId).DisplayName,Crew=c==null?"":CrewFor(c.ProfileId)?.Name??"",Votes=c==null?0:Votes(c.Id)});}
                Experience.Seasons.Add(archive);Audit(s,"archive-snapshot",archive.Id);return new{archive,allTimeVotesUnchanged=true};
            case "seasons": return new{archives=Experience.Seasons,rule="Dated all-time snapshots. No vote reset, seasonal crown or rule change."};
            case "deliverNotices": DeliverNotices(s);return Inbox(s);
            case "reminderPlan": return ReminderPlan(s);
            case "reminderDue":
                var item=Experience.Items.Find(i=>i.Id==S(a,"id")&&i.Revision==(int)N(a,"revision"));var pref=Preferences(s.ProfileId);
                return new{deliver=pref.EventReminders&&!QuietNow(pref)&&item!=null&&item.Status is not ("removed" or "cancelled")&&CanReadItem(s,item)&&item.Starts>Now&&item.Starts<=Now.AddMinutes(30),title=item!=null&&CanReadItem(s,item)?item.Title:""};
            default: throw new InvalidDataException("That community action is unavailable.");
        }
    }
    object QueueState(Session s)
    {
        var q=Experience.Queues.Find(q=>q.ProfileId==s.ProfileId)??new(){ProfileId=s.ProfileId};
        var tracks=q.Tracks.Select(id=>World.Recordings.Find(r=>r.Id==id&&VisibleRecording(r,s.ProfileId))).Where(r=>r!=null).ToArray();
        return new{enabled=Preferences(s.ProfileId).SaveQueue,revision=q.Revision,tracks=tracks.Select(r=>RecordingPublic(r!,s.ProfileId)),current=tracks.Any(r=>r!.Id==q.Current)?q.Current:"",position=q.Position,unavailable=q.Tracks.Count-tracks.Length};
    }
    object SaveQueue(Session s,JsonElement a)
    {
        if(!Preferences(s.ProfileId).SaveQueue)throw new InvalidOperationException("Enable saved queues in Settings first.");
        var ids=a.TryGetProperty("tracks",out var list)&&list.ValueKind==JsonValueKind.Array?list.EnumerateArray().Select(x=>x.GetString()??"").Distinct().ToList():[];
        if(ids.Count>100||ids.Any(id=>!World.Recordings.Any(r=>r.Id==id&&VisibleRecording(r,s.ProfileId))))throw new InvalidDataException("Choose up to 100 available public recordings.");
        var q=Experience.Queues.Find(q=>q.ProfileId==s.ProfileId);if(q!=null&&(int)N(a,"revision")!=q.Revision)throw new InvalidOperationException("Your queue changed on another device. Reopen the saved queue before replacing it.");
        string current=S(a,"current");double position=N(a,"position");if((current.Length>0&&!ids.Contains(current))||!double.IsFinite(position)||position<0||position>30)throw new InvalidDataException("Invalid queue position.");
        if(q==null){q=new(){ProfileId=s.ProfileId};Experience.Queues.Add(q);}q.Tracks=ids;q.Current=current;q.Position=position;q.Revision++;return QueueState(s);
    }
    void PruneCommunityLinks()
    {
        Experience.Links.RemoveAll(l=>l.Expires<Now.AddDays(-30));
        Experience.Referrals.RemoveAll(r=>r.Activated==null&&r.Accepted<Now.AddDays(-30));
    }
    object CreateCommunityLink(Session s,JsonElement a)
    {
        PruneCommunityLinks();
        string kind=S(a,"kind","crew");if(kind is not ("crew" or "referral"))throw new InvalidDataException("Choose Crew or Referral.");
        string subject="",recipient="";
        if(kind=="crew")
        {
            var crew=CrewFor(s.ProfileId)??throw new InvalidOperationException("Create or join a crew first.");if(!Organises(s.ProfileId,crew.Id))throw new UnauthorizedAccessException("Only organisers and leaders can invite.");subject=crew.Id;
            recipient=store.Data.Profiles.Find(p=>!p.Deleted&&p.Username.Equals(S(a,"username"),StringComparison.OrdinalIgnoreCase))?.Id??throw new InvalidDataException("Choose an existing username. The invitation belongs only to that account.");
            if(recipient==s.ProfileId||Blocked(s.ProfileId,recipient)||Blocked(recipient,s.ProfileId))throw new InvalidOperationException("That artist cannot be invited.");
        }
        Limit("community-link:"+s.ProfileId,12,TimeSpan.FromDays(1));if(Experience.Links.Count>=20000)throw new InvalidOperationException("The local link ledger is full.");
        string code=Random();var l=new CommunityLink{Kind=kind,OwnerId=s.ProfileId,RecipientId=recipient,SubjectId=subject,Hash=LinkHash(code),Created=Now,Expires=Now.AddDays(7)};Experience.Links.Add(l);
        return new{id=l.Id,code,kind,expires=l.Expires,route="?invite="+code,explanation="This link is for this Windows world. Keep the code to paste after installation or account switching. Acceptance is always explicit."};
    }
    object AcceptCommunityLink(Session s,JsonElement a)
    {
        Limit("community-link-accept",120,TimeSpan.FromHours(1));string code=S(a,"code");if(code.Length!=64)throw new InvalidDataException("Use the complete invitation code.");
        var l=Experience.Links.Find(l=>l.Hash==LinkHash(code)&&l.Revoked==null&&l.Expires>Now)??throw new InvalidDataException("This link expired, was revoked, or belongs to another Windows world.");
        if(l.OwnerId==s.ProfileId||Blocked(s.ProfileId,l.OwnerId)||Blocked(l.OwnerId,s.ProfileId))throw new InvalidOperationException("This invitation is not available to this account.");
        if(l.Kind=="crew")
        {
            if(l.RecipientId!=s.ProfileId)throw new UnauthorizedAccessException("Switch to the account named by the sender before accepting.");var crew=RequireCrew(l.SubjectId);
            if(!Organises(l.OwnerId,crew.Id))throw new InvalidOperationException("The sender no longer organises this crew.");
            if(!B(a,"accept"))return new{kind=l.Kind,title="Join ["+crew.Name+"]",alreadyMember=Membership(s.ProfileId)?.CrewId==crew.Id};
            if(Membership(s.ProfileId)?.CrewId==crew.Id)return new{accepted=true,alreadyMember=true};
            if(Membership(s.ProfileId)!=null)throw new InvalidOperationException("Leave your current crew before accepting.");
            World.Memberships.Add(new(){CrewId=crew.Id,ProfileId=s.ProfileId,Joined=Now});CancelOtherInvites(s.ProfileId);l.Accepted??=Now;return new{accepted=true};
        }
        if(!B(a,"accept"))return new{kind=l.Kind,title="Record that "+ProfileById(l.OwnerId).DisplayName+" invited you",explanation="Optional local attribution. No votes, reviews, cash or automatic founder seat are required or awarded."};
        if(Experience.Referrals.Any(r=>r.ProfileId==s.ProfileId))throw new InvalidOperationException("This account already has a referral receipt.");
        if(Profile(s).Created<l.Created)throw new InvalidOperationException("Referral receipts are for new accounts created after the invitation.");
        if(World.Devices.Any(d=>d.ProfileId==s.ProfileId&&World.Devices.Any(other=>other.ProfileId==l.OwnerId&&other.Id==d.Id)))throw new InvalidOperationException("Shared-device referrals need host review; they do not earn automatic rewards.");
        Experience.Referrals.Add(new(){ProfileId=s.ProfileId,ReferrerId=l.OwnerId,LinkId=l.Id,Accepted=Now});return new{accepted=true,activated=false};
    }
    AppProfile ProfileById(string id)=>store.Data.Profiles.Single(p=>p.Id==id);
    object ActivateReferral(Session s,JsonElement a)
    {
        RequireModerator(s);var r=Experience.Referrals.Find(r=>r.ProfileId==S(a,"profileId"))??throw new InvalidDataException("No referral receipt for this account.");
        if(!B(a,"reviewedPerson")||!B(a,"completedSession"))throw new InvalidOperationException("Confirm a distinct person completed a pilot session. Votes and positive feedback never qualify a referral.");
        r.Activated??=Now;r.Rewarded??=Now;Audit(s,"referral-reviewed",r.ProfileId,"Distinct participant and session checked; cosmetic thank-you badge only.");return new{activated=true,reward="Community helper badge",rankedAdvantage=false};
    }
    object Growth(Session s)=>new{links=Experience.Links.Where(l=>l.OwnerId==s.ProfileId).Select(l=>new{l.Id,l.Kind,l.Created,l.Expires,l.Revoked,l.Accepted}),receipt=Experience.Referrals.Find(r=>r.ProfileId==s.ProfileId),activations=Experience.Referrals.Count(r=>r.ReferrerId==s.ProfileId&&r.Activated!=null),helperBadge=Experience.Referrals.Any(r=>r.ReferrerId==s.ProfileId&&r.Rewarded!=null),pending=s.Moderator?Experience.Referrals.Where(r=>r.Activated==null).Select(r=>new{r.ProfileId,artist=ProfileById(r.ProfileId).DisplayName}):null};
    object CreditState(Session s,JsonElement a)=>new{credits=Experience.Credits.Where(c=>(S(a,"recordingId").Length==0?c.ProfileId==s.ProfileId:c.RecordingId==S(a,"recordingId"))&&(c.ProfileId==s.ProfileId||c.Accepted!=null||World.Recordings.Any(r=>r.Id==c.RecordingId&&r.ProfileId==s.ProfileId))&&World.Recordings.Any(r=>r.Id==c.RecordingId&&VisibleRecording(r,s.ProfileId))).Select(c=>new{c.Id,c.RecordingId,c.Role,c.Name,c.Accepted,c.Withdrawn,mine=c.ProfileId==s.ProfileId})};
    object InviteCredit(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));if(r.ProfileId!=s.ProfileId)throw new UnauthorizedAccessException("Only this recording's owner can propose a credit.");
        string role=S(a,"role");if(role is not ("performer" or "lyricist" or "producer"))throw new InvalidDataException("Choose performer, lyricist or producer.");
        var p=store.Data.Profiles.Find(p=>!p.Deleted&&p.Username.Equals(S(a,"username"),StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException("Use the contributor's existing username.");if(Blocked(p.Id,s.ProfileId)||Blocked(s.ProfileId,p.Id))throw new InvalidOperationException("This contributor is unavailable.");
        if(Experience.Credits.Any(c=>c.RecordingId==r.Id&&c.ProfileId==p.Id&&c.Role==role&&c.Withdrawn==null))return CreditState(s,a);
        Limit("credit-invite:"+s.ProfileId,20,TimeSpan.FromDays(1));Experience.Credits.Add(new(){RecordingId=r.Id,ProfileId=p.Id,Name=p.DisplayName,Role=role,Created=Now});return CreditState(s,a);
    }
    object ReplyCredit(Session s,JsonElement a)
    {
        var c=Experience.Credits.Find(c=>c.Id==S(a,"id")&&c.ProfileId==s.ProfileId)??throw new UnauthorizedAccessException("Only the credited person can respond.");
        if(B(a,"accept")){if(c.Withdrawn!=null)throw new InvalidOperationException("Ask for a new credit invitation after withdrawal.");c.Accepted??=Now;}else c.Withdrawn??=Now;
        return CreditState(s,a);
    }
    bool QuietNow(CommunityPreferences p)
    {
        int h=TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(Now,DateTimeKind.Utc),TimeZoneInfo.FindSystemTimeZoneById(p.TimeZone)).Hour;
        return p.QuietStart!=p.QuietEnd&&(p.QuietStart<p.QuietEnd?h>=p.QuietStart&&h<p.QuietEnd:h>=p.QuietStart||h<p.QuietEnd);
    }
    object ReminderPlan(Session s)=>new{profileId=s.ProfileId,worldId=World.Id,items=Experience.Items.Where(i=>Preferences(s.ProfileId).EventReminders&&i.Starts>Now&&i.Starts<Now.AddDays(7)&&i.Status is not ("removed" or "cancelled")&&CanReadItem(s,i)&&(i.OwnerId==s.ProfileId||i.Participants.Contains(s.ProfileId)||i.CrewId==CrewFor(s.ProfileId)?.Id)).OrderBy(i=>i.Starts).Take(32).Select(i=>new{id=i.Id,revision=i.Revision,dueMs=new DateTimeOffset(DateTime.SpecifyKind(i.Starts!.Value.AddMinutes(-30),DateTimeKind.Utc)).ToUnixTimeMilliseconds()}),delivery="Local inexact reminders; the phone rechecks the host before showing a notification. Offline, expired sign-in, cancellation and quiet hours stay silent."};
    void DeliverNotices(Session s)
    {
        PruneCommunityLinks();
        var p=SavedPreferences(s.ProfileId);Experience.Notices.RemoveAll(n=>n.Due<Now.AddDays(-28));
        Experience.Notices.RemoveAll(n=>n.ProfileId==s.ProfileId&&(n.Kind=="session"&&(!p.EventReminders||!Experience.Items.Any(i=>i.Id==n.SubjectId&&i.Revision==n.Revision&&i.Status is not ("cancelled" or "removed")&&CanReadItem(s,i)))||n.Kind=="digest"&&!p.ChallengerDigest||n.Kind=="welcome"&&!p.WelcomePrompts));
        void Add(string id,string kind,string subject,string title,DateTime due,int revision=0){if(!Experience.Notices.Any(n=>n.Id==id)&&Experience.Notices.Count<20000)Experience.Notices.Add(new(){Id=id,ProfileId=s.ProfileId,Kind=kind,SubjectId=subject,Title=title,Due=due,Revision=revision});}
        if(p.EventReminders)foreach(var i in Experience.Items.Where(i=>i.Starts!=null&&i.Starts>Now&&i.Starts<=Now.AddMinutes(30)&&i.Status is not ("removed" or "cancelled")&&CanReadItem(s,i)&&(i.OwnerId==s.ProfileId||i.Participants.Contains(s.ProfileId)||i.CrewId==CrewFor(s.ProfileId)?.Id)))Add("session-"+s.ProfileId+i.Id+i.Revision,"session",i.Id,i.Title+" · starts "+TimeZoneInfo.ConvertTimeFromUtc(i.Starts!.Value,TimeZoneInfo.FindSystemTimeZoneById(p.TimeZone)).ToString("g"),i.Starts.Value.AddMinutes(-30),i.Revision);
        if(p.WelcomePrompts&&!Experience.Notices.Any(n=>n.ProfileId==s.ProfileId&&n.Kind=="welcome"))Add("welcome-"+s.ProfileId,"welcome","","Welcome. Try a private take, save your suburb, or invite a friend. You can turn these prompts off in Settings.",Now);
        if(QuietNow(p))return;
        if(p.ChallengerDigest&&(p.LastDigest==null||p.LastDigest<=Now.AddHours(-p.DigestHours)))
        {
            var areas=p.Suburbs.Append(Profile(s).HomeTerritoryId);int count=World.Recordings.Count(r=>r.Created>(p.LastDigest??Now.AddDays(-1))&&VisibleRecording(r,s.ProfileId)&&(areas.Contains(r.TerritoryId)||p.Artists.Contains(r.ProfileId)));
            if(count>0){Add("digest-"+s.ProfileId+Now.Ticks,"digest","",count+" new recording"+(count==1?"":"s")+" in your followed scene",Now);p.LastDigest=Now;}
        }
        foreach(var n in Experience.Notices.Where(n=>n.ProfileId==s.ProfileId&&n.Delivered==null&&n.Due<=Now))n.Delivered=Now;
    }
}
