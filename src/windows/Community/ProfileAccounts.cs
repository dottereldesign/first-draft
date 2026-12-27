using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MusicLab;

public static class ProfileAccounts
{
    public const int Iterations=210_000;

    public static AppProfile Create(LibraryData library,string username,string displayName,string password)
    {
        username=NormalizeUsername(username);displayName=CleanDisplayName(displayName,username);ValidatePassword(password);
        if(library.Profiles.Any(x=>x.Username.Equals(username,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("That username already exists on this computer.");
        byte[] salt=RandomNumberGenerator.GetBytes(16),hash=Derive(password,salt,Iterations);
        var profile=new AppProfile{Username=username,DisplayName=displayName,PasswordSalt=Convert.ToBase64String(salt),PasswordHash=Convert.ToBase64String(hash),PasswordIterations=Iterations};
        library.Profiles.Add(profile);library.ActiveProfileId=profile.Id;ClaimUnownedWritings(library,profile.Id);return profile;
    }

    public static AppProfile Login(LibraryData library,string username,string password)
    {
        username=NormalizeUsername(username);var profile=library.Profiles.Find(x=>!x.Deleted&&x.Username.Equals(username,StringComparison.OrdinalIgnoreCase))??throw new InvalidOperationException("That profile was not found on this computer.");
        if(profile.PasswordHash.Length==0)throw new InvalidOperationException("Use Continue with Google for this profile.");
        byte[] actual=Derive(password,Convert.FromBase64String(profile.PasswordSalt),profile.PasswordIterations),expected=Convert.FromBase64String(profile.PasswordHash);
        if(!CryptographicOperations.FixedTimeEquals(actual,expected))throw new InvalidOperationException("The password is incorrect.");library.ActiveProfileId=profile.Id;return profile;
    }

    public static AppProfile Find(LibraryData library,string username)=>library.Profiles.Find(x=>!x.Deleted&&x.Username.Equals(NormalizeUsername(username),StringComparison.OrdinalIgnoreCase))??throw new InvalidOperationException("That profile was not found on this computer.");
    public static bool VerifyProof(AppProfile profile,string challenge,string proof)
    {
        if(profile.PasswordHash.Length==0)return false;
        byte[] key=Convert.FromBase64String(profile.PasswordHash),expected=HMACSHA256.HashData(key,Encoding.UTF8.GetBytes(challenge)),actual;
        try{actual=Convert.FromBase64String(proof);}catch{return false;}return CryptographicOperations.FixedTimeEquals(expected,actual);
    }
    public static int ClaimUnownedWritings(LibraryData library,string profileId){int count=0;foreach(var writing in library.Writings.Where(x=>string.IsNullOrWhiteSpace(x.OwnerProfileId))){writing.OwnerProfileId=profileId;count++;}return count;}
    public static object Public(LibraryData library,AppProfile profile)=>new{id=profile.Id,profile.Username,profile.DisplayName,googleLinked=profile.GoogleSubject.Length>0,writingCount=library.Writings.Count(x=>x.OwnerProfileId==profile.Id),profile.Created,profile.Updated};
    public static AppProfile Google(LibraryData library,GoogleIdentity identity,string linkProfileId="")
    {
        if(string.IsNullOrWhiteSpace(identity.Subject)||identity.Subject.Length>255)throw new UnauthorizedAccessException("Invalid Google identity.");
        var existing=library.Profiles.SingleOrDefault(p=>p.GoogleSubject==identity.Subject);
        if(linkProfileId.Length>0)
        {
            var target=library.Profiles.SingleOrDefault(p=>p.Id==linkProfileId)??throw new UnauthorizedAccessException("The profile to link no longer exists.");
            if(existing!=null&&existing.Id!=target.Id)throw new InvalidOperationException("That Google account already belongs to another profile in this world. Sign into it instead.");
            if(target.GoogleSubject.Length>0&&target.GoogleSubject!=identity.Subject)throw new InvalidOperationException("This profile is already linked to another Google account.");
            target.GoogleSubject=identity.Subject;target.Updated=DateTime.UtcNow;return target;
        }
        if(existing!=null)return existing;
        string username="artist_"+Guid.NewGuid().ToString("N")[..12];
        var created=new AppProfile{Username=username,DisplayName=CleanDisplayName(identity.Name,"New artist"),GoogleSubject=identity.Subject};
        // A new external identity must never take ownership of another person's local lyrics.
        library.Profiles.Add(created);return created;
    }
    public static object PhonePayload(LibraryData library,AppProfile profile)=>new{profile=Public(library,profile),writings=library.Writings.Where(x=>x.OwnerProfileId==profile.Id).OrderByDescending(x=>x.Updated).Select(x=>new{x.Id,x.Title,x.Text,x.Updated}).ToArray()};

    static byte[] Derive(string password,byte[] salt,int iterations)=>Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password),salt,iterations,HashAlgorithmName.SHA256,32);
    static string NormalizeUsername(string value){string result=(value??"").Trim().ToLowerInvariant();if(!Regex.IsMatch(result,"^[a-z0-9][a-z0-9._-]{2,31}$"))throw new InvalidDataException("Use 3–32 letters, numbers, dots, dashes or underscores for the username.");return result;}
    static string CleanDisplayName(string value,string fallback){string result=Regex.Replace((value??"").Replace('\r',' ').Replace('\n',' ').Trim(),"\\s+"," ");if(result.Length==0)result=fallback;if(result.Length>60)result=result[..60];return result;}
    static void ValidatePassword(string value){if(value==null||value.Length<8||value.Length>256)throw new InvalidDataException("Use a password between 8 and 256 characters.");}
}
