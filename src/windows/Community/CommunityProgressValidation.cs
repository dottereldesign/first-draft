namespace MusicLab;

public static class CommunityProgressValidation
{
    public static void Check(LibraryData data)
    {
        static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok){if(!ok)throw new InvalidDataException("Invalid library: community continuity data is damaged.");}
        static bool Id(string? id)=>Guid.TryParseExact(id,"N",out _);
        static bool Text(string? value,int max)=>value!=null&&value.Length<=max;
        var w=data.Territories;var x=w.Experience;
        bool Profile(string? id)=>data.Profiles.Any(p=>p.Id==id);
        bool Track(string? id)=>w.Recordings.Any(r=>r.Id==id);
        Require(x.PromotionConsents!=null&&x.PromotionConsents.Count<=100000&&x.PromotionConsents.Select(c=>(c.ProfileId,c.RecordingId)).Distinct().Count()==x.PromotionConsents.Count);foreach(var c in x.PromotionConsents)Require(c!=null&&Profile(c.ProfileId)&&Track(c.RecordingId)&&Text(c.MixHash,64));
        Require(x.Queues!=null&&x.Links!=null&&x.Referrals!=null&&x.Notices!=null&&x.Credits!=null&&x.Exposures!=null&&x.Seasons!=null&&x.RemixPermissions!=null&&x.Listings!=null&&x.Corrections!=null&&x.Nominations!=null);
        Require(x.Queues!.Count<=data.Profiles.Count&&x.Queues.Select(q=>q.ProfileId).Distinct().Count()==x.Queues.Count);
        foreach(var q in x.Queues)Require(q!=null&&Profile(q.ProfileId)&&q.Tracks!=null&&q.Tracks.Count<=100&&q.Tracks.All(Track)&&q.Tracks.Distinct().Count()==q.Tracks.Count&&q.Current!=null&&(q.Current.Length==0||q.Tracks.Contains(q.Current))&&double.IsFinite(q.Position)&&q.Position is >=0 and <=30&&q.Revision>=0);
        Require(x.Links!.Count<=20000&&x.Links.Select(l=>l.Id).Distinct().Count()==x.Links.Count);
        foreach(var l in x.Links)Require(l!=null&&Id(l.Id)&&Profile(l.OwnerId)&&l.Kind is "crew" or "referral"&&l.RecipientId!=null&&(l.RecipientId.Length==0||Profile(l.RecipientId))&&l.SubjectId!=null&&(l.Kind!="crew"||w.Crews.Any(c=>c.Id==l.SubjectId))&&l.Hash!=null&&System.Text.RegularExpressions.Regex.IsMatch(l.Hash,"^[A-F0-9]{64}$")&&l.Expires>l.Created);
        Require(x.Referrals!.Count<=data.Profiles.Count&&x.Referrals.Select(r=>r.ProfileId).Distinct().Count()==x.Referrals.Count);
        foreach(var r in x.Referrals)Require(r!=null&&Profile(r.ProfileId)&&Profile(r.ReferrerId)&&r.ProfileId!=r.ReferrerId&&Id(r.LinkId)&&(r.Rewarded==null||r.Activated!=null));
        Require(x.Notices!.Count<=20000&&x.Notices.Select(n=>n.Id).Distinct().Count()==x.Notices.Count);
        foreach(var n in x.Notices)Require(n!=null&&Text(n.Id,200)&&Profile(n.ProfileId)&&n.Kind is "session" or "welcome" or "digest"&&Text(n.Title,500)&&Text(n.SubjectId,32)&&n.Revision>=0);
        Require(x.Credits!.Count<=100000&&x.Credits.Select(c=>c.Id).Distinct().Count()==x.Credits.Count);
        foreach(var c in x.Credits)Require(c!=null&&Id(c.Id)&&Track(c.RecordingId)&&Profile(c.ProfileId)&&c.Role is "performer" or "lyricist" or "producer"&&Text(c.Name,120));
        Require(x.Exposures!.Count<=20000);foreach(var e in x.Exposures)Require(e!=null&&Profile(e.ProfileId)&&Track(e.RecordingId));
        Require(x.Seasons!.Count<=120&&x.Seasons.Select(s=>s.Id).Distinct().Count()==x.Seasons.Count);foreach(var s in x.Seasons)Require(s!=null&&Id(s.Id)&&Text(s.Title,80)&&Text(s.BoundaryVersion,120)&&s.Rows!=null&&s.Rows.Count<=88&&s.Rows.All(r=>r!=null&&Text(r.TerritoryId,40)&&Text(r.Artist,60)&&Text(r.Crew,40)&&r.Votes>=0&&r.RecordingId!=null&&(r.RecordingId.Length==0||Track(r.RecordingId))));
        Require(x.RemixPermissions!.Count<=100000&&x.RemixPermissions.Select(p=>p.Id).Distinct().Count()==x.RemixPermissions.Count);foreach(var p in x.RemixPermissions)Require(p!=null&&Id(p.Id)&&Profile(p.OwnerId)&&Profile(p.RecipientId)&&Track(p.RecordingId)&&x.Items.Any(i=>i.Id==p.ItemId)&&Text(p.Credit,120)&&p.Terms=="revocable-local-1");
        foreach(var p in x.Preferences){Require(p.SavedListings!=null&&p.SavedListings.Count<=200&&p.SavedListings.Distinct().Count()==p.SavedListings.Count&&p.SavedListings.All(id=>x.Listings.Any(l=>l.Id==id)));Require(p.DigestHours is 24 or 168&&Text(p.TimeZone,100));try{TimeZoneInfo.FindSystemTimeZoneById(p.TimeZone);}catch{Require(false);}}
        foreach(var i in x.Items)Require(i.PublishedFile!=null&&(i.PublishedFile.Length==0||i.PublishedFile=="territories/showcases/"+i.Id+"-"+i.PublishedRevision+".wav")&&i.PublishedRevision>=0&&i.PublishedRevision<=i.Revision);
        foreach(var s in x.Stems)Require(s.PermissionId!=null&&(s.PermissionId.Length==0||x.RemixPermissions.Any(p=>p.Id==s.PermissionId)));
        Require(x.Listings!.Count<=10000&&x.Listings.Select(l=>l.Id).Distinct().Count()==x.Listings.Count);
        foreach(var l in x.Listings)Require(l!=null&&Id(l.Id)&&Profile(l.OwnerId)&&Text(l.Kind,40)&&Text(l.Title,120)&&Text(l.Description,4000)&&Text(l.Access,1000)&&Text(l.Contact,200)&&Text(l.Disclosure,500)&&Text(l.TerritoryId,40)&&l.Status is "draft" or "published" or "removed"&&l.Revision>0&&l.Artists!=null&&l.Artists.Count<=42&&l.Artists.All(Profile)&&l.Approvals!=null&&l.Approvals.All(l.Artists.Contains)&&l.Tracks!=null&&l.Tracks.Count<=12&&l.Tracks.All(Track)&&l.Stops!=null&&l.Stops.Count<=12&&l.Stops.All(s=>Text(s,400)));
        Require(x.Corrections!.Count<=100000&&x.Corrections.Select(c=>c.Id).Distinct().Count()==x.Corrections.Count);foreach(var c in x.Corrections)Require(c!=null&&Id(c.Id)&&Profile(c.ProfileId)&&x.Listings.Any(l=>l.Id==c.ListingId)&&Text(c.Text,1000)&&Text(c.Outcome,1000));
        Require(x.Nominations!.Count<=data.Profiles.Count&&x.Nominations.Select(n=>n.ProfileId).Distinct().Count()==x.Nominations.Count);foreach(var n in x.Nominations)Require(n!=null&&Id(n.Id)&&Profile(n.ProfileId)&&Text(n.Country,2)&&Text(n.City,80));
    }
}
