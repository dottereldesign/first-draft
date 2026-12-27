using System.Security.Cryptography;
using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    public sealed record RelayJob(JsonElement Request,string ItemId,int Revision,CommunityStem[] Stems,string Fingerprint);
    readonly Dictionary<string,(string Item,int Revision)> relayMedia=[];
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> relayCache=new();
    CommunityWorkspaceItem RelayItem(Session s,string id)
    {
        var i=Experience.Items.FirstOrDefault(i=>i.Id==id&&i.Status!="removed"&&i.Kind is "relay" or "rehearsal")??throw new InvalidDataException("This audio workspace is unavailable.");
        if(!CanReadItem(s,i)||i.Visibility=="community")throw new UnauthorizedAccessException("This rehearsal is only for its invited project or crew members.");return i;
    }
    bool RelayConsent(Session s,CommunityWorkspaceItem i)=>Experience.Stems.Where(x=>x.ItemId==i.Id).All(stem=>!Blocked(s.ProfileId,stem.ProfileId)&&SourcePermission(stem)&&Experience.Agreements.Any(a=>a.ItemId==i.Id&&a.Revision==i.Revision&&a.ProfileId==stem.ProfileId&&a.Scope is "practice" or "publication"));
    void InvalidateRelay(string item){revoke("showcase-"+item);foreach(var id in relayMedia.Where(x=>x.Value.Item==item).Select(x=>x.Key).ToArray()){relayMedia.Remove(id);revoke(id);}}
    object RelayStems(Session s,JsonElement a)
    {
        var item=RelayItem(s,S(a,"id"));return new{item=ItemPublic(item,s),canPreview=RelayConsent(s,item),nonRanked=true,stems=Experience.Stems.Where(x=>x.ItemId==item.Id).OrderBy(x=>x.Created).Select(x=>new{x.Id,x.ProfileId,x.Title,x.Duration,x.Created,artist=Artist(store.Data.Profiles.Single(p=>p.Id==x.ProfileId)),owned=x.ProfileId==s.ProfileId})};
    }
    object AttachStem(Session s,JsonElement a)
    {
        var item=RelayItem(s,S(a,"id"));if(!CanContribute(s,item))throw new UnauthorizedAccessException("Ask the owner to invite you as a contributor first.");
        var u=Upload(s,a);if(u.Captured==null||u.EntryRoute!="practice")throw new InvalidOperationException("Choose a captured private practice take.");
        if(Experience.Stems.Any(x=>x.ItemId==item.Id&&x.SourceUploadId==u.Id))return RelayStems(s,a);
        if((int)N(a,"revision")!=item.Revision)throw new InvalidOperationException("Reopen this project before attaching a verse.");
        string source=Partial(u);if(!File.Exists(source)||new FileInfo(source).Length!=u.Bytes)throw new InvalidOperationException("Finish uploading this private take first.");
        using(var stream=File.OpenRead(source))if(!Convert.ToHexString(SHA256.HashData(stream)).Equals(u.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("This take failed its integrity check.");
        var raw=AudioData.Load(source);double duration=Math.Min(30,raw.Duration);if(duration<3||Experience.Stems.Count(x=>x.ItemId==item.Id)>=12||Experience.Stems.Where(x=>x.ItemId==item.Id).Sum(x=>x.Duration)+duration>180)throw new InvalidDataException("Keep the relay within 12 verses and three minutes.");
        var stem=new CommunityStem{ItemId=item.Id,ProfileId=s.ProfileId,SourceUploadId=u.Id,Title=u.Title,Duration=duration,Sha256=u.Sha256,Created=Now};stem.File="territories/stems/"+stem.Id+".wav";Directory.CreateDirectory(store.PathFor("territories/stems"));stagedFiles?.Add(stem.File);File.Copy(source,store.PathFor(stem.File),false);Experience.Stems.Add(stem);item.Revision++;item.Updated=Now;
        Experience.Agreements.Add(new(){ItemId=item.Id,ProfileId=s.ProfileId,Revision=item.Revision,Credit=Profile(s).DisplayName,Scope="practice",At=Now});AfterCommit(()=>InvalidateRelay(item.Id));Audit(s,"attach-verse",item.Id);return RelayStems(s,a);
    }
    object RemoveStem(Session s,JsonElement a)
    {
        var item=RelayItem(s,S(a,"id"));var stem=Experience.Stems.FirstOrDefault(x=>x.Id==S(a,"stemId")&&x.ItemId==item.Id)??throw new InvalidDataException("That verse was already removed.");
        if(stem.ProfileId!=s.ProfileId&&item.OwnerId!=s.ProfileId)throw new UnauthorizedAccessException("Only the contributor or project owner can remove this verse.");
        Experience.Stems.Remove(stem);item.Revision++;item.Updated=Now;Experience.ErasureFiles.Add(stem.File);AfterCommit(()=>{InvalidateRelay(item.Id);PurgeErasedFiles();});return RelayStems(s,a);
    }
    public RelayJob PrepareRelay(JsonElement request)
    {
        var s=Authenticate(S(request,"token"));var item=RelayItem(s,S(request.GetProperty("args"),"id"));if(!RelayConsent(s,item))throw new UnauthorizedAccessException("Each verse contributor must agree to this project version before it can play.");
        var stems=Experience.Stems.Where(x=>x.ItemId==item.Id).OrderBy(x=>x.Created).ThenBy(x=>x.Id).Select(Json.Clone).ToArray();if(stems.Length==0)throw new InvalidOperationException("Attach a private practice verse first.");
        return new(request.Clone(),item.Id,item.Revision,stems,item.Id+"-"+item.Revision);
    }
    public async Task RenderRelay(RelayJob job)
    {
        var ct=renderCancellation.Token;if(!renderQueue.Wait(0))throw new InvalidOperationException("The host is busy. Your verses are saved; retry shortly.");
        try{await renderWorker.WaitAsync(ct);try{if(relayCache.ContainsKey(job.Fingerprint))return;string result=await Task.Run(()=>{
            const int rate=24000;var samples=new List<float>();foreach(var stem in job.Stems){ct.ThrowIfCancellationRequested();string source=store.PathFor(stem.File);using(var input=File.OpenRead(source))if(!Convert.ToHexString(SHA256.HashData(input)).Equals(stem.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("A saved verse failed its integrity check.");var audio=AudioData.Load(source);int count=(int)(stem.Duration*rate);for(int n=0;n<count;n++){double sample=0;for(int c=0;c<audio.Channels;c++)sample+=audio.At(n/(double)rate,c)/audio.Channels;double fade=Math.Min(1,Math.Min(n,count-1-n)/(rate*.01));samples.Add((float)(Math.Clamp(sample,-.95,.95)*Math.Max(0,fade)));}}
            string folder=Path.Combine(renderRoot,"relay");Directory.CreateDirectory(folder);string path=Path.Combine(folder,job.Fingerprint+".wav");TerritoryAudio.Write(path,new(samples.ToArray(),rate,1));return path;},ct);relayCache[job.Fingerprint]=result;}finally{renderWorker.Release();}}finally{renderQueue.Release();}
    }
    public object CompleteRelay(RelayJob job)
    {
        var current=PrepareRelay(job.Request);if(current.Fingerprint!=job.Fingerprint)throw new InvalidOperationException("The relay changed while rendering. Reopen its current version.");
        string id="private-relay-"+Random();relayMedia[id]=(job.ItemId,job.Revision);return new{url=publishPrivate(id,relayCache[job.Fingerprint]),privatePreview=true,nonRanked=true,duration=job.Stems.Sum(x=>x.Duration),credits=job.Stems.Select(x=>new{x.Title,artist=store.Data.Profiles.Single(p=>p.Id==x.ProfileId).DisplayName}),description="Sequential original verses; no beat or live-room timing is implied."};
    }
}
