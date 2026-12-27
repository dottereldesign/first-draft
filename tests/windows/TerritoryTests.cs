using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

public static class TerritoryTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var catalog=new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets","territories","christchurch.geojson"));
        check(catalog.Areas.Count==88&&catalog.Areas.Any(a=>a.Name=="Woolston")&&catalog.Areas.Any(a=>a.Name=="New Brighton"),"Explore uses the 88 real Christchurch suburb polygons");
        TerritoryCatalog.Area home=catalog.Areas.Single(a=>a.Name=="Woolston"),away=catalog.Areas.Single(a=>a.Name=="New Brighton");
        (double Lat,double Lon) Interior(TerritoryCatalog.Area area){for(int y=1;y<20;y++)for(int x=1;x<20;x++){double lat=area.South+(area.North-area.South)*y/20,lon=area.West+(area.East-area.West)*x/20;if(TerritoryCatalog.Contains(area,lat,lon)&&TerritoryCatalog.DistanceToBoundary(area,lat,lon)>80)return(lat,lon);}throw new Exception("No interior test point found.");}
        var point=Interior(home);check(catalog.Confirm(point.Lat,point.Lon,10).Id==home.Id,"Precise interior GPS fixes resolve against full boundary geometry");
        bool Reject(Action action){try{action();return false;}catch(Exception e)when(e is InvalidDataException or InvalidOperationException or UnauthorizedAccessException){return true;}}
        var boundary=home.Polygons[0][0][0];check(Reject(()=>catalog.Confirm(boundary[1],boundary[0],10))&&Reject(()=>catalog.Confirm(point.Lat,point.Lon,500))&&Reject(()=>catalog.Confirm(double.NaN,point.Lon,10)),"Uncertain boundary, approximate and invalid location readings are rejected");
        double[][] Ring(double x,double y,double size)=>[[x,y],[x+size,y],[x+size,y+size],[x,y+size],[x,y]];
        var island=new TerritoryCatalog.Area("test","test",[[Ring(0,0,10),Ring(4,4,2)]],0,0,10,10);check(TerritoryCatalog.Contains(island,2,2)&&!TerritoryCatalog.Contains(island,5,5),"Territory holes are excluded from physical presence");
        DateTime now=new(2026,9,5,12,0,0,DateTimeKind.Utc);var store=new LibraryStore(Path.Combine(root,"territory-world"));store.Data.Writings.Add(new(){Title="Private",Text="Unclaimed"});store.Save();var service=new TerritoryService(store,catalog,()=>now);
        JsonElement Call(string action,object? args=null,string token="")=>JsonSerializer.SerializeToElement(service.Dispatch(JsonSerializer.SerializeToElement(new{action,args=args??new{},token})));
        string Register(string name){byte[] salt=RandomNumberGenerator.GetBytes(16),hash=Rfc2898DeriveBytes.Pbkdf2("good-password",salt,210000,HashAlgorithmName.SHA256,32);return Call("register",new{username=name,name,salt=Convert.ToBase64String(salt),verifier=Convert.ToBase64String(hash)}).GetProperty("token").GetString()!;}
        string alice=Register("alice"),bob=Register("bob");AppProfile pa=store.Data.Profiles.Single(p=>p.Username=="alice"),pb=store.Data.Profiles.Single(p=>p.Username=="bob");
        check(store.Data.ActiveProfileId==null&&store.Data.Writings.Single().OwnerProfileId==null,"Explore signup never switches the host identity or claims private writings");
        check(Reject(()=>Call("onboard",new{country="NZ",city="Christchurch",homeTerritoryId=home.Id},alice)),"Permanent home choice requires explicit confirmation");
        Call("onboard",new{country="NZ",city="Christchurch",homeTerritoryId=home.Id,confirmPermanent=true},alice);Call("onboard",new{country="AU",city="Melbourne"},bob);
        check(store.Data.Profiles.Single(p=>p.Id==pa.Id).HomeTerritoryId==home.Id&&store.Data.Profiles.Single(p=>p.Id==pa.Id).HomeClaimed!=null&&store.Data.Profiles.Single(p=>p.Id==pb.Id).ExploreOnboarded&&store.Data.Profiles.Single(p=>p.Id==pb.Id).HomeTerritoryId=="","Home allegiance is separate from physical presence; unsupported cities retain browsing");
        check(Reject(()=>Call("onboard",new{country="NZ",city="Christchurch",homeTerritoryId=away.Id,confirmPermanent=true},alice)),"The service refuses to change a claimed home suburb");
        check(Reject(()=>Call("beginRecording",new{territoryId=away.Id,beatId="southside",title="Away"},alice)),"Home allegiance does not permit remote entries in another suburb");
        var begin=Call("beginRecording",new{territoryId=home.Id,beatId="southside",title="First voice",voice="hard_tune"},alice);string upload=begin.GetProperty("uploadId").GetString()!;
        var mic=new AudioData(Enumerable.Range(0,24000*4).Select(i=>(float)(.12*Math.Sin(2*Math.PI*130*i/24000d))).ToArray(),24000,1);string input=Path.Combine(root,"territory-mic.wav");TerritoryAudio.Write(input,mic);byte[] original=File.ReadAllBytes(input);string hash=Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant();
        Call("sealCapture",new{uploadId=upload,bytes=original.Length,sha256=hash},alice);check(Reject(()=>Call("uploadStatus",new{uploadId=upload},bob)),"Recordings and upload receipts are bound to their account");
        Call("uploadChunk",new{uploadId=upload,offset=0,data=Convert.ToBase64String(original)},alice);Call("uploadChunk",new{uploadId=upload,offset=0,data=Convert.ToBase64String(original)},alice);
        var changed=original.ToArray();changed[^1]^=1;check(Reject(()=>Call("uploadChunk",new{uploadId=upload,offset=0,data=Convert.ToBase64String(changed)},alice)),"Upload retries accept identical bytes and reject conflicting audio");
        Call("previewRecording",new{uploadId=upload},alice);check(Call("rankings",new{territoryId=home.Id}).GetProperty("recordings").GetArrayLength()==0,"A processed private preview does not enter public rankings");
        var recording=Call("publishRecording",new{uploadId=upload},alice);string first=recording.GetProperty("id").GetString()!;Call("publishRecording",new{uploadId=upload},alice);
        check(store.Data.Territories.Recordings.Count==1&&File.ReadAllBytes(store.PathFor(store.Data.Territories.Recordings[0].OriginalFile)).SequenceEqual(original),"Publishing is idempotent and preserves the original microphone WAV byte for byte");
        check(Call("rankings",new{territoryId=home.Id}).GetProperty("recordings").GetArrayLength()==1&&Call("rankings",new{territoryId=home.Id}).GetProperty("champion").GetProperty("id").GetString()==first,"Rankings are public from anywhere; the first zero-vote recording immediately receives a crown");
        check(Reject(()=>Call("vote",new{recordingId=first,territoryId=home.Id},alice)),"Home users cannot vote remotely");
        using var rsa=RSA.Create(2048);string device=Call("enrolDevice",new{publicKey=Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())},bob).GetProperty("deviceId").GetString()!;
        void Approve(string who){string profile=Call("me",token:who).GetProperty("id").GetString()!;Call("approveDevice",new{deviceId=device,profileId=profile,approve=true},service.DesktopSession(pa.Id));}
        Approve(bob);
        object Proof(string who,bool mock=false,double age=0){string nonce=Call("presenceChallenge",new{deviceId=device},who).GetProperty("nonce").GetString()!;string payload=JsonSerializer.Serialize(new{latitude=point.Lat,longitude=point.Lon,accuracy=10,ageMs=age,mock});return new{nonce,payload,signature=Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(nonce+"\n"+payload),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))};}
        check(Reject(()=>Call("presence",Proof(bob,true),bob))&&Reject(()=>Call("presence",Proof(bob,false,31000),bob)),"Signed mock and stale fixes are rejected by the host");
        var proof=Proof(bob);Call("presence",proof,bob);check(Reject(()=>Call("presence",proof,bob)),"A location challenge can only be used once");
        Call("vote",new{recordingId=first,territoryId=home.Id},bob);Call("vote",new{recordingId=first,territoryId=home.Id},bob);
        check(store.Data.Territories.Votes.Count==1&&store.Data.Territories.Crowns.Single().RecordingId==first,"A local vote crowns the first champion and repeated votes never multiply");
        var second=new TerritoryRecording{ProfileId=pa.Id,TerritoryId=home.Id,Title="Challenger",BeatId="southside",OriginalFile=store.Data.Territories.Recordings[0].OriginalFile,MixFile=store.Data.Territories.Recordings[0].MixFile,Duration=4,Created=now.AddSeconds(1)};store.Data.Territories.Recordings.Add(second);store.Save();
        string desktop=service.DesktopSession(pb.Id);check(Reject(()=>Call("vote",new{recordingId=second.Id,territoryId=home.Id},desktop)),"Another session on Windows cannot reuse the phone's presence");
        var request=Call("requestVote",new{recordingId=second.Id},desktop);Call("confirmVote",new{id=request.GetProperty("id").GetString()},bob);
        check(store.Data.Territories.Votes.Single().RecordingId==second.Id&&store.Data.Territories.Crowns.Count==2&&store.Data.Territories.Crowns[0].Until!=null,"Phone confirmation moves the active vote, transfers the crown and saves champion history");
        Call("enrolDevice",new{publicKey=Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())},alice);Approve(alice);Call("presence",Proof(alice),alice);check(Reject(()=>Call("vote",new{recordingId=first,territoryId=home.Id},alice)),"Artists cannot vote for their own recordings even while physically present");string charlie=Register("charlie");Call("enrolDevice",new{publicKey=Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())},charlie);Approve(charlie);Call("presence",Proof(charlie),charlie);Call("vote",new{recordingId=first,territoryId=home.Id},charlie);
        check(store.Data.Territories.Crowns.Last(c=>c.Until==null).RecordingId==second.Id,"Tied totals retain the incumbent champion");
        var visit=Call("beginRecording",new{territoryId=home.Id,beatId="southside",title="Visitor"},bob);string visitId=visit.GetProperty("uploadId").GetString()!;now=now.AddSeconds(91);
        check(Reject(()=>Call("vote",new{recordingId=first,territoryId=home.Id},bob))&&Reject(()=>Call("sealCapture",new{uploadId=visitId,bytes=original.Length,sha256=hash},bob)),"Expired presence closes both voting and visitor capture sealing");
        Call("report",new{recordingId=second.Id,reason="Test report"},alice);check(Reject(()=>Call("reports",token:alice)),"Phone accounts cannot access host moderation");
        string host=service.DesktopSession(pa.Id);Call("moderate",new{id=store.Data.Territories.Reports.Single().Id,remove=true},host);
        check(store.Data.Territories.Recordings.Single(r=>r.Id==second.Id).Removed&&store.Data.Territories.Votes.All(v=>v.RecordingId!=second.Id)&&store.Data.Territories.Crowns.Last(c=>c.Until==null).RecordingId==first,"Host removal retracts votes and recalculates the champion");
        Call("block",new{profileId=pa.Id},bob);check(Call("rankings",new{territoryId=home.Id},bob).GetProperty("recordings").GetArrayLength()==0,"Blocked artists are hidden without changing public vote totals");
        store.Save();var reopened=new LibraryStore(store.Root);check(reopened.Data.Profiles.Single(p=>p.Id==pa.Id).HomeTerritoryId==home.Id&&reopened.Data.Territories.Crowns.Count==3&&reopened.Data.Territories.Recordings.Count==2,"Home locks, recordings, votes and crown history survive a host restart");
        var restarted=new TerritoryService(reopened,catalog,()=>now);check(Reject(()=>restarted.Dispatch(JsonSerializer.SerializeToElement(new{action="me",token=alice}))),"Session credentials and precise presence do not survive host restarts");
        check(!File.ReadAllText(store.PathFor("library.json")).Contains("latitude",StringComparison.OrdinalIgnoreCase),"Precise GPS coordinates are never written to library metadata");
    }
}
