using System.Text.Json;
namespace MusicLab;
public static class CommunityTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var catalog=new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson"));
        var store=new LibraryStore(Path.Combine(root,"community-world"));DateTime now=new(2026,9,6,0,0,0,DateTimeKind.Utc);
        var a=new AppProfile{Username="crew_alice",DisplayName="Alice"};var b=new AppProfile{Username="crew_bob",DisplayName="Bob"};var c=new AppProfile{Username="crew_cat",DisplayName="Cat"};
        store.Data.Profiles.AddRange([a,b,c]);
        string home=catalog.Areas.First().Id;
        var first=new TerritoryRecording{ProfileId=a.Id,TerritoryId=home,Title="Legacy zero",OriginalFile="territories/test.wav",MixFile="territories/test.wav",Duration=4,Created=now.AddDays(-1)};
        store.Data.Territories.Recordings.Add(first);store.Save();
        using var service=new TerritoryService(store,catalog,()=>now);
        string alice=service.DesktopSession(a.Id),bob=service.DesktopSession(b.Id),cat=service.DesktopSession(c.Id);
        JsonElement Call(string action,object? args=null,string token="")=>JsonSerializer.SerializeToElement(service.Dispatch(JsonSerializer.SerializeToElement(new{action,args=args??new{},token})));
        bool Reject(Action work){try{work();return false;}catch(Exception e)when(e is InvalidOperationException or UnauthorizedAccessException or InvalidDataException or IOException){return true;}}
        check(store.Data.Territories.Crowns.Single().RecordingId==first.Id&&store.Data.Territories.Crowns.Single().Since==now&&store.Data.Territories.Votes.Count==0,"Legacy zero-vote entries gain a crown at upgrade time without fabricated votes");
        string crew=Call("createCrew",new{name="Phillies"},alice).GetProperty("crew").GetProperty("crew").GetProperty("id").GetString()!;
        check(Call("me",token:alice).GetProperty("formattedName").GetString()=="Alice[Phillies]"&&a.Username=="crew_alice","Crew suffixes are separate from immutable login usernames");
        check(Reject(()=>Call("createCrew",new{name="phillies"},bob))&&Reject(()=>Call("createCrew",new{name="Other"},alice)),"Crew names are case-insensitively unique and accounts have one crew");
        check(Reject(()=>Call("inviteCrew",new{crewId=crew,username=c.Username},bob)),"Only crew leaders may invite members");
        Call("inviteCrew",new{crewId=crew,username=b.Username},alice);Call("inviteCrew",new{crewId=crew,username=b.Username},alice);
        var invite=Call("myCrew",token:bob).GetProperty("invitations")[0].GetProperty("id").GetString();
        check(store.Data.Territories.Invites.Count==1&&Reject(()=>Call("acceptCrewInvite",new{id=invite},cat)),"Invite retries do not duplicate and only the recipient can accept");
        Call("acceptCrewInvite",new{id=invite},bob);Call("acceptCrewInvite",new{id=invite},bob);
        check(store.Data.Territories.Memberships.Count(m=>m.Left==null)==2,"Repeated acceptance creates exactly one membership");
        var score=Call("leaderboard",new{tab="crew"}).GetProperty("rows")[0].GetProperty("data").GetProperty("crew");
        check(score.GetProperty("crowns").GetInt32()==1&&score.GetProperty("votes").GetInt32()==0,"Crews receive their current members' zero-vote crowns");
        Call("transferCrew",new{crewId=crew,profileId=b.Id},alice);Call("leaveCrew",new{crewId=crew},alice);
        check(Call("leaderboard",new{tab="crew"}).GetProperty("rows")[0].GetProperty("data").GetProperty("crew").GetProperty("crowns").GetInt32()==0&&store.Data.Territories.Crowns.Single().CrewName=="","Leaving updates crew scores without rewriting crown history");
        check(Reject(()=>Call("leaveCrew",new{crewId=crew},bob))&&Reject(()=>Call("removeCrewMember",new{crewId=crew,profileId=b.Id},alice)),"Leaders must transfer or disband, and former leaders lose management access");
        Call("inviteCrew",new{crewId=crew,username=c.Username},bob);string expired=Call("myCrew",token:cat).GetProperty("invitations")[0].GetProperty("id").GetString()!;
        now=now.AddDays(8);bob=service.DesktopSession(b.Id);cat=service.DesktopSession(c.Id);alice=service.DesktopSession(a.Id);
        check(Reject(()=>Call("acceptCrewInvite",new{id=expired},cat))&&Call("myCrew",token:cat).GetProperty("invitations").GetArrayLength()==0,"Seven-day invitations expire on the host");
        using(var locked=new FileStream(store.PathFor("library.json"),FileMode.Open,FileAccess.Read,FileShare.Read))check(Reject(()=>Call("createCrew",new{name="Rollback"},cat)),"Failed crew saves report failure");
        check(!store.Data.Territories.Crews.Any(x=>x.Name=="Rollback")&&!store.Data.Territories.Memberships.Any(x=>x.ProfileId==c.Id&&x.Left==null),"Failed crew saves roll back membership and identity together");
        Call("disbandCrew",new{crewId=crew,confirm=true},bob);
        check(Call("leaderboard",new{tab="crew"}).GetProperty("total").GetInt32()==0&&store.Data.Territories.Recordings.Count==1,"Disbanding removes the crew from rankings and preserves recordings");
        var suburbs=Call("leaderboard",new{tab="suburb"});check(suburbs.GetProperty("rows").GetArrayLength()==88&&suburbs.GetProperty("rows")[0].GetProperty("data").GetProperty("claimed").GetBoolean(),"Suburb leaderboard includes all 88 areas with zero-vote champion first");
        Call("block",new{profileId=a.Id},cat);
        check(Call("leaderboard",new{tab="city"},cat).GetProperty("total").GetInt32()==0&&Call("leaderboard",new{tab="suburb"},cat).GetProperty("rows")[0].GetProperty("data").GetProperty("hiddenChampion").GetBoolean(),"Hidden artists stay hidden while the suburb remains claimed");
        check(Reject(()=>Call("leaderboard",new{cityId="other",tab="city"})),"Unsupported cities do not silently show Christchurch scores");
        // A challenger ties at zero; removal still promotes the remaining zero-vote entry.
        var second=new TerritoryRecording{ProfileId=b.Id,TerritoryId=home,Title="Next voice",OriginalFile=first.OriginalFile,MixFile=first.MixFile,Duration=4,Created=now};
        store.Data.Territories.Recordings.Add(second);store.Save();Call("removeOwn",new{recordingId=first.Id},alice);
        check(store.Data.Territories.Crowns.Last().RecordingId==second.Id&&store.Data.Territories.Votes.Count==0,"Removing a champion promotes the remaining zero-vote recording");
        LibraryValidation.Check(store.Data);int history=store.Data.Territories.Crowns.Count;
        using var restart=new TerritoryService(new LibraryStore(store.Root),catalog,()=>now);
        check(new LibraryStore(store.Root).Data.Territories.Crowns.Count==history,"Crown reconciliation is idempotent across restarts");
        var scored=new LibraryStore(Path.Combine(root,"community-scores"));
        var artists=Enumerable.Range(0,4).Select(i=>new AppProfile{Username="artist"+i,DisplayName="Artist "+i}).ToArray();
        var voters=Enumerable.Range(0,3).Select(i=>new AppProfile{Username="voter"+i,DisplayName="Voter "+i}).ToArray();scored.Data.Profiles.AddRange(artists);scored.Data.Profiles.AddRange(voters);
        for(int i=0;i<4;i++){var team=new Crew{Name="Team "+i,Created=now};scored.Data.Territories.Crews.Add(team);scored.Data.Territories.Memberships.Add(new(){CrewId=team.Id,ProfileId=artists[i].Id,Leader=true,Joined=now});}
        for(int i=0;i<5;i++)
        {
            int owner=i<2?0:i-1;var r=new TerritoryRecording{ProfileId=artists[owner].Id,TerritoryId=catalog.Areas[i].Id,Title="Score "+i,OriginalFile=first.OriginalFile,MixFile=first.MixFile,Duration=4,Created=now};scored.Data.Territories.Recordings.Add(r);
            int votes=owner==0?0:owner==1?3:2;for(int j=0;j<votes;j++)scored.Data.Territories.Votes.Add(new(){ProfileId=voters[j].Id,TerritoryId=r.TerritoryId,RecordingId=r.Id,Updated=now});
        }
        using var scores=new TerritoryService(scored,catalog,()=>now);
        JsonElement Board(string tab)=>JsonSerializer.SerializeToElement(scores.Dispatch(JsonSerializer.SerializeToElement(new{action="leaderboard",args=new{tab}}))).GetProperty("rows");
        var crewRows=Board("crew");check(crewRows[0].GetProperty("data").GetProperty("crew").GetProperty("name").GetString()=="Team 0"&&crewRows[1].GetProperty("data").GetProperty("crew").GetProperty("name").GetString()=="Team 1","Crew ranking prioritizes two zero-vote crowns over one higher-vote crown, then breaks ties with votes");
        check(crewRows[2].GetProperty("rank").GetInt32()==3&&crewRows[3].GetProperty("rank").GetInt32()==3&&Board("city")[0].GetProperty("data").GetProperty("track").GetProperty("votes").GetInt32()==3,"Metric ties share rank and City ranks individual recordings by votes");
        LibraryValidation.Check(scored.Data);
    }
}
