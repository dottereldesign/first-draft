using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
namespace MusicLab;
public sealed partial class TerritoryService
{
    public sealed record ExportJob(string Token,string ProfileId,string Metadata,(string Name,string Path,string Hash)[] Files,string Id,string PromotionId="");
    readonly Dictionary<string,(string ProfileId,string Path,DateTime Expires)> exportMedia=[];
    public ExportJob PrepareExport(JsonElement request)
    {
        string token=S(request,"token");var s=Authenticate(token);var files=new List<(string Name,string Path,string Hash)>();
        Limit("profile-export:"+s.ProfileId,3,TimeSpan.FromHours(1));
        foreach(var r in World.Recordings.Where(r=>r.ProfileId==s.ProfileId)){files.Add(("recordings/"+r.Id+"-original.wav",store.PathFor(r.OriginalFile),r.Sha256));files.Add(("recordings/"+r.Id+"-mix.wav",store.PathFor(r.MixFile),r.MixSha256));}
        foreach(var u in World.Uploads.Where(u=>u.ProfileId==s.ProfileId&&u.Captured!=null)){string path=Partial(u);if(File.Exists(path)&&new FileInfo(path).Length==u.Bytes)files.Add(("drafts/"+u.Id+"-original.wav",path,u.Sha256));}
        foreach(var stem in Experience.Stems.Where(x=>x.ProfileId==s.ProfileId))files.Add(("contributed-verses/"+stem.Id+".wav",store.PathFor(stem.File),stem.Sha256));
        if(files.Any(f=>!File.Exists(f.Path)))throw new InvalidOperationException("An owned audio file is missing. Export profile JSON now and recover the missing original before building the audio archive.");
        if(files.Sum(f=>new FileInfo(f.Path).Length)>200_000_000)throw new InvalidOperationException("This local export exceeds 200 MB. Export originals individually or use the Windows library backup.");
        string metadata=JsonSerializer.Serialize(ExportProfile(s),new JsonSerializerOptions{WriteIndented=true});if(metadata.Length>5_000_000)throw new InvalidOperationException("This profile needs the full Windows backup export because its metadata exceeds this archive's limit.");return new(token,s.ProfileId,metadata,files.ToArray(),"private-export-"+Random());
    }
    public async Task<string> BuildExport(ExportJob job)
    {
        var ct=renderCancellation.Token;if(!renderQueue.Wait(0))throw new InvalidOperationException("The host is busy. Retry the export shortly.");
        try{await renderWorker.WaitAsync(ct);try{return await Task.Run(()=>{
            string folder=Path.Combine(renderRoot,"exports");Directory.CreateDirectory(folder);string path=Path.Combine(folder,job.Id+".zip");
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
                using(var writer=new StreamWriter(zip.CreateEntry(job.PromotionId.Length>0?"credits.json":"profile.json").Open()))writer.Write(job.Metadata);
                foreach(var f in job.Files){ct.ThrowIfCancellationRequested();using var input=File.OpenRead(f.Path);if(f.Hash.Length>0&&!Convert.ToHexString(SHA256.HashData(input)).Equals(f.Hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("An original failed its integrity check; the export was not issued.");input.Position=0;if(job.PromotionId.Length>0){var audio=AudioData.Load(f.Path);int frames=(int)(Math.Min(15,audio.Duration)*24000);var samples=new float[frames];for(int n=0;n<frames;n++){double value=0;for(int c=0;c<audio.Channels;c++)value+=audio.At(n/24000.0,c)/audio.Channels;double fade=Math.Clamp((frames-1-n)/240.0,0,1);samples[n]=(float)(Math.Clamp(value,-.95,.95)*fade);}string clip=Path.Combine(folder,job.Id+".wav");TerritoryAudio.Write(clip,new(samples,24000,1));try{using var output=zip.CreateEntry(f.Name,CompressionLevel.NoCompression).Open();using var source=File.OpenRead(clip);source.CopyTo(output);}finally{File.Delete(clip);}}else{using var output=zip.CreateEntry(f.Name,CompressionLevel.NoCompression).Open();input.CopyTo(output);}}
                using var note=new StreamWriter(zip.CreateEntry("READ-ME.txt").Open());note.Write(job.PromotionId.Length>0?"First Draft credited promotional excerpt. Permission was checked at export; already exported copies cannot be recalled. No vote totals or current champion status are promised.":"First Draft local profile export. Includes this profile's host-owned originals, mixes and contributed verses at export time. Phone-only drafts must be exported from that phone. Other people's projects, credentials and exact location fixes are excluded. Keep this archive private.");
            }return path;
        },ct);}finally{renderWorker.Release();}}catch{TryDeleteExport(Path.Combine(renderRoot,"exports",job.Id+".zip"));throw;}finally{renderQueue.Release();}
    }
    public object CompleteExport(ExportJob job,string path)
    {
        try {
            renderCancellation.Token.ThrowIfCancellationRequested();var s=Authenticate(job.Token);if(s.ProfileId!=job.ProfileId)throw new UnauthorizedAccessException("The export account changed.");
            if(job.PromotionId.Length>0&&!CanPromote(job.PromotionId))throw new UnauthorizedAccessException("Excerpt permission changed during export; no archive was issued.");
            var expiry=Now.AddMinutes(10);using var stream=File.OpenRead(path);if(stream.Length>210_000_000)throw new InvalidDataException("This archive exceeds the portable export limit. Use the Windows library backup.");
            string hash=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(),url=publishPrivate(job.Id,path);exportMedia[job.Id]=(s.ProfileId,path,expiry);if(job.PromotionId.Length>0)exportPromotionIds[job.Id]=job.PromotionId;return new{archiveId=job.Id,url,bytes=stream.Length,sha256=hash,expires=expiry};
        } catch {revoke(job.Id);exportMedia.Remove(job.Id);TryDeleteExport(path);throw;}
    }
    static void TryDeleteExport(string path){try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}
    public string ExportPath(string token,string id)
    {
        var s=Authenticate(token);if(exportPromotionIds.TryGetValue(id,out var promotion)&&!CanPromote(promotion))throw new UnauthorizedAccessException("Excerpt permission was revoked.");if(!exportMedia.TryGetValue(id,out var export)||export.ProfileId!=s.ProfileId||export.Expires<=Now)throw new UnauthorizedAccessException("This private export expired or belongs to another profile.");return export.Path;
    }
}
