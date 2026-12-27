using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

// One authoritative local world. MainWindow serialises calls alongside library changes.
// Precise fixes and session credentials stay in memory, outside the saved library.
public sealed partial class TerritoryService
{
    readonly LibraryStore store;
    readonly TerritoryCatalog catalog;
    readonly Func<DateTime> clock;
    readonly Dictionary<string,Session> sessions=[];
    readonly Dictionary<string,Challenge> challenges=[];
    readonly Dictionary<string,Presence> presences=[];
    readonly Dictionary<string,PendingAction> pendingActions=[];
    readonly Dictionary<string,Queue<DateTime>> attempts=[];
    Func<string,string,string> publish=(id,path)=>path;
    Action<string> revoke=_=>{};
    Func<string,string,string> publishPrivate=(id,path)=>path;
    readonly Dictionary<string,string> previewIds=[];
    List<Action>? afterCommit;
    List<string>? stagedFiles;
    sealed record Session(string ProfileId,DateTime Expires,bool Moderator=false) { public string Id { get; }=Guid.NewGuid().ToString("N"); }
    sealed record Challenge(string ProfileId,string DeviceId,DateTime Expires,string Kind);
    sealed record Presence(string TerritoryId,string DeviceId,DateTime Expires,double Latitude,double Longitude,DateTime Seen);
    sealed record PendingAction(string Id,string ProfileId,string RecordingId,DateTime Expires,string Status="pending");
    TerritoryWorld World=>store.Data.Territories;
    DateTime Now=>clock();

    public TerritoryService(LibraryStore store,TerritoryCatalog catalog,Func<DateTime>? clock=null)
    {
        this.store=store;this.catalog=catalog;this.clock=clock??(()=>DateTime.UtcNow);
        store.Data.Territories??=new();
        if(World.BoundaryVersion!=TerritoryCatalog.Version)throw new InvalidDataException("This world's territory boundaries need a migration before opening.");
        TerritoryAudio.Prepare(store);if(World.CrownRulesVersion<1)store.CommitTerritories(()=>{foreach(var area in catalog.Areas)Recount(area.Id);World.CrownRulesVersion=1;return true;});else store.Save();
        if(Experience.ErasureFiles.Count>0)PurgeErasedFiles();
    }
    public void SetMedia(Func<string,string,string> publisher,Action<string> remover,Func<string,string,string>? privatePublisher=null){publish=publisher;revoke=remover;publishPrivate=privatePublisher??((id,path)=>path);}
    public string DesktopSession(string? profileId)
    {
        if(string.IsNullOrEmpty(profileId)||!store.Data.Profiles.Any(p=>p.Id==profileId&&!p.Deleted))return "";
        return Issue(profileId,true);
    }
    public object PromoteDesktopSession(string token){var s=Authenticate(token);sessions[token]=s with{Moderator=true};return new{ok=true};}
    string Issue(string profileId,bool moderator=false){string token=Random();sessions[token]=new(profileId,Now.AddHours(12),moderator);return token;}
    static string Random()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    Session Authenticate(string token)
    {
        if(!sessions.TryGetValue(token,out var s)||s.Expires<Now||!store.Data.Profiles.Any(p=>p.Id==s.ProfileId&&!p.Deleted))throw new UnauthorizedAccessException("Sign in to your profile again.");
        return s;
    }
    AppProfile Profile(Session s)=>store.Data.Profiles.Single(p=>p.Id==s.ProfileId);
    void Limit(string key,int count,TimeSpan window)
    {
        if(!attempts.TryGetValue(key,out var q))attempts[key]=q=new();
        while(q.TryPeek(out var at)&&at<Now-window)q.Dequeue();
        if(q.Count>=count)throw new InvalidOperationException("Too many attempts. Wait a little, then try again.");q.Enqueue(Now);
    }
    void Prune()
    {
        foreach(var pair in exportMedia.Where(p=>p.Value.Expires<Now||!store.Data.Profiles.Any(x=>x.Id==p.Value.ProfileId&&!x.Deleted)).ToArray()){revoke(pair.Key);try{File.Delete(pair.Value.Path);exportMedia.Remove(pair.Key);exportPromotionIds.Remove(pair.Key);}catch(IOException){}catch(UnauthorizedAccessException){}}
        foreach(var k in sessions.Where(p=>p.Value.Expires<Now).Select(p=>p.Key).ToArray())sessions.Remove(k);
        foreach(var k in challenges.Where(p=>p.Value.Expires<Now).Select(p=>p.Key).ToArray())challenges.Remove(k);
        foreach(var k in pendingActions.Where(p=>p.Value.Expires<Now.AddMinutes(-5)).Select(p=>p.Key).ToArray())pendingActions.Remove(k);
        foreach(var k in presences.Where(p=>p.Value.Seen<Now.AddHours(-2)).Select(p=>p.Key).ToArray())presences.Remove(k);
        foreach(var k in attempts.Where(p=>p.Value.Count==0||p.Value.Last()<Now.AddHours(-1)).Select(p=>p.Key).ToArray())attempts.Remove(k);
    }
    static string S(JsonElement a,string key,string fallback="")=>a.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??fallback:fallback;
    static double N(JsonElement a,string key,double fallback=0)=>a.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.Number?v.GetDouble():fallback;
    static bool B(JsonElement a,string key)=>a.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.True;
    static string Clean(string text,int max,string label)
    {
        string value=Regex.Replace(text.Trim(),"[\\p{Cc}\\p{Cf}]","");
        if(value.Length is 0||value.Length>max)throw new InvalidDataException($"Enter a {label} of 1–{max} characters.");return value;
    }
    object Artist(AppProfile p)=>new{id=p.Id,name=ArtistName(p),displayName=p.DisplayName,crew=CrewIdentity(p.Id),username=p.Username,homeTerritoryId=p.HomeTerritoryId,avatarUrl=Media("avatar-"+p.Id,p.AvatarFile)};
    string Media(string id,string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||!File.Exists(store.PathFor(relative)))return "";
        string path=store.PathFor(relative);
        // A result is serialized before Save. Never expose the staged recording
        // or avatar if that commit subsequently fails.
        if(afterCommit!=null){AfterCommit(()=>publish(id,path));return "api/review/"+id;}
        return publish(id,path);
    }
    object Me(Session s)
    {
        var p=Profile(s);var here=presences.GetValueOrDefault(s.Id);bool fresh=here!=null&&here.Expires>Now&&World.Devices.Any(d=>d.Id==here.DeviceId&&d.ProfileId==s.ProfileId&&d.Approved);
        return new{id=p.Id,username=p.Username,name=p.DisplayName,country=p.HomeCountry,city=p.HomeCity,homeTerritoryId=p.HomeTerritoryId,homeLocked=p.HomeClaimed!=null,onboarded=p.ExploreOnboarded,googleLinked=p.GoogleSubject.Length>0,avatarUrl=Media("avatar-"+p.Id,p.AvatarFile),moderator=s.Moderator,crew=CrewIdentity(p.Id),formattedName=ArtistName(p),crewInvites=World.Invites.Count(i=>i.RecipientId==p.Id&&PendingInvite(i)),blockedArtists=World.Blocks.Where(b=>b.ProfileId==p.Id).Select(b=>Artist(store.Data.Profiles.Single(x=>x.Id==b.BlockedProfileId))),currentTerritoryId=fresh?here!.TerritoryId:"",presenceExpires=fresh?here!.Expires:(DateTime?)null,pendingVotes=pendingActions.Values.Where(a=>a.ProfileId==p.Id&&a.Status=="pending"&&a.Expires>Now).Select(a=>new{id=a.Id,recording=RecordingPublic(World.Recordings.Single(r=>r.Id==a.RecordingId),p.Id)})};
    }
    object DispatchSimple(JsonElement request)
    {
        string action=S(request,"action");
        bool mutation=ExperienceMutations.Contains(action)||action is "register" or "onboard" or "profile" or "avatar" or "enrolDevice" or "approveDevice" or "vote" or "confirmVote" or "beginRecording" or "sealCapture" or "publishRecording" or "report" or "block" or "removeOwn" or "moderate" or "createCrew" or "inviteCrew" or "acceptCrewInvite" or "declineCrewInvite" or "cancelCrewInvite" or "leaveCrew" or "removeCrewMember" or "transferCrew" or "disbandCrew";
        if(!mutation)return DispatchCore(request);
        var effects=new List<Action>();afterCommit=effects;stagedFiles=[];var previousPending=pendingActions.ToArray();
        object result;
        try{result=store.CommitTerritories(()=>{var response=JsonSerializer.SerializeToElement(DispatchCore(request));CommunityProgressValidation.Check(store.Data);return response;},includeCreative:action=="deleteProfile");}
        catch{pendingActions.Clear();foreach(var pair in previousPending)pendingActions.Add(pair.Key,pair.Value);foreach(var file in stagedFiles)try{File.Delete(store.PathFor(file));}catch(IOException){}catch(UnauthorizedAccessException){}throw;}
        finally{afterCommit=null;stagedFiles=null;}
        // Commit success must not become a failure because an obsolete cache file
        // could not be removed. Authorization always checks committed metadata.
        foreach(var effect in effects)try{effect();}catch(Exception e){AppLog.Write("explore-cleanup",e.GetType().Name);}
        return result;
    }
    void AfterCommit(Action effect){if(afterCommit!=null)afterCommit.Add(effect);else effect();}
    object DispatchCore(JsonElement request)
    {
        Prune();string action=S(request,"action"),token=S(request,"token");var a=request.TryGetProperty("args",out var args)?args:JsonSerializer.SerializeToElement(new{});
        if(action=="offlineAvailability"){var ids=a.GetProperty("ids").EnumerateArray().Select(x=>x.GetString()).Take(12);return new{ids=World.Recordings.Where(r=>ids.Contains(r.Id)&&VisibleRecording(r,null)).Select(r=>r.Id)};}
        if(action=="listingRoute"){var listing=Experience.Listings.Find(l=>l.Id==S(a,"id")&&ListingLive(l));return new{available=listing!=null,territoryId=listing?.TerritoryId??"",title=listing?.Title??"This listing is no longer available"};}
        if(action=="playbackRecord"){Session? viewer=null;try{viewer=Authenticate(token);}catch(UnauthorizedAccessException){}var track=World.Recordings.Find(r=>r.Id==S(a,"id")&&VisibleRecording(r,viewer?.ProfileId));return new{track=track==null?null:RecordingPublic(track,viewer?.ProfileId)};}
        if(action=="showcases")return PublicShowcases(token);
        if(action=="authorizeShowcase")return Experience.Items.Any(i=>"showcase-"+i.Id==S(a,"id")&&i.PublishedRevision==i.Revision&&PublicationConsent(i));
        if(action=="bootstrap")return Bootstrap(token);
        if(action=="rules")return CommunityRules();
        if(action=="discovery")return Discovery(a,token);
        if(action=="leaderboard")return Leaderboard(a,token);
        if(action=="crewDetail"){string? viewer=null;try{viewer=Authenticate(token).ProfileId;}catch(UnauthorizedAccessException){}return CrewDetail(S(a,"crewId"),viewer);}
        if(action=="register")return Register(a);
        if(action=="loginChallenge")return LoginChallenge(a);
        if(action=="login")return Login(a);
        if(action=="rankings")return Rankings(S(a,"territoryId"),token);
        var session=Authenticate(token);var profile=Profile(session);
        if(ExperienceReads.Contains(action)||ExperienceMutations.Contains(action))return ExperienceCommand(action,session,a,token);
        if(action is "myCrew" or "createCrew" or "inviteCrew" or "acceptCrewInvite" or "declineCrewInvite" or "cancelCrewInvite" or "leaveCrew" or "removeCrewMember" or "transferCrew" or "disbandCrew")return CrewCommand(action,session,a);
        switch(action)
        {
            case "me":return Me(session);
            case "logout":sessions.Remove(token);return new{ok=true};
            case "onboard":return Onboard(session,a);
            case "profile":profile.DisplayName=Clean(S(a,"name"),60,"display name");profile.Updated=Now;return Me(session);
            case "avatar":return Avatar(session,a);
            case "enrolDevice":return EnrolDevice(session,a);
            case "devices":RequireModerator(session);return Devices();
            case "approveDevice":return ApproveDevice(session,a);
            case "authorizePreview":return AuthorizePreview(session,S(a,"id"));
            case "presenceChallenge":return PresenceChallenge(session,a);
            case "presence":return ConfirmPresence(session,a);
            case "vote":Vote(session,S(a,"recordingId"));return Rankings(S(a,"territoryId"),token);
            case "requestVote":return RequestVote(session,a);
            case "voteStatus":return VoteStatus(session,a);
            case "confirmVote":return ConfirmVote(session,a);
            case "beginRecording":return BeginRecording(session,a);
            case "sealCapture":return SealCapture(session,a);
            case "uploadStatus":return UploadStatus(session,a);
            case "uploadChunk":return UploadChunk(session,a);
            case "publishRecording":return PublishRecording(session,a);
            case "previewRecording":return PreviewRecording(session,a);
            case "report":return Report(session,a);
            case "block":return Block(session,a);
            case "removeOwn":return RemoveOwn(session,a);
            case "reports":RequireModerator(session);return Reports();
            case "moderate":return Moderate(session,a);
            default:throw new InvalidDataException("That Explore action is not available.");
        }
    }
    object Bootstrap(string token)
    {
        Session? session=null;try{session=Authenticate(token);}catch(UnauthorizedAccessException){}
        var countries=CultureInfo.GetCultures(CultureTypes.SpecificCultures).Select(c=>{try{return new RegionInfo(c.Name);}catch{return null;}}).Where(r=>r!=null&&Regex.IsMatch(r.TwoLetterISORegionName,"^[A-Z]{2}$")).DistinctBy(r=>r!.TwoLetterISORegionName).OrderBy(r=>r!.EnglishName).Select(r=>new{code=r!.TwoLetterISORegionName,name=r.EnglishName});
        return new{protocol=1,worldId=World.Id,cityId=World.CityId,cityName=World.CityName,countryName=World.CountryName,boundaryVersion=World.BoundaryVersion,localOnly=true,presenceTrust="host-approved-pilot",me=session==null?null:Me(session),countries,suburbs=catalog.Areas.Select(area=>new{id=area.Id,name=area.Name,entries=World.Recordings.Count(r=>r.TerritoryId==area.Id&&!r.Removed),claimed=Champion(area.Id)!=null,champion=ChampionPublic(area.Id,session?.ProfileId)}),beats=TerritoryAudio.Beats.Select(b=>new{id=b.Id,name=b.Name,bpm=b.Bpm,key=b.Key,scale=b.Scale,duration=TerritoryAudio.MaximumSeconds,url=Media("territory-beat-"+b.Id,b.File)})};
    }
    object Register(JsonElement a)
    {
        Limit("register",12,TimeSpan.FromMinutes(10));string username=S(a,"username").Trim().ToLowerInvariant();
        if(!Regex.IsMatch(username,"^[a-z0-9][a-z0-9._-]{2,31}$"))throw new InvalidDataException("Use 3–32 letters, numbers, dots, dashes or underscores for your username.");
        if(store.Data.Profiles.Any(p=>p.Username.Equals(username,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("That username already exists in this local world. Sign in or choose another.");
        string salt=S(a,"salt"),hash=S(a,"verifier");if(Convert.FromBase64String(salt).Length!=16||Convert.FromBase64String(hash).Length!=32)throw new InvalidDataException("The account credentials were incomplete.");
        var profile=new AppProfile{Created=Now,Username=username,DisplayName=Clean(S(a,"name"),60,"display name"),PasswordSalt=salt,PasswordHash=hash,PasswordIterations=ProfileAccounts.Iterations};
        // Creating a phone profile never claims private writings or switches the host's active identity.
        store.Data.Profiles.Add(profile);string token=Issue(profile.Id);return new{token,me=Me(sessions[token])};
    }
    object LoginChallenge(JsonElement a)
    {
        string username=S(a,"username").Trim().ToLowerInvariant();Limit("login:"+username,15,TimeSpan.FromMinutes(5));
        var p=store.Data.Profiles.FirstOrDefault(p=>p.Username.Equals(username,StringComparison.OrdinalIgnoreCase))??throw new UnauthorizedAccessException("That profile was not found in this local world.");
        if(p.PasswordHash.Length==0)throw new UnauthorizedAccessException("Use Continue with Google for this profile.");string challenge=Random();challenges[challenge]=new(p.Id,"",Now.AddMinutes(2),"login");return new{challenge,salt=p.PasswordSalt,iterations=p.PasswordIterations};
    }
    object Login(JsonElement a)
    {
        string challenge=S(a,"challenge");if(!challenges.Remove(challenge,out var c)||c.Kind!="login"||c.Expires<Now)throw new UnauthorizedAccessException("The sign-in expired. Try again.");
        var profile=store.Data.Profiles.Single(p=>p.Id==c.ProfileId);if(!ProfileAccounts.VerifyProof(profile,challenge,S(a,"proof")))throw new UnauthorizedAccessException("The password is incorrect.");
        string token=Issue(profile.Id);return new{token,me=Me(sessions[token])};
    }
    object Onboard(Session session,JsonElement a)
    {
        var p=Profile(session);if(p.HomeClaimed!=null)throw new InvalidOperationException("Your home suburb is permanently set. You can represent it from wherever you are.");
        string country=S(a,"country").Trim().ToUpperInvariant(),city=Clean(S(a,"city"),80,"home city"),home=S(a,"homeTerritoryId");
        try{_ = new RegionInfo(country);}catch{throw new InvalidDataException("Choose your home country.");}
        bool supported=country=="NZ"&&city.Equals("Christchurch",StringComparison.OrdinalIgnoreCase);
        if(supported){catalog.Get(home);if(!B(a,"confirmPermanent"))throw new InvalidDataException("Confirm your permanent home suburb before continuing.");}
        else if(home.Length>0)throw new InvalidDataException("Home suburbs are currently available for Christchurch, New Zealand.");
        p.DisplayName=Clean(S(a,"name",p.DisplayName),60,"display name");p.HomeCountry=country;p.HomeCity=supported?"Christchurch":city;p.HomeTerritoryId=supported?home:"";p.HomeClaimed=supported?Now:null;p.ExploreOnboarded=true;p.Updated=Now;return Me(session);
    }
    object Avatar(Session session,JsonElement a)
    {
        byte[] bytes=Convert.FromBase64String(S(a,"data"));if(bytes.Length is <20 or >750000)throw new InvalidDataException("Choose a smaller profile photo.");
        using var stream=new MemoryStream(bytes);using var image=System.Drawing.Image.FromStream(stream);
        if(image.Width is <1 or >4096||image.Height is <1 or >4096)throw new InvalidDataException("Choose a photo no larger than 4096 pixels.");
        using var square=new Bitmap(256,256);using(var graphics=Graphics.FromImage(square))
        {graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;int side=Math.Min(image.Width,image.Height);graphics.DrawImage(image,new Rectangle(0,0,256,256),new Rectangle((image.Width-side)/2,(image.Height-side)/2,side,side),GraphicsUnit.Pixel);}
        var p=Profile(session);string file="territories/avatars/"+p.Id+"-"+Guid.NewGuid().ToString("N")+".png";square.Save(store.PathFor(file),System.Drawing.Imaging.ImageFormat.Png);p.AvatarFile=file;p.Updated=Now;return Me(session);
    }
    object EnrolDevice(Session s,JsonElement a)
    {
        string key=S(a,"publicKey");using var rsa=RSA.Create();rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key),out _);
        if(rsa.KeySize!=2048)throw new InvalidDataException("Use a supported phone signing key.");
        string id=Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo())).ToLowerInvariant();
        if(!World.Devices.Any(d=>d.Id==id&&d.ProfileId==s.ProfileId)){Limit("enrol:"+s.ProfileId,4,TimeSpan.FromHours(1));World.Devices.Add(new(){Id=id,ProfileId=s.ProfileId,PublicKey=key});}
        return new{deviceId=id,approved=World.Devices.Single(d=>d.Id==id&&d.ProfileId==s.ProfileId).Approved,code=id[..12].ToUpperInvariant()};
    }
    object Devices()=>World.Devices.Select(d=>new{id=d.Id,profileId=d.ProfileId,artist=Artist(store.Data.Profiles.Single(p=>p.Id==d.ProfileId)),code=d.Id[..12].ToUpperInvariant(),approved=d.Approved});
    object ApproveDevice(Session s,JsonElement a)
    {
        RequireModerator(s);
        var d=World.Devices.SingleOrDefault(d=>d.Id==S(a,"deviceId")&&d.ProfileId==S(a,"profileId"))??throw new InvalidDataException("Device not found.");
        d.Approved=B(a,"approve");d.ApprovedAt=d.Approved?Now:null;
        return new{ok=true};
    }
    bool AuthorizePreview(Session s,string id)
    {
        if(originalTransfers.TryGetValue(id,out var transfer))return transfer.ProfileId==s.ProfileId&&World.Uploads.Any(u=>u.Id==transfer.UploadId&&u.ProfileId==s.ProfileId&&u.Captured!=null);
        if(exportMedia.TryGetValue(id,out var export))return (!exportPromotionIds.TryGetValue(id,out var promotion)||CanPromote(promotion))&&export.ProfileId==s.ProfileId&&export.Expires>Now;
        if(relayMedia.TryGetValue(id,out var relay)){try{var item=RelayItem(s,relay.Item);return item.Revision==relay.Revision&&RelayConsent(s,item);}catch(InvalidDataException){return false;}catch(UnauthorizedAccessException){return false;}}
        string? upload=previewIds.FirstOrDefault(p=>p.Value==id).Key;
        return upload!=null&&(World.Uploads.Any(u=>u.Id==upload&&u.ProfileId==s.ProfileId)||World.Recordings.Any(r=>r.Id==upload&&r.ProfileId==s.ProfileId&&!r.Removed));
    }
    object PresenceChallenge(Session s,JsonElement a)
    {
        string device=S(a,"deviceId");if(!World.Devices.Any(d=>d.Id==device&&d.ProfileId==s.ProfileId&&d.Approved))throw new UnauthorizedAccessException("Ask the Windows host to approve this phone in Profile > Location devices first.");
        Limit("presence:"+s.ProfileId,30,TimeSpan.FromMinutes(1));string nonce=Random();challenges[nonce]=new(s.ProfileId,device,Now.AddSeconds(45),"presence:"+s.Id);return new{nonce};
    }
    object ConfirmPresence(Session s,JsonElement a)
    {
        string nonce=S(a,"nonce"),payload=S(a,"payload");
        if(!challenges.Remove(nonce,out var c)||c.Kind!="presence:"+s.Id||c.ProfileId!=s.ProfileId||c.Expires<Now)throw new UnauthorizedAccessException("Your location check expired. Check again.");
        var device=World.Devices.SingleOrDefault(d=>d.Id==c.DeviceId&&d.ProfileId==s.ProfileId&&d.Approved)??throw new UnauthorizedAccessException("This location device is no longer approved.");using var rsa=RSA.Create();rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(device.PublicKey),out _);
        if(!rsa.VerifyData(Encoding.UTF8.GetBytes(nonce+"\n"+payload),Convert.FromBase64String(S(a,"signature")),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))throw new UnauthorizedAccessException("The phone location signature did not match.");
        using var doc=JsonDocument.Parse(payload);var fix=doc.RootElement;
        if(B(fix,"mock")||N(fix,"ageMs",double.PositiveInfinity)>30000||N(fix,"ageMs",-1)<0)throw new InvalidDataException("Use a fresh, real location reading from your phone.");
        double lat=N(fix,"latitude",double.NaN),lon=N(fix,"longitude",double.NaN),accuracy=N(fix,"accuracy",double.NaN);
        var area=catalog.Confirm(lat,lon,accuracy);
        var previous=presences.GetValueOrDefault(s.Id);
        if(previous!=null&&TerritoryCatalog.Distance(previous.Latitude,previous.Longitude,lat,lon)>Math.Max(200,(Now-previous.Seen).TotalSeconds*65))throw new InvalidDataException("That location moved too quickly. Wait for a stable reading.");
        presences[s.Id]=new(area.Id,c.DeviceId,Now.AddSeconds(90),lat,lon,Now);return Me(s);
    }
    void RequirePresence(Session s,string territory)
    {
        if(!presences.TryGetValue(s.Id,out var p)||p.Expires<=Now||p.TerritoryId!=territory||!World.Devices.Any(d=>d.Id==p.DeviceId&&d.ProfileId==s.ProfileId&&d.Approved))throw new InvalidOperationException("Visit this suburb and check your phone's location to continue. Home allegiance never grants remote votes.");
    }
    bool Blocked(string? viewer,string artist)=>viewer!=null&&World.Blocks.Any(b=>b.ProfileId==viewer&&b.BlockedProfileId==artist);
    int Votes(string recording)=>World.Votes.Count(v=>v.RecordingId==recording);
    TerritoryRecording Recording(string id)=>World.Recordings.FirstOrDefault(r=>r.Id==id&&!r.Removed)??throw new InvalidDataException("That recording is no longer available.");
    object RecordingPublic(TerritoryRecording r,string? viewer)=>new{id=r.Id,territoryId=r.TerritoryId,suburb=catalog.Get(r.TerritoryId).Name,title=r.Title,beatId=r.BeatId,duration=r.Duration,created=r.Created,votes=Votes(r.Id),voted=World.Votes.Any(v=>v.ProfileId==viewer&&v.RecordingId==r.Id),artist=Artist(store.Data.Profiles.Single(p=>p.Id==r.ProfileId)),url=PlaybackUrl(r,viewer),fallbackUrl=VisibleRecording(r,viewer)&&UseLowData(r,viewer)?Media("recording-"+r.Id,r.MixFile):"",quality=UseLowData(r,viewer)?"64 kbps MP3":"Original-quality mix",voice=r.Voice.Preset,genre=r.Genre,credits=r.Credits,contributorCredits=Experience.Credits.Where(c=>c.RecordingId==r.Id&&c.Accepted!=null&&c.Withdrawn==null).Select(c=>new{role=c.Role,name=c.Name}),explicitContent=r.Explicit,allowShare=r.AllowShare,entryRoute=r.EntryRoute,owned=r.ProfileId==viewer,removed=r.Removed};
    TerritoryRecording? Champion(string territory)=>World.Crowns.LastOrDefault(c=>c.TerritoryId==territory&&c.Until==null) is {} crown?World.Recordings.FirstOrDefault(r=>r.Id==crown.RecordingId&&!r.Removed):null;
    object? ChampionPublic(string territory,string? viewer){var r=Champion(territory);return r==null||!VisibleRecording(r,viewer)?null:RecordingPublic(r,viewer);}
    object Rankings(string territory,string token)
    {
        var area=catalog.Get(territory);Session? s=null;try{s=Authenticate(token);}catch(UnauthorizedAccessException){}
        string? viewer=s?.ProfileId;var champion=Champion(territory);
        var ranked=World.Recordings.Where(r=>r.TerritoryId==territory&&!r.Removed).OrderByDescending(r=>Votes(r.Id)).ThenBy(r=>r.Id==champion?.Id?0:1).ThenBy(r=>r.Created).ThenBy(r=>r.Id).ToArray();
        bool here=s!=null&&presences.TryGetValue(s.Id,out var p)&&p.Expires>Now&&p.TerritoryId==territory&&World.Devices.Any(d=>d.Id==p.DeviceId&&d.ProfileId==s.ProfileId&&d.Approved);
        return new{territoryId=territory,name=area.Name,claimed=champion!=null,champion=ChampionPublic(territory,viewer),canVote=here,canSubmit=here||(s!=null&&Profile(s).HomeTerritoryId==territory),recordings=ranked.Select((r,i)=>new{rank=i+1,recording=r}).Where(x=>VisibleRecording(x.recording,viewer)).Select(x=>new{rank=x.rank,track=RecordingPublic(x.recording,viewer)}),challengers=ranked.Where(r=>r.Id!=champion?.Id&&VisibleRecording(r,viewer)).OrderByDescending(r=>r.Created).Take(4).Select(r=>r.Id),history=World.Crowns.Where(c=>c.TerritoryId==territory&&c.Until!=null).OrderByDescending(c=>c.Since).Take(20).Select(c=>new{c.Since,c.Until,c.ArtistName,c.CrewName,track=World.Recordings.Find(r=>r.Id==c.RecordingId) is {} r&&VisibleRecording(r,viewer)?RecordingPublic(r,viewer):null})};
    }
    void Recount(string territory)
    {
        var previous=World.Crowns.LastOrDefault(c=>c.TerritoryId==territory&&c.Until==null);
        var winner=World.Recordings.Where(r=>r.TerritoryId==territory&&!r.Removed).OrderByDescending(r=>Votes(r.Id)).ThenBy(r=>r.Id==previous?.RecordingId?0:1).ThenBy(r=>r.Created).ThenBy(r=>r.Id).FirstOrDefault();
        if(winner?.Id==previous?.RecordingId)return;
        if(previous!=null)previous.Until=Now;
        if(winner!=null)World.Crowns.Add(new(){TerritoryId=territory,RecordingId=winner.Id,Since=Now,ArtistName=store.Data.Profiles.Single(p=>p.Id==winner.ProfileId).DisplayName,CrewId=CrewFor(winner.ProfileId)?.Id??"",CrewName=CrewFor(winner.ProfileId)?.Name??""});
    }
    void Vote(Session s,string recordingId)
    {
        var recording=Recording(recordingId);RequirePresence(s,recording.TerritoryId);Limit("vote:"+s.ProfileId,20,TimeSpan.FromMinutes(1));if(presences.TryGetValue(s.Id,out var votePresence))Limit("vote-device:"+votePresence.DeviceId,30,TimeSpan.FromMinutes(1));Limit("vote-world",600,TimeSpan.FromMinutes(1));
        if(recording.ProfileId==s.ProfileId)throw new InvalidOperationException("You cannot vote for your own recording. Give another local voice your support.");
        if(Blocked(s.ProfileId,recording.ProfileId))throw new InvalidOperationException("Unblock this artist before voting for their recording.");
        string previousVote=World.Votes.FirstOrDefault(v=>v.ProfileId==s.ProfileId&&v.TerritoryId==recording.TerritoryId)?.RecordingId??"none",previousCrown=Champion(recording.TerritoryId)?.Id??"none";World.Votes.RemoveAll(v=>v.ProfileId==s.ProfileId&&v.TerritoryId==recording.TerritoryId);
        World.Votes.Add(new(){ProfileId=s.ProfileId,TerritoryId=recording.TerritoryId,RecordingId=recordingId,Updated=Now});Recount(recording.TerritoryId);Audit(s,"vote",recording.TerritoryId,$"from={previousVote};to={recording.Id};crownBefore={previousCrown};crownAfter={Champion(recording.TerritoryId)?.Id??"none"}");
    }
    object RequestVote(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));Limit("requestVote:"+s.ProfileId,10,TimeSpan.FromMinutes(1));
        if(r.ProfileId==s.ProfileId)throw new InvalidOperationException("You cannot vote for your own recording.");
        foreach(var old in pendingActions.Values.Where(p=>p.ProfileId==s.ProfileId&&p.Status=="pending").ToArray())pendingActions.Remove(old.Id);
        string id=Random();pendingActions[id]=new(id,s.ProfileId,r.Id,Now.AddMinutes(2));return new{id,status="pending"};
    }
    PendingAction Pending(Session s,JsonElement a)=>pendingActions.TryGetValue(S(a,"id"),out var p)&&p.ProfileId==s.ProfileId?p:throw new InvalidDataException("That phone confirmation expired.");
    object VoteStatus(Session s,JsonElement a){var p=Pending(s,a);return new{status=p.Expires<Now?"expired":p.Status};}
    object ConfirmVote(Session s,JsonElement a)
    {
        var p=Pending(s,a);if(p.Expires<Now)throw new InvalidOperationException("That vote request expired.");
        if(p.Status!="confirmed"){Vote(s,p.RecordingId);pendingActions[p.Id]=p with{Status="confirmed"};}return new{status="confirmed"};
    }
    object BeginRecording(Session s,JsonElement a)
    {
        string operation=S(a,"operationId");if(operation.Length>0){if(!Guid.TryParseExact(operation,"N",out _))throw new InvalidDataException("Invalid recording operation ID.");var receipt=JsonSerializer.SerializeToElement(BeginReceipt(s,a,operation));if(receipt.GetProperty("found").GetBoolean())return receipt;}
        bool practice=B(a,"practice");var profile=Profile(s);if(!practice&&!profile.ExploreOnboarded)throw new InvalidOperationException("Choose the place you represent first.");
        string territory=catalog.Get(S(a,"territoryId")).Id;bool home=profile.HomeClaimed!=null&&profile.HomeTerritoryId==territory;if(!home&&!practice)RequirePresence(s,territory);
        Limit("record:"+s.ProfileId,20,TimeSpan.FromHours(1));var beat=TerritoryAudio.Get(S(a,"beatId"));
        var voice=new VocalSettings{Preset=S(a,"voice","dry"),Amount=1,Key=beat.Key,Scale=beat.Scale};if(!VocalEffects.Valid(voice))throw new InvalidDataException("Choose an available vocal effect.");
        var upload=new TerritoryUpload{Id=operation.Length>0?operation:Guid.NewGuid().ToString("N"),ProfileId=s.ProfileId,TerritoryId=territory,BeatId=beat.Id,Title=Clean(S(a,"title"),80,"track title"),EntryRoute=practice?"practice":home?"home":"visit",Started=Now,Voice=voice};
        World.Uploads.Add(upload);return new{uploadId=upload.Id,maximumSeconds=TerritoryAudio.MaximumSeconds};
    }
    TerritoryUpload Upload(Session s,JsonElement a)
    {
        var u=World.Uploads.FirstOrDefault(u=>u.Id==S(a,"uploadId")&&u.ProfileId==s.ProfileId)??throw new InvalidDataException("That recording session was not found.");
        if(u.EntryRoute=="visit"&&u.Captured==null&&u.Started<Now-TimeSpan.FromMinutes(5))throw new InvalidOperationException("That recording session expired. Your local microphone file is still on this device.");return u;
    }
    object SealCapture(Session s,JsonElement a)
    {
        var u=Upload(s,a);long bytes=(long)N(a,"bytes");string hash=S(a,"sha256").ToLowerInvariant();double offset=N(a,"offset");
        if(bytes is <44 or >12500000||!Regex.IsMatch(hash,"^[a-f0-9]{64}$")||!double.IsFinite(offset)||offset is <0 or >3)throw new InvalidDataException("The capture details were invalid.");
        if(u.Captured!=null){if(u.Bytes!=bytes||u.Sha256!=hash||u.Offset!=offset)throw new InvalidOperationException("This recording was already sealed with different audio.");return new{ok=true};}
        if(u.EntryRoute=="visit")RequirePresence(s,u.TerritoryId);
        u.Captured=Now;u.Bytes=bytes;u.Sha256=hash;u.Offset=offset;return new{ok=true};
    }
    string Partial(TerritoryUpload u)=>store.PathFor("territories/uploads/"+u.Id+".wav");
    object UploadStatus(Session s,JsonElement a)
    {
        var committed=World.Recordings.Find(r=>r.Id==S(a,"uploadId")&&r.ProfileId==s.ProfileId);if(committed!=null)return new{completed=true,track=RecordingPublic(committed,s.ProfileId)};
        var u=Upload(s,a);return new{completed=false,offset=File.Exists(Partial(u))?new FileInfo(Partial(u)).Length:0,chunkLimit=196608,sealedCapture=u.Captured!=null};
    }
    object UploadChunk(Session s,JsonElement a)
    {
        var u=Upload(s,a);if(u.Captured==null)throw new InvalidOperationException("Finish the microphone capture before uploading.");
        byte[] bytes=Convert.FromBase64String(S(a,"data"));if(bytes.Length is <1 or >196608)throw new InvalidDataException("Invalid recording chunk.");
        string path=Partial(u);long length=File.Exists(path)?new FileInfo(path).Length:0,offset=(long)N(a,"offset",-1);
        if(offset<0||offset>length||offset+bytes.Length>u.Bytes)throw new InvalidDataException("The recording upload offset did not match.");
        if(offset<length){if(offset+bytes.Length>length)throw new InvalidDataException("Retry the recording from its saved offset.");using var prior=File.OpenRead(path);prior.Position=offset;byte[] existing=new byte[bytes.Length];prior.ReadExactly(existing);if(!CryptographicOperations.FixedTimeEquals(existing,bytes))throw new InvalidDataException("The retry contained different audio.");return new{offset=length};}
        using(var file=new FileStream(path,FileMode.Append,FileAccess.Write,FileShare.None)){file.Write(bytes);file.Flush(true);}return new{offset=length+bytes.Length};
    }
    object PublishRecording(Session s,JsonElement a)
    {
        var committed=World.Recordings.Find(r=>r.Id==S(a,"uploadId")&&r.ProfileId==s.ProfileId);if(committed!=null)return RecordingPublic(committed,s.ProfileId);
        var u=Upload(s,a);if(u.EntryRoute=="practice")throw new InvalidOperationException("Private practice cannot enter the rankings. Record a new home or visitor entry to compete.");string partial=Partial(u);
        var audio=preparedAudio??throw new InvalidOperationException("Prepare this recording's audio first.");
        string original="territories/recordings/"+u.Id+"-original.wav",mix="territories/recordings/"+u.Id+".wav";
        File.Copy(audio.Original,store.PathFor(original),true);File.Copy(audio.Mix,store.PathFor(mix),true);double duration=audio.Duration;
        var recording=new TerritoryRecording{Id=u.Id,ProfileId=s.ProfileId,TerritoryId=u.TerritoryId,Title=u.Title,BeatId=u.BeatId,OriginalFile=original,MixFile=mix,Sha256=u.Sha256,MixSha256=audio.MixHash,Duration=duration,Voice=u.Voice,EntryRoute=u.EntryRoute,Created=Now};
        if(audio.LowData.Length>0){recording.LowDataFile="territories/recordings/"+u.Id+"-preview.mp3";File.Copy(audio.LowData,store.PathFor(recording.LowDataFile),true);}World.Recordings.Add(recording);Recount(recording.TerritoryId);World.Uploads.Remove(u);AfterCommit(()=>File.Delete(partial));return RecordingPublic(recording,s.ProfileId);
    }
    object PreviewRecording(Session s,JsonElement a)
    {
        var u=Upload(s,a);var audio=preparedAudio??throw new InvalidOperationException("Prepare this recording's audio first.");
        if(!previewIds.TryGetValue(u.Id,out string? id))previewIds[u.Id]=id="private-"+Random();
        return new{url=publishPrivate(id,audio.Mix),duration=audio.Duration,privatePreview=true,voice=u.Voice.Preset,beatGain=u.BeatGain,vocalGain=u.VocalGain,trimStart=u.TrimStart,trimEnd=u.TrimEnd,undoAvailable=u.Edits.Count>0};
    }

    object Report(Session s,JsonElement a)
    {
        var r=Recording(S(a,"recordingId"));string reason=Clean(S(a,"reason"),500,"report reason");Limit("report:"+s.ProfileId,10,TimeSpan.FromHours(1));
        if(!World.Reports.Any(x=>x.ReporterId==s.ProfileId&&x.RecordingId==r.Id&&x.Resolution=="")){World.Reports.Add(new(){ReporterId=s.ProfileId,RecordingId=r.Id,Reason=reason,Created=Now});}return new{ok=true};
    }
    object Block(Session s,JsonElement a)
    {
        string id=S(a,"profileId");if(id==s.ProfileId||!store.Data.Profiles.Any(p=>p.Id==id))throw new InvalidDataException("Choose another artist.");
        World.Blocks.RemoveAll(b=>b.ProfileId==s.ProfileId&&b.BlockedProfileId==id);if(!B(a,"unblock"))World.Blocks.Add(new(){ProfileId=s.ProfileId,BlockedProfileId=id});return new{ok=true};
    }
    void Remove(TerritoryRecording r){r.Removed=true;World.Votes.RemoveAll(v=>v.RecordingId==r.Id);Recount(r.TerritoryId);AfterCommit(()=>{revoke("recording-"+r.Id);revoke("recordinglow-"+r.Id);if(previewIds.Remove(r.Id,out var preview))revoke(preview);});}
    object RemoveOwn(Session s,JsonElement a){var r=Recording(S(a,"recordingId"));if(r.ProfileId!=s.ProfileId)throw new UnauthorizedAccessException("Only the artist can remove their recording.");Remove(r);return new{ok=true};}
    static void RequireModerator(Session s){if(!s.Moderator)throw new UnauthorizedAccessException("Moderation is available on the Windows host.");}
    object Reports()=>World.Reports.Where(r=>r.Resolution=="").Select(r=>new{id=r.Id,reason=r.Reason,created=r.Created,track=World.Recordings.Find(t=>t.Id==r.RecordingId) is {} t?RecordingPublic(t,null):null});
    object Moderate(Session s,JsonElement a)
    {
        RequireModerator(s);var report=World.Reports.FirstOrDefault(r=>r.Id==S(a,"id"))??throw new InvalidDataException("Report not found.");
        bool remove=B(a,"remove");if(remove&&World.Recordings.Find(r=>r.Id==report.RecordingId&&!r.Removed) is {} track)Remove(track);
        report.Resolution=remove?"removed":"kept";report.Resolved=Now;report.Response=S(a,"response",remove?"Removed after host review.":"Kept after host review.");if(report.Response.Length>1000)throw new InvalidDataException("Keep the response under 1,000 characters.");Audit(s,"moderate",report.Id,report.Response);return Reports();
    }
}
