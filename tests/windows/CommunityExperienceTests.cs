using System.Text.Json;
namespace MusicLab;

public static class CommunityExperienceTests
{
    public static void Run(string root, Action<bool,string> check)
    {
        var catalog = new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson"));
        var store = new LibraryStore(Path.Combine(root,"community-experience"));
        DateTime now = new(2026,9,6,12,0,0,DateTimeKind.Utc);
        var alice = new AppProfile { Username="experience_alice",DisplayName="Alice",HomeCountry="NZ",HomeCity="Christchurch",HomeTerritoryId=catalog.Areas[0].Id,HomeClaimed=now,ExploreOnboarded=true };
        var bob = new AppProfile { Username="experience_bob",DisplayName="Bob" };var cat = new AppProfile { Username="experience_cat",DisplayName="Cat" };
        store.Data.Profiles.AddRange([alice,bob,cat]);
        var track = new TerritoryRecording { ProfileId=alice.Id,TerritoryId=alice.HomeTerritoryId,Title="First sound",OriginalFile="territories/test.wav",MixFile="territories/test.wav",Duration=20,Created=now };
        store.Data.Territories.Recordings.Add(track);store.Save();
        using var service = new TerritoryService(store,catalog,()=>now);
        string a=service.DesktopSession(alice.Id),b=service.DesktopSession(bob.Id),c=service.DesktopSession(cat.Id);
        JsonElement Call(string action,object? args=null,string token="")=>JsonSerializer.SerializeToElement(service.Dispatch(JsonSerializer.SerializeToElement(new {action,args=args??new{},token})));
        bool Reject(Action work){try{work();return false;}catch(Exception ex)when(ex is InvalidOperationException or InvalidDataException or UnauthorizedAccessException or IOException){return true;}}
        check(Call("rules").GetProperty("rules").GetArrayLength()>=8&&Call("discovery").GetProperty("tracks").GetArrayLength()==1,"Guests can read explicit rules and discover actual local tracks");
        check(Reject(()=>Call("preferences",new{mapView="list"})),"Saved community preferences require an account");
        Call("followSuburb",new{territoryId=alice.HomeTerritoryId,follow=true},b);Call("followSuburb",new{territoryId=alice.HomeTerritoryId,follow=true},b);
        check(store.Data.Territories.Experience.Preferences.Single().Suburbs.Count==1&&store.Data.Profiles.Single(x=>x.Id==bob.Id).HomeTerritoryId=="","Saved-suburb retries do not duplicate or change permanent home");
        Call("followArtist",new{profileId=alice.Id,follow=true},b);
        check(Reject(()=>Call("followArtist",new{profileId=bob.Id,follow=true},b))&&Reject(()=>Call("preferences",new{theme="arbitrary"},b)),"Follow and theme inputs are constrained by authoritative account rules");
        Call("listenReceipt",new{recordingId=track.Id,seconds=15},b);
        check(store.Data.Territories.Experience.Listens.Count==0,"Listening history is opt-in and records nothing while disabled");
        Call("preferences",new{listeningHistory=true,crownAlerts=true,challengerDigest=true,quietStart=0,quietEnd=0,mapView="list"},b);
        Call("listenReceipt",new{recordingId=track.Id,seconds=12},b);Call("listenReceipt",new{recordingId=track.Id,seconds=18},b);
        check(store.Data.Territories.Experience.Listens.Count==1&&Call("recap",token:b).GetProperty("tracksHeard").GetInt32()==1,"Listening receipts deduplicate a daily track and produce a private recap");
        check(Call("deliverNotices",token:b).GetProperty("items").GetArrayLength()==2,"Opted-in inbox contains committed crown events and a scheduled challenger digest");
        Call("inboxRead",token:b);check(Call("inbox",token:b).GetProperty("items").EnumerateArray().All(i=>!i.GetProperty("unread").GetBoolean()),"Read markers clear inbox unread state without deleting events");
        Call("preferences",new{listeningHistory=false},b);check(store.Data.Territories.Experience.Listens.Count==0&&Call("recap",token:b).GetProperty("last").ValueKind==JsonValueKind.Null,"Turning history off deletes its records and resume point");
        Call("recordingDetails",new{recordingId=track.Id,genre="Hip-hop",credits="Alice · performer",@explicit=true,allowShare=true},a);
        Call("preferences",new{explicitContent=false},b);
        check(Call("discovery",token:b).GetProperty("tracks").GetArrayLength()==0&&Call("rankings",new{territoryId=alice.HomeTerritoryId},b).GetProperty("claimed").GetBoolean(),"Explicit-content filtering hides playback without erasing the official crown");
        check(Reject(()=>Call("recordingDetails",new{recordingId=track.Id,genre="Pop"},b)),"Another account cannot overwrite recording credits or sharing permissions");
        Call("preferences",new{explicitContent=true},b);
        var saved=Call("workspaceSave",new{kind="practice",title="Private notes",text="Only Alice",visibility="private"},a);string item=saved.GetProperty("Id").GetString()!;
        check(Call("workspace",token:b).GetProperty("items").GetArrayLength()==0&&Reject(()=>Call("workspaceSave",new{id=item,revision=1,title="Hijack",kind="practice"},b)),"Private workspace content and edits stay with their owner");
        saved=Call("workspaceSave",new{id=item,revision=1,kind="relay",title="Shared plan",text="Verse order",visibility="private",participants=new[]{bob.Id}},a);
        check(Call("workspace",token:b).GetProperty("items").GetArrayLength()==1&&Call("workspace",token:c).GetProperty("items").GetArrayLength()==0,"Explicit contributors see only the invited workspace");
        check(Reject(()=>Call("workspaceSave",new{id=item,revision=1,title="Stale overwrite",kind="relay"},a)),"Stale workspace revisions cannot overwrite newer edits");
        Call("workspaceAgree",new{id=item,revision=2,scope="publication",credit="Alice"},a);
        saved=Call("workspaceAgree",new{id=item,revision=2,scope="publication",credit="Bob"},b);
        check(saved.GetProperty("sharingReady").GetBoolean(),"Publication readiness requires every current contributor's explicit agreement");
        saved=Call("workspaceSave",new{id=item,revision=2,kind="relay",title="Shared plan",text="Changed verse order",participants=new[]{bob.Id}},a);
        check(!saved.GetProperty("sharingReady").GetBoolean()&&Reject(()=>Call("workspaceAgree",new{id=item,revision=2,scope="publication"},b)),"A changed collaboration version invalidates earlier approval");
        using(var locked=new FileStream(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.Read))check(Reject(()=>Call("workspaceSave",new{kind="practice",title="Must roll back"},a)),"A failed workspace commit reports failure");
        check(!store.Data.Territories.Experience.Items.Any(i=>i.Title=="Must roll back"),"Failed saves roll back workspace content and its audit together");
        Call("report",new{recordingId=track.Id,reason="Please review this entry"},b);string report=store.Data.Territories.Reports.Single().Id;
        Call("moderate",new{id=report,remove=false,response="Reviewed and retained."},a);
        Call("appeal",new{reportId=report,reason="Please reconsider this decision"},b);Call("appeal",new{reportId=report,reason="Retry"},b);
        check(store.Data.Territories.Experience.Appeals.Count==1&&Call("myReports",token:b).GetProperty("reports")[0].GetProperty("response").GetString()=="Reviewed and retained.","Report outcomes are visible to affected users and appeal retries do not duplicate");
        check(Reject(()=>Call("appeal",new{reportId=report,reason="Not involved"},c)),"Unrelated users cannot appeal another person's moderation decision");
        string appeal=store.Data.Territories.Experience.Appeals.Single().Id;Call("resolveAppeal",new{id=appeal,response="The original review stands.",restore=false},a);
        check(store.Data.Territories.Experience.Appeals.Single().Outcome=="upheld"&&store.Data.Territories.Experience.Audit.Any(x=>x.Action=="resolve-appeal"),"Appeal resolution persists its reason and audit event");
        check(Reject(()=>Call("grantFounder",new{profileId=bob.Id,reason="Missing eligibility"},a)),"Founder grants require reviewed eligibility and local-scope acknowledgement");
        var grant=Call("grantFounder",new{profileId=bob.Id,reviewedPerson=true,sessionAndFeedback=true,localTerms=true,reason="Pilot participant; honest feedback received"},a);
        Call("grantFounder",new{profileId=bob.Id},a);
        check(grant.GetProperty("seat").GetInt32()==1&&store.Data.Territories.Experience.Grants.Count==1&&!Call("benefits",token:b).GetProperty("paymentsEnabled").GetBoolean(),"Founder retries reserve one local seat and never activate billing");
        string export=Call("exportProfile",token:a).GetRawText();check(!export.Contains("PasswordHash")&&!export.Contains("GoogleSubject")&&!export.Contains("PublicKey")&&export.Contains("Private notes")==false,"Portable profile export excludes credentials, device keys and other users' secrets");
        string extra=service.DesktopSession(bob.Id);string sessionId=Call("mySessions",token:b).GetProperty("sessions").EnumerateArray().First(x=>!x.GetProperty("current").GetBoolean()).GetProperty("id").GetString()!;
        Call("revokeSession",new{id=sessionId},b);check(Reject(()=>Call("me",token:extra))&&Call("me",token:b).GetProperty("id").GetString()==bob.Id,"Revoking another session preserves the current account session");
        Call("workspaceRemove",new{id=item},a);check(Call("workspace",token:b).GetProperty("items").GetArrayLength()==0,"Archiving a workspace revokes contributor access to that item");
        LibraryValidation.Check(store.Data);var restart=new LibraryStore(store.Root);
        check(restart.Data.Version==13&&restart.Data.Territories.Experience.Grants.Count==1&&restart.Data.Territories.Experience.Preferences.Single(p=>p.ProfileId==bob.Id).MapView=="list","Schema 13 preserves preferences and local entitlements across restart");
        store.Data.Writings.Add(new(){Title="Alice private",Text="Private words",OwnerProfileId=alice.Id});
        store.Data.Writings.Add(new(){Title="Cat private",Text="Keep these words",OwnerProfileId=cat.Id});store.Data.ActiveProfileId=alice.Id;store.Save();
        check(Reject(()=>Call("deleteProfile",new{confirm="DELETE wrong",understandBackups=true},a)),"Local account deletion requires the exact account confirmation");
        using(var locked=new FileStream(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.Read))check(Reject(()=>Call("deleteProfile",new{confirm="DELETE experience_alice",understandBackups=true},a)),"Failed account deletion cannot partially commit");
        check(!store.Data.Profiles.Single(p=>p.Id==alice.Id).Deleted&&store.Data.Writings.Any(w=>w.OwnerProfileId==alice.Id)&&store.Data.ActiveProfileId==alice.Id&&store.Data.Territories.Recordings.Any(r=>r.Id==track.Id),"Deletion rollback preserves identity, active account, private writings and recordings together");
        Call("deleteProfile",new{confirm="DELETE experience_alice",understandBackups=true},a);
        check(Reject(()=>Call("me",token:a))&&service.DesktopSession(alice.Id)==""&&store.Data.ActiveProfileId==null,"Deleted accounts lose all sessions and cannot regain a native host session");
        check(!store.Data.Writings.Any(w=>w.OwnerProfileId==alice.Id)&&store.Data.Writings.Any(w=>w.OwnerProfileId==cat.Id)&&!store.Data.Territories.Recordings.Any(r=>r.ProfileId==alice.Id),"Local deletion removes owned content while preserving another account's private writing");
        string current=File.ReadAllText(store.PathFor("library.json")),rolling=File.ReadAllText(store.PathFor("library.json.bak"));
        check(!current.Contains("experience_alice")&&!rolling.Contains("experience_alice")&&store.Data.Profiles.Single(p=>p.Id==alice.Id).GoogleSubject=="","Committed deletion redacts current and rolling-backup identity without a Google credential remnant");
        Call("deleteProfile",new{confirm="DELETE experience_bob",understandBackups=true},b);
        var nextGrant=Call("grantFounder",new{profileId=cat.Id,reviewedPerson=true,sessionAndFeedback=true,localTerms=true,reason="Another verified pilot participant"},c);
        check(nextGrant.GetProperty("seat").GetInt32()==2,"Deleting a founder does not recycle their already allocated seat");
        LibraryValidation.Check(store.Data);
    }
}
