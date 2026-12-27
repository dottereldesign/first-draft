using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    readonly Dictionary<string,(string UploadId,string ProfileId)> originalTransfers=[];
    object DraftHandoff(Session s,JsonElement a)
    {
        var u=Upload(s,a);if(u.Captured==null||u.EntryRoute!="practice"||!File.Exists(Partial(u))||new FileInfo(Partial(u)).Length!=u.Bytes)throw new InvalidOperationException("Finish uploading this owned private practice take before copying it to another device.");
        string id="private-original-"+Random();originalTransfers[id]=(u.Id,s.ProfileId);
        if(originalTransfers.Count>100){var first=originalTransfers.Keys.First();originalTransfers.Remove(first);revoke(first);}
        return new{uploadId=u.Id,url=publishPrivate(id,Partial(u)),bytes=u.Bytes,sha256=u.Sha256,description="Exact captured original. A conflicting phone file is kept, never replaced silently."};
    }
}
