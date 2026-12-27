using System.Security.Cryptography;
using System.Text.Json;
namespace MusicLab;

public sealed partial class TerritoryService
{
    IEnumerable<string> Contributors(CommunityWorkspaceItem i)=>i.Participants.Append(i.OwnerId).Concat(Experience.Stems.Where(x=>x.ItemId==i.Id).Select(x=>x.ProfileId)).Distinct();
    bool CanContribute(Session s,CommunityWorkspaceItem i)=>i.OwnerId==s.ProfileId||i.Participants.Contains(s.ProfileId)||Experience.GuestPasses.Any(p=>p.ItemId==i.Id&&p.ProfileId==s.ProfileId&&p.Contribute&&p.Accepted!=null&&p.Revoked==null&&p.Expires>Now)&&HasGuestPass(s.ProfileId,i.Id);
    bool SourcePermission(CommunityStem stem)=>stem.PermissionId.Length==0||Experience.RemixPermissions.Any(p=>p.Id==stem.PermissionId&&p.Revoked==null&&p.ItemId==stem.ItemId&&World.Recordings.Any(r=>r.Id==p.RecordingId&&!r.Removed));
    bool PublicationConsent(CommunityWorkspaceItem i)=>i.Status is not ("removed" or "cancelled")&&Contributors(i).All(id=>!ProfileById(id).Deleted&&Experience.Agreements.Any(a=>a.ItemId==i.Id&&a.ProfileId==id&&a.Revision==i.Revision&&a.Scope=="publication"))&&Experience.Stems.Where(x=>x.ItemId==i.Id).All(SourcePermission);
    object PublicShowcases(string token)
    {
        string? viewer=null;try{viewer=Authenticate(token).ProfileId;}catch(UnauthorizedAccessException){}
        return new{nonRanked=true,items=Experience.Items.Where(i=>i.PublishedRevision==i.Revision&&i.PublishedFile.Length>0&&PublicationConsent(i)&&Contributors(i).All(id=>!Blocked(viewer,id))).OrderByDescending(i=>i.PublishedAt).Take(100).Select(i=>new{id=i.Id,title=i.Title,territoryId=i.TerritoryId,published=i.PublishedAt,revision=i.Revision,url=Media("showcase-"+i.Id,i.PublishedFile),credits=Experience.Agreements.Where(a=>a.ItemId==i.Id&&a.Revision==i.Revision).Select(a=>new{name=a.Credit,role="contributor"}),description="Community showcase · no official votes or crowns"})};
    }
    public object CompleteRelayPublication(RelayJob job)
    {
        var s=Authenticate(S(job.Request,"token"));var item=RelayItem(s,job.ItemId);
        if(item.OwnerId!=s.ProfileId)throw new UnauthorizedAccessException("Only the project owner can publish this agreed version.");
        if(item.Revision!=job.Revision||!PublicationConsent(item))throw new InvalidOperationException("Every contributor must approve publication of this exact version. Review any revoked source permissions first.");
        if(!B(job.Request.GetProperty("args"),"confirmPublic"))throw new InvalidOperationException("Confirm this version will be listenable by anyone connected to this world, separately from rankings.");
        if(item.PublishedRevision==item.Revision&&item.PublishedFile.Length>0&&File.Exists(store.PathFor(item.PublishedFile)))return new{published=true,nonRanked=true,url=Media("showcase-"+item.Id,item.PublishedFile)};
        string destination="territories/showcases/"+item.Id+"-"+item.Revision+".wav";Directory.CreateDirectory(store.PathFor("territories/showcases"));
        File.Copy(relayCache[job.Fingerprint],store.PathFor(destination),true);
        try{store.CommitTerritories(()=>{var committed=Experience.Items.Single(i=>i.Id==job.ItemId);committed.PublishedFile=destination;committed.PublishedRevision=committed.Revision;committed.PublishedAt=Now;Audit(s,"publish-showcase",committed.Id);return true;});}
        catch{File.Delete(store.PathFor(destination));throw;}
        return new{published=true,nonRanked=true,url=Media("showcase-"+item.Id,destination)};
    }
    object RemixPermissions(Session s)=>new{terms="Revocable local permission v1: use this original vocal only in the named project. Public release needs approval of the exact project version by every contributor. Revocation stops new use and hides the local derivative; already exported copies cannot be recalled.",permissions=Experience.RemixPermissions.Where(p=>p.OwnerId==s.ProfileId||p.RecipientId==s.ProfileId).Select(p=>new{p.Id,p.RecordingId,p.ItemId,p.Credit,p.Terms,p.Revoked,owned=p.OwnerId==s.ProfileId}),contributions=Experience.Stems.Where(x=>x.ProfileId==s.ProfileId).Select(x=>new{x.ItemId,x.Title})};
    object GrantRemix(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));if(r.ProfileId!=s.ProfileId)throw new UnauthorizedAccessException("Only the original artist can grant this permission.");var i=Experience.Items.Find(i=>i.Id==S(a,"itemId")&&i.Kind is "relay" or "rehearsal"&&i.Status is not ("removed" or "cancelled"))??throw new InvalidDataException("Ask the recipient for their audio project ID.");
        if(Blocked(s.ProfileId,i.OwnerId)||Blocked(i.OwnerId,s.ProfileId))throw new UnauthorizedAccessException("This project is unavailable.");
        if(!B(a,"rightsConfirmed")||!B(a,"acceptTerms"))throw new InvalidOperationException("Confirm ownership of the vocal and accept revocable-local-1 terms. This permission does not clear anyone else's work.");
        if(Experience.RemixPermissions.Any(p=>p.RecordingId==r.Id&&p.ItemId==i.Id&&p.Revoked==null))return RemixPermissions(s);
        Limit("remix-permit:"+s.ProfileId,12,TimeSpan.FromDays(1));Experience.RemixPermissions.Add(new(){OwnerId=s.ProfileId,RecipientId=i.OwnerId,RecordingId=r.Id,ItemId=i.Id,Credit=Clean(S(a,"credit",Profile(s).DisplayName),120,"credit"),Created=Now});
        return RemixPermissions(s);
    }
    object AttachRemix(Session s,JsonElement a)
    {
        var permit=Experience.RemixPermissions.Find(p=>p.Id==S(a,"permissionId")&&p.RecipientId==s.ProfileId&&p.Revoked==null)??throw new UnauthorizedAccessException("An active source permission for your project is required.");var item=RelayItem(s,permit.ItemId);var r=Recording(permit.RecordingId);
        if(Experience.Stems.Any(x=>x.ItemId==item.Id&&x.PermissionId==permit.Id))return RelayStems(s,JsonSerializer.SerializeToElement(new{id=item.Id}));
        if((int)N(a,"revision")!=item.Revision)throw new InvalidOperationException("Reopen the current project version.");
        var raw=AudioData.Load(store.PathFor(r.OriginalFile));double duration=Math.Min(30,raw.Duration);if(duration<3||Experience.Stems.Count(x=>x.ItemId==item.Id)>=12||Experience.Stems.Where(x=>x.ItemId==item.Id).Sum(x=>x.Duration)+duration>180)throw new InvalidOperationException("Keep the relay within 12 verses and three minutes.");
        var stem=new CommunityStem{ItemId=item.Id,ProfileId=permit.OwnerId,PermissionId=permit.Id,SourceUploadId=r.Id,Title=r.Title,Duration=duration,Created=Now};stem.File="territories/stems/"+stem.Id+".wav";Directory.CreateDirectory(store.PathFor("territories/stems"));stagedFiles?.Add(stem.File);File.Copy(store.PathFor(r.OriginalFile),store.PathFor(stem.File));using(var f=File.OpenRead(store.PathFor(stem.File)))stem.Sha256=Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();Experience.Stems.Add(stem);if(!item.Participants.Contains(permit.OwnerId)&&item.OwnerId!=permit.OwnerId){if(item.Participants.Count>=30)throw new InvalidOperationException("This project has reached its participant limit.");item.Participants.Add(permit.OwnerId);}item.Revision++;item.Updated=Now;AfterCommit(()=>InvalidateRelay(item.Id));return RelayStems(s,JsonSerializer.SerializeToElement(new{id=item.Id}));
    }
    object WithdrawContribution(Session s,JsonElement a)
    {
        var item=Experience.Items.Find(i=>i.Id==S(a,"id"))??throw new InvalidDataException("Project unavailable.");if(!Experience.Stems.Any(x=>x.ItemId==item.Id&&x.ProfileId==s.ProfileId))throw new UnauthorizedAccessException("Only your own contribution can be withdrawn.");
        Experience.Agreements.RemoveAll(x=>x.ItemId==item.Id&&x.ProfileId==s.ProfileId&&x.Revision==item.Revision);Experience.Agreements.Add(new(){ItemId=item.Id,ProfileId=s.ProfileId,Revision=item.Revision,Credit=Profile(s).DisplayName,Scope="withdrawn",At=Now});AfterCommit(()=>InvalidateRelay(item.Id));return new{withdrawn=true};
    }
    object RevokeRemix(Session s,JsonElement a)
    {
        var p=Experience.RemixPermissions.Find(p=>p.Id==S(a,"id")&&p.OwnerId==s.ProfileId)??throw new UnauthorizedAccessException("Only the source artist can revoke permission.");p.Revoked??=Now;AfterCommit(()=>InvalidateRelay(p.ItemId));return new{revoked=true,terms=p.Terms};
    }
}
