using System.Text.Json;
namespace MusicLab;
public static class CommunityCreationTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var store=new LibraryStore(Path.Combine(root,"creation"));var p=new AppProfile{Username="creation_owner",DisplayName="Creator"};var other=new AppProfile{Username="creation_other",DisplayName="Other"};store.Data.Profiles.AddRange([p,other]);store.Save();
        var catalog=new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson"));using var svc=new TerritoryService(store,catalog);string token=svc.DesktopSession(p.Id),outsider=svc.DesktopSession(other.Id);
        JsonElement Call(string name,object? args=null,string? auth=null)=>JsonSerializer.SerializeToElement(svc.Dispatch(JsonSerializer.SerializeToElement(new{action=name,args=args??new{},token=auth??token})));
        bool Reject(Action a){try{a();return false;}catch(Exception e)when(e is InvalidOperationException or InvalidDataException or UnauthorizedAccessException){return true;}}
        string area=catalog.Areas.First().Id,operation=Guid.NewGuid().ToString("N");var request=new{operationId=operation,territoryId=area,beatId="southside",voice="dry",title="Private first try",practice=true};
        var first=Call("beginRecording",request);var again=Call("beginRecording",request);
        check(first.GetProperty("uploadId").GetString()==operation&&again.GetProperty("uploadId").GetString()==operation&&store.Data.Territories.Uploads.Count==1,"Retrying a recording operation returns the same persisted permit");
        check(Reject(()=>Call("beginRecording",request,outsider))&&Reject(()=>Call("beginRecording",new{operationId=operation,territoryId=area,beatId="southside",title="Different",practice=true})),"Recording receipts reject another account and conflicting details");
        var restored=new LibraryStore(store.Root);using var restarted=new TerritoryService(restored,catalog);var receipt=restarted.Dispatch(JsonSerializer.SerializeToElement(new{action="beginRecording",args=request,token=restarted.DesktopSession(p.Id)}));
        check(JsonSerializer.SerializeToElement(receipt).GetProperty("uploadId").GetString()==operation,"Recording allocation survives host restart without duplicating a permit");
        check(Call("practice").GetProperty("drafts").GetArrayLength()==1&&Call("practice",auth:outsider).GetProperty("drafts").GetArrayLength()==0&&Call("discovery").GetProperty("tracks").GetArrayLength()==0,"Private practice needs no home/location and stays out of public discovery and other profiles");
        Call("editDraft",new{uploadId=operation,beatGain=.2,vocalGain=1.5});Call("undoDraftEdit",new{uploadId=operation});
        check(store.Data.Territories.Uploads.Single().BeatGain==.7&&store.Data.Territories.Uploads.Single().VocalGain==1,"Undo restores both preview levels without touching the original");
        check(Reject(()=>Call("editDraft",new{uploadId=operation,trimStart=29,trimEnd=30}))&&Reject(()=>Call("editDraft",new{uploadId=operation,beatGain=8})),"Draft edits reject unusable trim ranges and unbounded gain");
        var pcm=new byte[]{0,128,255,127,0,0,0};var level=AudioInputLevel.Measure(pcm,pcm.Length);
        check(level.Peak==1&&level.Rms>.81&&level.Rms<.82&&AudioInputLevel.Measure([],0).Rms==0,"Microphone metering handles signed full-scale samples, silence and a trailing partial sample");
        string mic=store.PathFor("test-verse.wav");TerritoryAudio.Write(mic,new(Enumerable.Range(0,76800).Select(i=>(float)(.1*Math.Sin(i*2*Math.PI*220/24000))).ToArray(),24000,1));var bytes=File.ReadAllBytes(mic);string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        Call("sealCapture",new{uploadId=operation,bytes=bytes.Length,sha256=hash,offset=0});Call("uploadChunk",new{uploadId=operation,offset=0,data=Convert.ToBase64String(bytes)});
        check(Reject(()=>Call("publishRecording",new{uploadId=operation}))&&store.Data.Territories.Recordings.Count==0&&store.Data.Territories.Crowns.Count==0,"A prepared private take cannot become a public recording or zero-vote champion");
        string project=Call("workspaceSave",new{kind="relay",title="Private relay",participants=new[]{other.Id}}).GetProperty("Id").GetString()!;
        var attached=Call("attachStem",new{id=project,revision=1,uploadId=operation});
        Call("attachStem",new{id=project,revision=1,uploadId=operation});
        check(attached.GetProperty("canPreview").GetBoolean()&&store.Data.Territories.Experience.Stems.Count==1,"Attaching an intact private take creates an immutable credited verse with explicit rehearsal consent");
        svc.SetMedia((id,path)=>"api/review/"+id,_=>{},(id,path)=>"api/review/"+id);
        var mix=Call("relayPreview",new{id=project});string mediaId=mix.GetProperty("url").GetString()!.Split('/').Last();
        check(mix.GetProperty("duration").GetDouble()>3&&Call("authorizePreview",new{id=mediaId},outsider).GetBoolean(),"An invited contributor can play the consented private relay through an authorised media route");
        Call("workspaceAgree",new{id=project,revision=2,scope="withdrawn",credit="Creator"});
        check(!Call("authorizePreview",new{id=mediaId},outsider).GetBoolean()&&Reject(()=>Call("relayPreview",new{id=project},outsider)),"Withdrawing contributor permission revokes the existing relay media and future previews");
        check(File.ReadAllBytes(mic).SequenceEqual(bytes),"Practice editing and relay rendering preserve original microphone bytes");
        string guestProject=Call("workspaceSave",new{kind="rehearsal",title="Guest-only room"}).GetProperty("Id").GetString()!;
        var pass=Call("createGuestPass",new{id=guestProject,username=other.Username});string code=pass.GetProperty("code").GetString()!,passId=pass.GetProperty("id").GetString()!;
        check(Reject(()=>Call("acceptGuestPass",new{code,accept=true}))&&!Call("workspace",auth:outsider).GetRawText().Contains("Guest-only room"),"A pending guest code grants no access and cannot be accepted by the wrong profile");
        Call("acceptGuestPass",new{code,accept=true},outsider);
        check(Call("workspace",auth:outsider).GetRawText().Contains("Guest-only room")&&Reject(()=>Call("workspaceAgree",new{id=guestProject,revision=2,scope="publication",credit="Guest"},outsider)),"An accepted guest can read the scoped project but cannot grant contributor or publication permission");
        Call("revokeGuestPass",new{passId},outsider);check(!Call("workspace",auth:outsider).GetRawText().Contains("Guest-only room"),"A guest can leave immediately and loses project access");
        var archive=Call("profileArchive");string archiveId=archive.GetProperty("archiveId").GetString()!,archivePath=svc.ExportPath(token,archiveId);
        using(var zip=System.IO.Compression.ZipFile.OpenRead(archivePath))
        {
            var entry=zip.GetEntry("drafts/"+operation+"-original.wav")!;using var source=entry.Open();using var copy=new MemoryStream();source.CopyTo(copy);
            check(copy.ToArray().SequenceEqual(bytes)&&zip.GetEntry("profile.json")!=null,"Portable profile ZIP includes the exact owned original and readable profile metadata");
        }
        check(!Call("authorizePreview",new{id=archiveId},outsider).GetBoolean()&&Reject(()=>svc.ExportPath(outsider,archiveId)),"Another profile cannot download or natively export a private profile archive");
        var ledger=new CommerceReadiness.Ledger();DateTime now=DateTime.UtcNow;var paid=new CommerceReadiness.Event("receipt-1","sandbox","purchase-1",p.Id,"pro",1,"active",now.AddDays(30));ledger.ReconcileVerified(paid);ledger.ReconcileVerified(paid);
        check(ledger.Events.Count==1&&ledger.Has(p.Id,"pro",now)&&!CommerceReadiness.CheckoutEnabled,"Offline entitlement retries deduplicate without enabling a payment provider");
        ledger.ReconcileVerified(paid with{Id="receipt-2",Revision=2,State="cancelled"});check(ledger.Has(p.Id,"pro",now)&&!ledger.Has(p.Id,"pro",now.AddDays(31)),"Cancellation preserves already-paid time and ends at the verified expiry");
        ledger.ReconcileVerified(paid with{Id="receipt-3",Revision=3,State="refunded"});ledger.ReconcileVerified(paid with{Id="late-old-receipt"});
        check(!ledger.Has(p.Id,"pro",now)&&Reject(()=>ledger.ReconcileVerified(paid with{Id="different-owner",ProfileId=other.Id}))&&Reject(CommerceReadiness.AssertCheckoutAvailable),"Refunds survive out-of-order receipts, ownership cannot move and disabled checkout rejects activation");
        var invitation=new{profileId=other.Id,title="Friendly Friday",starts=DateTime.UtcNow.AddDays(1).ToString("O")};
        check(Reject(()=>Call("createRematch",invitation)),"Rematch invitations require recipient opt-in");
        Call("preferences",new{rematchInvites=true},outsider);Call("createRematch",invitation);
        string rematch=Call("rematches",auth:outsider).GetProperty("items")[0].GetProperty("Id").GetString()!;
        check(Reject(()=>Call("replyRematch",new{id=rematch,decision="accept"})),"A sender cannot accept their own rematch invitation for the other artist");
        Call("replyRematch",new{id=rematch,decision="accept"},outsider);Call("replyRematch",new{id=rematch,decision="accept"},outsider);
        check(store.Data.Territories.Experience.Items.Count(i=>i.Title=="Friendly Friday")==1&&store.Data.Territories.Recordings.Count==0,"Accepted rematches create exactly one private rehearsal and no official entry");
        Call("replyRematch",new{id=rematch,decision="cancel"},outsider);
        check(store.Data.Territories.Experience.Items.Single(i=>i.Title=="Friendly Friday").Status=="cancelled","Either rematch participant can cancel the rehearsal without changing a crown");
        LibraryValidation.Check(store.Data);
    }
}
