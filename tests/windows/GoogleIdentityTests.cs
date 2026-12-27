using System.Text.Json;
namespace MusicLab;

public static class GoogleIdentityTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        bool Reject(Action action){try{action();return false;}catch(Exception e)when(e is UnauthorizedAccessException or InvalidOperationException or InvalidDataException){return true;}}
        string password=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var data=new LibraryData();var local=ProfileAccounts.Create(data,"existing_artist","Existing artist",password);
        local.HomeTerritoryId="unchanged-home";var writing=new Writing{Title="Private",OwnerProfileId=local.Id};data.Writings.Add(writing);
        string hash=local.PasswordHash;var identity=new GoogleIdentity("google-subject-1","Google name");
        var linked=ProfileAccounts.Google(data,identity,local.Id);
        check(linked.Id==local.Id&&linked.HomeTerritoryId=="unchanged-home"&&linked.PasswordHash==hash&&writing.OwnerProfileId==local.Id,"Explicit Google linking preserves profile ID, home, password and lyric ownership");
        check(ProfileAccounts.Google(data,identity).Id==local.Id&&data.Profiles.Count==1,"Repeat Google sign-in resolves the same profile by subject");
        check(Reject(()=>ProfileAccounts.Google(data,new("other-subject","Existing artist"),local.Id)),"Google linking cannot replace a linked identity");
        var fresh=ProfileAccounts.Google(data,new("other-subject","Existing artist"));
        check(fresh.Id!=local.Id&&data.ActiveProfileId==local.Id&&fresh.PasswordHash.Length==0,"Matching display names never merge identities or switch the host profile");
        check(Reject(()=>ProfileAccounts.Google(data,identity,fresh.Id)),"Google identity cannot be attached to two local profiles");
        check(!ProfileAccounts.VerifyProof(fresh,"challenge",Convert.ToBase64String(new byte[32]))&&Reject(()=>ProfileAccounts.Login(data,fresh.Username,password)),"Google-only accounts reject local password and challenge-proof login");
        var settings=new GoogleSignInSettings{WebClientId=Guid.NewGuid().ToString("N")+".apps.googleusercontent.com"};
        check(Reject(()=>new GoogleSignInSettings().Client("android"))&&Reject(()=>settings.Client("browser")),"Unconfigured or unsupported Google sign-in fails clearly");
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();string nonce=new('a',64);
        JsonElement Claims(string n,long iat,long exp)=>JsonSerializer.SerializeToElement(new{nonce=n,iat,exp});
        check(GoogleTokenVerifier.ValidateClaims("sub","Name",true,Claims(nonce,now,now+3600),nonce,now).Subject=="sub","Verified Google claims require a matching nonce and fresh token");
        check(Reject(()=>GoogleTokenVerifier.ValidateClaims("sub","Name",true,Claims("wrong",now,now+3600),nonce,now)),"Wrong Google nonce is rejected");
        check(Reject(()=>GoogleTokenVerifier.ValidateClaims("sub","Name",true,Claims(nonce,now-700,now+3600),nonce,now))&&Reject(()=>GoogleTokenVerifier.ValidateClaims("sub","Name",true,Claims(nonce,now,now-1),nonce,now)),"Stale and expired Google claims are rejected");
        check(Reject(()=>GoogleTokenVerifier.ValidateClaims("sub","Name",false,Claims(nonce,now,now+3600),nonce,now)),"Unverified Google email claim is rejected");
        check(Reject(()=>GoogleTokenVerifier.Verify("not-a-google-token","audience",nonce).GetAwaiter().GetResult()),"Malformed Google tokens fail closed before identity creation");
        var store=new LibraryStore(Path.Combine(root,"google-world"));
        using var service=new TerritoryService(store,new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson")));
        var start=JsonSerializer.SerializeToElement(service.BeginGoogle(JsonSerializer.SerializeToElement(new{platform="android"}),"",settings));
        var args=JsonSerializer.SerializeToElement(new{nonce=start.GetProperty("nonce").GetString()});
        var attempt=service.ConsumeGoogle(args);
        check(Reject(()=>service.ConsumeGoogle(args)),"Google server challenges are single-use, including failed verification attempts");
        check(Reject(()=>service.BeginGoogle(JsonSerializer.SerializeToElement(new{platform="android",link=true}),"invalid-session",settings)),"Google linking requires an authenticated existing profile session");
        service.CompleteGoogle(attempt,new("saved-subject","Artist"));var reopened=new LibraryStore(store.Root);LibraryValidation.Check(reopened.Data);
        check(reopened.Data.Profiles.Single().GoogleSubject=="saved-subject"&&reopened.Data.ActiveProfileId==null,"Google-only profile persists without signing the desktop owner in");
        reopened.Data.Profiles.Add(new AppProfile{Username="duplicate",DisplayName="Duplicate",GoogleSubject="saved-subject"});
        check(Reject(()=>LibraryValidation.Check(reopened.Data)),"Library validation rejects duplicate Google identities");
    }
}
