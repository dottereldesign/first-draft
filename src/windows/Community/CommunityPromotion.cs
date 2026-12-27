using System.Text.Json;
namespace MusicLab;
public sealed class CommunityPromotionConsent
{
    public string RecordingId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string MixHash { get; set; } = "";
    public DateTime At { get; set; }
    public bool Approved { get; set; }
}
public sealed partial class TerritoryService
{
    readonly Dictionary<string,string> exportPromotionIds=[];
    IEnumerable<string> PromotionContributors(TerritoryRecording r)=>Experience.Credits.Where(c=>c.RecordingId==r.Id&&c.Accepted!=null&&c.Withdrawn==null).Select(c=>c.ProfileId).Append(r.ProfileId).Distinct();
    bool CanPromote(string id)=>World.Recordings.Find(r=>r.Id==id&&!r.Removed&&r.AllowShare) is {} r&&PromotionContributors(r).All(p=>Experience.PromotionConsents.Any(c=>c.RecordingId==r.Id&&c.ProfileId==p&&c.Approved&&c.MixHash==r.MixSha256));
    object PromotionPermissions(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));if(!VisibleRecording(r,s.ProfileId))throw new InvalidDataException("This recording is unavailable.");
        return new{ready=CanPromote(r.Id),myApproval=PromotionContributors(r).Contains(s.ProfileId),terms="Promotional excerpt permission v1: allow a credited WAV excerpt of up to 15 seconds from this published mix. Revoke to stop future exports. Copies already exported cannot be recalled. This is separate from remix permission.",contributors=PromotionContributors(r).Select(id=>new{name=ProfileById(id).DisplayName,approved=Experience.PromotionConsents.Any(c=>c.RecordingId==r.Id&&c.ProfileId==id&&c.Approved&&c.MixHash==r.MixSha256)})};
    }
    object AgreePromotion(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));if(!PromotionContributors(r).Contains(s.ProfileId))throw new UnauthorizedAccessException("Only a named contributor can approve excerpt use.");bool approve=B(a,"approve");if(approve&&!B(a,"rightsAndTerms"))throw new InvalidOperationException("Confirm you can grant this use and accept the excerpt terms.");
        Experience.PromotionConsents.RemoveAll(c=>c.ProfileId==s.ProfileId&&c.RecordingId==r.Id);Experience.PromotionConsents.Add(new(){RecordingId=r.Id,ProfileId=s.ProfileId,MixHash=r.MixSha256,Approved=approve,At=Now});return PromotionPermissions(s,a);
    }
    public ExportJob PreparePromotion(JsonElement request)
    {
        string token=S(request,"token");var s=Authenticate(token);var r=Recording(S(request.GetProperty("args"),"recordingId"));if(!CanPromote(r.Id)||!VisibleRecording(r,s.ProfileId))throw new UnauthorizedAccessException("This public mix needs every named contributor's current excerpt permission and enabled share cards.");Limit("promo-export:"+s.ProfileId,6,TimeSpan.FromHours(1));
        string metadata=JsonSerializer.Serialize(new{format="First Draft-promotion-v1",title=r.Title,suburb=catalog.Get(r.TerritoryId).Name,artist=ProfileById(r.ProfileId).DisplayName,credits=Experience.Credits.Where(c=>c.RecordingId==r.Id&&c.Accepted!=null&&c.Withdrawn==null).Select(c=>new{c.Name,c.Role}),sourceMixHash=r.MixSha256,terms="promotional-excerpt-1",exported=Now,rankingsMayChange=true});
        return new(token,s.ProfileId,metadata,[("excerpt.wav",store.PathFor(r.MixFile),r.MixSha256)],"private-export-"+Random(),r.Id);
    }
}
