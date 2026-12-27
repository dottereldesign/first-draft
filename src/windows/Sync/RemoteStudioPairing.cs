using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

// Kept outside library metadata: pairing keys must never enter UI state or exports.
public sealed class RemoteStudioPairing
{
    public string Kind { get; set; }="";
    public string TargetId { get; set; }="";
    public string Token { get; set; }="";
    public int Port { get; set; }

    public static RemoteStudioPairing Load(string path)
    {
        if(!File.Exists(path))return new();
        var value=JsonSerializer.Deserialize<RemoteStudioPairing>(File.ReadAllText(path))??new();
        if(value.Port is <1 or >65535||value.Token.Length!=36||!value.Token.All(Uri.IsHexDigit))return new();
        return value;
    }

    // A separate credential keeps old per-song QR links limited to their original scope.
    public static string SessionPath(string root,string kind,string targetId)=>
        kind=="record"?PathForLibrary(root,"studio-follow",""):PathForLibrary(root,kind,targetId);

    public static string PathForLibrary(string root,string kind,string targetId)
    {
        string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant()+"|"+kind+"|"+targetId)));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Pairing",id+".json");
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this));
        File.Move(path+".tmp",path,true);
    }
}
