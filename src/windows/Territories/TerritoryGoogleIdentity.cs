using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService
{
    public sealed record GoogleAttempt(string Nonce,string Audience,string LinkProfileId,string SessionToken,DateTime Expires);
    readonly Dictionary<string,GoogleAttempt> googleAttempts=[];
    public object BeginGoogle(JsonElement a,string sessionToken,GoogleSignInSettings? settings=null)
    {
        foreach(var key in googleAttempts.Where(x=>x.Value.Expires<Now).Select(x=>x.Key).ToArray())googleAttempts.Remove(key);
        Limit("google",30,TimeSpan.FromMinutes(5));
        string audience=(settings??GoogleSignInSettings.Load()).Client(S(a,"platform"));
        string link=B(a,"link")?Authenticate(sessionToken).ProfileId:"";
        string nonce=GoogleTokenVerifier.Random();googleAttempts[nonce]=new(nonce,audience,link,link.Length>0?sessionToken:"",Now.AddMinutes(3));
        return new{nonce,clientId=audience};
    }
    public GoogleAttempt ConsumeGoogle(JsonElement a)
    {
        if(!googleAttempts.Remove(S(a,"nonce"),out var attempt)||attempt.Expires<Now)
            throw new UnauthorizedAccessException("Google sign-in expired or was already used. Try again.");
        return attempt;
    }
    public object CompleteGoogle(GoogleAttempt attempt,GoogleIdentity identity)
    {
        if(attempt.Expires<Now)throw new UnauthorizedAccessException("Google sign-in expired. Try again.");
        if(attempt.LinkProfileId.Length>0&&Authenticate(attempt.SessionToken).ProfileId!=attempt.LinkProfileId)
            throw new UnauthorizedAccessException("Sign into the profile you want to link first.");
        // Finish the durable update before issuing a session, including on disk errors.
        string profileId=store.CommitTerritories(()=>ProfileAccounts.Google(store.Data,identity,attempt.LinkProfileId).Id);
        string token=Issue(profileId);return new{token,me=Me(sessions[token]),profileId};
    }
    public object GooglePhonePayload(string token)=>ProfileAccounts.PhonePayload(store.Data,Profile(Authenticate(token)));
}
