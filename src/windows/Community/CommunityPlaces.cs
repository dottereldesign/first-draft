using System.Text.Json;
namespace MusicLab;

public sealed class CommunityListing
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string OwnerId { get; set; } = "";
    public string Kind { get; set; } = "venue";
    public string Title { get; set; } = "";
    public string TerritoryId { get; set; } = "";
    public string Description { get; set; } = "";
    public string Access { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Disclosure { get; set; } = "";
    public string Status { get; set; } = "draft";
    public int Revision { get; set; } = 1;
    public DateTime Updated { get; set; }
    public DateTime? Expires { get; set; }
    public DateTime? Verified { get; set; }
    public List<string> Artists { get; set; } = [];
    public List<string> Approvals { get; set; } = [];
    public List<string> Tracks { get; set; } = [];
    public List<string> Stops { get; set; } = [];
}
public sealed class CommunityCorrection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ListingId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string Text { get; set; } = "";
    public string Outcome { get; set; } = "";
    public DateTime Created { get; set; }
}
public sealed class CommunityNomination
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = "";
    public string Country { get; set; } = "";
    public string City { get; set; } = "";
    public DateTime Created { get; set; }
}
public sealed partial class TerritoryService
{
    static readonly string[] ListingKinds=["venue","event","diaspora","interview","sound-walk","opportunity","exhibition","history","workshop","festival","benefit","challenge","radio","recap","panel"];
    bool ListingLive(CommunityListing l)=>l.Status=="published"&&(l.Expires==null||l.Expires>Now)&&l.Artists.All(id=>l.Approvals.Contains(id)&&!ProfileById(id).Deleted)&&l.Tracks.All(id=>World.Recordings.Any(r=>r.Id==id&&!r.Removed));
    object ListingFor(Session s,CommunityListing l)
    {
        bool live=ListingLive(l),owned=l.OwnerId==s.ProfileId,reviewer=owned||l.Artists.Contains(s.ProfileId)||s.Moderator;
        // A saved public listing grants update receipts, never access to a subsequent private revision.
        if(!live&&!reviewer)return new{l.Id,l.Kind,Title="Saved listing unavailable",TerritoryId="",Description="This listing was removed, expired or is awaiting fresh approval.",Access="",Contact="",Disclosure="",Status="unavailable",l.Revision,l.Updated,Expires=(DateTime?)null,Verified=(DateTime?)null,Stops=Array.Empty<string>(),saved=true,owned=false,live=false,myApproval=false,approved=false,artists=Array.Empty<object>(),tracks=Array.Empty<object>()};
        return new{l.Id,l.Kind,l.Title,l.TerritoryId,l.Description,l.Access,l.Contact,l.Disclosure,l.Status,l.Revision,l.Updated,l.Expires,l.Verified,l.Stops,saved=Preferences(s.ProfileId).SavedListings.Contains(l.Id),owned,live,myApproval=l.Artists.Contains(s.ProfileId),approved=l.Approvals.Contains(s.ProfileId),artists=l.Artists.Select(id=>Artist(ProfileById(id))),tracks=l.Tracks.Select(id=>World.Recordings.Find(r=>r.Id==id&&VisibleRecording(r,s.ProfileId))).Where(r=>r!=null).Select(r=>RecordingPublic(r!,s.ProfileId))};
    }
    object Listings(Session s,JsonElement a)=>new{kinds=ListingKinds,items=Experience.Listings.Where(l=>(S(a,"kind").Length==0||l.Kind==S(a,"kind"))&&(l.OwnerId==s.ProfileId||l.Artists.Contains(s.ProfileId)||s.Moderator||Preferences(s.ProfileId).SavedListings.Contains(l.Id)||ListingLive(l))&&!Blocked(s.ProfileId,l.OwnerId)).OrderByDescending(l=>l.Updated).Take(200).Select(l=>ListingFor(s,l)),corrections=Experience.Corrections.Where(c=>c.ProfileId==s.ProfileId||s.Moderator||Experience.Listings.Any(l=>l.Id==c.ListingId&&l.OwnerId==s.ProfileId))};
    object SaveListing(Session s,JsonElement a)
    {
        string id=S(a,"id"),kind=S(a,"kind");if(!ListingKinds.Contains(kind))throw new InvalidDataException("Choose a listing type.");
        var l=Experience.Listings.Find(l=>l.Id==id);if(id.Length>0&&l==null)throw new InvalidDataException("Listing unavailable.");if(l!=null&&(l.OwnerId!=s.ProfileId||(int)N(a,"revision")!=l.Revision))throw new InvalidOperationException("Only the owner can edit the current version. Reopen it before saving.");
        var artists=a.TryGetProperty("usernames",out var users)?users.EnumerateArray().Select(x=>store.Data.Profiles.Find(p=>!p.Deleted&&p.Username.Equals(x.GetString(),StringComparison.OrdinalIgnoreCase))?.Id??throw new InvalidDataException("Each artist needs a profile in this world.")).Distinct().ToList():[];
        var tracks=a.TryGetProperty("tracks",out var ts)?ts.EnumerateArray().Select(x=>S(JsonSerializer.SerializeToElement(new{id=x.GetString()}),"id")).Distinct().ToList():[];
        if(tracks.Count>12||artists.Count>30||tracks.Any(id=>!World.Recordings.Any(r=>r.Id==id&&VisibleRecording(r,s.ProfileId))))throw new InvalidDataException("Choose up to 12 available recordings and 30 artists.");
        artists=artists.Concat(tracks.Select(id=>Recording(id).ProfileId)).Distinct().ToList();
        var stops=a.TryGetProperty("stops",out var ss)?ss.EnumerateArray().Select(x=>Clean(x.GetString()??"",400,"public stop and transcript")).ToList():[];if(stops.Count>12)throw new InvalidDataException("Use at most 12 public stops.");
        string territory=S(a,"territoryId");if(territory.Length>0)catalog.Get(territory);string description=Clean(S(a,"description"),4000,"description"),access=Clean(S(a,"access"),1000,"access notes and verification limits"),contact=Clean(S(a,"contact"),200,"public contact route"),title=Clean(S(a,"title"),120,"title");
        DateTime? expires=null;if(S(a,"expires").Length>0){if(!DateTimeOffset.TryParse(S(a,"expires"),out var parsed)||parsed.UtcDateTime<=Now)throw new InvalidDataException("Expiry must be in the future.");expires=parsed.UtcDateTime;}
        if(kind is "opportunity" or "festival" or "event" or "challenge"&&expires==null)throw new InvalidDataException("This listing needs an expiry date.");
        if(l==null){Limit("listing:"+s.ProfileId,10,TimeSpan.FromDays(1));l=new(){OwnerId=s.ProfileId};Experience.Listings.Add(l);}else l.Revision++;
        l.Kind=kind;l.Title=title;l.Description=description;l.Access=access;l.Contact=contact;l.TerritoryId=territory;l.Expires=expires;l.Artists=artists;l.Approvals=[];l.Tracks=tracks;l.Stops=stops;l.Status="draft";l.Verified=null;l.Updated=Now;l.Disclosure=S(a,"disclosure").Trim();if(l.Disclosure.Length>500)throw new InvalidDataException("Keep disclosure under 500 characters.");
        return Listings(s,JsonSerializer.SerializeToElement(new{}));
    }
    object ListingAction(Session s,JsonElement a)
    {
        var l=Experience.Listings.Find(l=>l.Id==S(a,"id"))??throw new InvalidDataException("This listing no longer exists.");string decision=S(a,"decision");
        if(decision=="approve"||decision=="withdraw")
        {
            if(!l.Artists.Contains(s.ProfileId)||(int)N(a,"revision")!=l.Revision)throw new UnauthorizedAccessException("Only a named artist can approve this exact version.");l.Approvals.Remove(s.ProfileId);if(decision=="approve")l.Approvals.Add(s.ProfileId);else l.Status="draft";
        }
        else if(decision=="remove")
        {if(l.OwnerId!=s.ProfileId&&!s.Moderator)throw new UnauthorizedAccessException("Only the owner or host can remove a listing.");l.Status="removed";}
        else if(decision=="publish")
        {
            RequireModerator(s);if((int)N(a,"revision")!=l.Revision||!B(a,"verifiedPublicDetails")||!B(a,"rightsReviewed"))throw new InvalidOperationException("Review this exact version, safe public details, access limitations and permission evidence first.");
            if(!l.Artists.All(l.Approvals.Contains))throw new InvalidOperationException("Each featured artist must approve this version first.");
            if(l.Kind=="workshop"&&!B(a,"safeguardingReviewed"))throw new InvalidOperationException("An adult-supervised safeguarding review is required. Youth self-service accounts remain disabled.");
            l.Verified=Now;l.Status="published";
        }
        else throw new InvalidDataException("Choose an available listing action.");l.Updated=Now;Audit(s,"listing-"+decision,l.Id);return Listings(s,JsonSerializer.SerializeToElement(new{}));
    }
    object CorrectListing(Session s,JsonElement a)
    {
        var l=Experience.Listings.Find(l=>l.Id==S(a,"id"))??throw new InvalidDataException("Listing not found.");if(!ListingLive(l)&&l.OwnerId!=s.ProfileId&&!s.Moderator)throw new UnauthorizedAccessException("That listing is unavailable.");Limit("correction:"+s.ProfileId,10,TimeSpan.FromDays(1));Experience.Corrections.Add(new(){ProfileId=s.ProfileId,ListingId=l.Id,Text=Clean(S(a,"text"),1000,"correction"),Created=Now});return new{received=true};
    }
    object ResolveCorrection(Session s,JsonElement a)
    {
        var c=Experience.Corrections.Find(c=>c.Id==S(a,"id"))??throw new InvalidDataException("Correction unavailable.");if(!s.Moderator&&!Experience.Listings.Any(l=>l.Id==c.ListingId&&l.OwnerId==s.ProfileId))throw new UnauthorizedAccessException("Only the owner or host can resolve this correction.");c.Outcome=Clean(S(a,"outcome"),1000,"outcome");return new{resolved=true};
    }
    object CityNominations(Session s)=>new{coverage="Only Christchurch is competitive. Interest totals do not unlock another city.",receipt=Experience.Nominations.Find(n=>n.ProfileId==s.ProfileId),cities=Experience.Nominations.GroupBy(n=>new{n.Country,n.City}).Select(g=>new{g.Key.Country,g.Key.City,count=g.Count()}).OrderByDescending(g=>g.count)};
    object NominateCity(Session s,JsonElement a)
    {
        Experience.Nominations.RemoveAll(n=>n.ProfileId==s.ProfileId);if(B(a,"withdraw"))return new{withdrawn=true};string country=Clean(S(a,"country"),2,"two-letter country code").ToUpperInvariant();try{_ =new System.Globalization.RegionInfo(country);}catch{throw new InvalidDataException("Choose a valid country code.");}
        string city=Clean(S(a,"city"),80,"city");if(country=="NZ"&&city.Equals("Christchurch",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Christchurch is already available.");Experience.Nominations.Add(new(){ProfileId=s.ProfileId,Country=country,City=city.ToUpperInvariant(),Created=Now});return CityNominations(s);
    }
}
