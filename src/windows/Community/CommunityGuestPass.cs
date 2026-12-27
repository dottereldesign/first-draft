using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    bool HasGuestPass(string profile,string item)=>Experience.GuestPasses.Any(p=>p.ItemId==item&&p.ProfileId==profile&&p.Accepted!=null&&p.Revoked==null&&p.Expires>Now)&&Experience.Items.Any(i=>i.Id==item&&!Blocked(profile,i.OwnerId)&&!Blocked(i.OwnerId,profile));
    object GuestPasses(Session s,JsonElement a)=>new{passes=Experience.GuestPasses.Where(p=>p.ItemId==S(a,"id")&&Experience.Items.Any(i=>i.Id==p.ItemId&&i.OwnerId==s.ProfileId)).Select(p=>new{p.Id,p.ProfileId,p.Contribute,p.Expires,p.Accepted,p.Revoked,artist=Artist(store.Data.Profiles.Single(x=>x.Id==p.ProfileId))})};
    object CreateGuestPass(Session s,JsonElement a)
    {
        var i=Experience.Items.FirstOrDefault(i=>i.Id==S(a,"id")&&i.OwnerId==s.ProfileId&&i.Status!="removed"&&i.Visibility!="community")??throw new UnauthorizedAccessException("Only the owner can invite a guest to a private or crew workspace.");
        var recipient=store.Data.Profiles.FirstOrDefault(p=>!p.Deleted&&p.Username.Equals(S(a,"username").Trim(),StringComparison.OrdinalIgnoreCase))??throw new InvalidDataException("Choose an existing username on this host.");
        if(recipient.Id==s.ProfileId||Blocked(s.ProfileId,recipient.Id)||Blocked(recipient.Id,s.ProfileId))throw new InvalidOperationException("This guest is not available.");Limit("project-pass:"+s.ProfileId,6,TimeSpan.FromDays(1));
        if(Experience.GuestPasses.Count(p=>p.ItemId==i.Id&&p.Revoked==null&&p.Expires>Now)>=10)throw new InvalidOperationException("Keep at most ten active guest passes per project.");
        string code=Random();var pass=new CommunityGuestPass{ItemId=i.Id,ProfileId=recipient.Id,Contribute=B(a,"contribute"),Hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))),Expires=Now.AddHours(24),Created=Now};Experience.GuestPasses.Add(pass);i.Revision++;i.Updated=Now;AfterCommit(()=>InvalidateRelay(i.Id));Audit(s,"guest-pass-created",i.Id);
        return new{id=pass.Id,code,expires=pass.Expires,recipient=recipient.Username,scope=pass.Contribute?"Read this project, attach your own private take and approve your contribution for this project only. No editing other verses, publishing, invitations or extra votes.":"Read project notes and consented rehearsal audio after acceptance. No editing, publication, invitation or voting powers."};
    }
    object AcceptGuestPass(Session s,JsonElement a)
    {
        string code=S(a,"code");if(code.Length!=64)throw new InvalidDataException("Enter the 64-character guest code.");Limit("pass-accept:"+s.ProfileId,20,TimeSpan.FromHours(1));string hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
        var p=Experience.GuestPasses.FirstOrDefault(p=>p.Hash==hash&&p.ProfileId==s.ProfileId&&p.Revoked==null&&p.Expires>Now)??throw new UnauthorizedAccessException("This guest code expired, was revoked or belongs to another profile.");
        var i=Experience.Items.FirstOrDefault(i=>i.Id==p.ItemId&&i.Status!="removed")??throw new InvalidDataException("This workspace is unavailable.");if(Blocked(s.ProfileId,i.OwnerId)||Blocked(i.OwnerId,s.ProfileId))throw new UnauthorizedAccessException("This guest invitation is unavailable.");
        if(!B(a,"accept")){p.Revoked=Now;return new{declined=true};}p.Accepted??=Now;return ItemPublic(i,s);
    }
    object RevokeGuestPass(Session s,JsonElement a)
    {
        var p=Experience.GuestPasses.FirstOrDefault(p=>p.Id==S(a,"passId"))??throw new InvalidDataException("Guest pass not found.");if(p.ProfileId!=s.ProfileId&&!Experience.Items.Any(i=>i.Id==p.ItemId&&i.OwnerId==s.ProfileId))throw new UnauthorizedAccessException("Only the owner or guest can revoke this pass.");p.Revoked??=Now;AfterCommit(()=>InvalidateRelay(p.ItemId));return new{ok=true};
    }
}
