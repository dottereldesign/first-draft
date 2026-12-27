using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth;

namespace MusicLab;

public sealed record GoogleIdentity(string Subject,string Name);

public sealed class GoogleSignInSettings
{
    public string DesktopClientId { get; set; } = "";
    public string DesktopClientSecret { get; set; } = "";
    public string WebClientId { get; set; } = "";
    public static string ConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","google-signin.json");
    public static GoogleSignInSettings Load()
    {
        if(!File.Exists(ConfigPath))return new();
        try{return JsonSerializer.Deserialize<GoogleSignInSettings>(File.ReadAllText(ConfigPath),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??new();}
        catch{throw new InvalidOperationException("Google sign-in settings could not be read. Check google-signin.json on Windows.");}
    }
    public string Client(string platform)
    {
        string value=platform switch{"windows"=>DesktopClientId,"android"=>WebClientId,_=>""};
        if(!System.Text.RegularExpressions.Regex.IsMatch(value??"",@"^[A-Za-z0-9_-]+\.apps\.googleusercontent\.com$"))
            throw new InvalidOperationException("Google sign-in is unavailable on this PC. You can still use First Draft locally.");
        return value!;
    }
}

public static class GoogleTokenVerifier
{
    public static async Task<GoogleIdentity> Verify(string token,string audience,string nonce)
    {
        if(token.Length is <20 or >16000)throw new UnauthorizedAccessException("Google sign-in returned an invalid identity.");
        try
        {
            // Google's library checks Google's signatures, issuer, audience and token times.
            var payload=await GoogleJsonWebSignature.ValidateAsync(token,new GoogleJsonWebSignature.ValidationSettings{Audience=[audience]}).WaitAsync(TimeSpan.FromSeconds(20));
            using var json=JsonDocument.Parse(Decode(token.Split('.')[1]));
            return ValidateClaims(payload.Subject,payload.Name,payload.EmailVerified,json.RootElement,nonce,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }
        catch(Exception e)when(e is not UnauthorizedAccessException)
        {throw new UnauthorizedAccessException("Google sign-in could not be verified. Check your internet connection and try again.");}
    }
    internal static GoogleIdentity ValidateClaims(string subject,string? name,bool verified,JsonElement claims,string nonce,long now)
    {
        if(string.IsNullOrWhiteSpace(subject)||subject.Length>255||!verified||nonce.Length<32||
           !claims.TryGetProperty("nonce",out var n)||n.ValueKind!=JsonValueKind.String||n.GetString()!=nonce||
           !claims.TryGetProperty("iat",out var issued)||!issued.TryGetInt64(out var iat)||iat<now-600||iat>now+60||
           !claims.TryGetProperty("exp",out var expires)||!expires.TryGetInt64(out var exp)||exp<=now)
            throw new UnauthorizedAccessException("Google sign-in expired or did not match this attempt. Try again.");
        return new(subject,string.IsNullOrWhiteSpace(name)?"New artist":name);
    }
    public static string Random() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    public static string Encode(byte[] value)=>Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    static byte[] Decode(string value)=>Convert.FromBase64String(value.Replace('-','+').Replace('_','/')+new string('=',(4-value.Length%4)%4));
}
