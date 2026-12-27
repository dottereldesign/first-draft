using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MusicLab;

public sealed partial class TerritoryService : IDisposable
{
    public sealed record RenderRequest(JsonElement Request,TerritoryUpload Upload,string Fingerprint);
    sealed record Rendered(string Original,string Mix,double Duration,string MixHash,string LowData);
    readonly SemaphoreSlim renderQueue=new(4),renderWorker=new(1);
    readonly CancellationTokenSource renderCancellation=new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Rendered> renderCache=new();
    readonly string renderRoot=Path.Combine(Path.GetTempPath(),"FirstDraft","explore-render",Guid.NewGuid().ToString("N"));
    Rendered? preparedAudio;

    static string Fingerprint(TerritoryUpload u)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json.Encode(u))));
    public RenderRequest? PrepareRender(JsonElement request)
    {
        renderCancellation.Token.ThrowIfCancellationRequested();
        var s=Authenticate(S(request,"token"));var a=request.GetProperty("args");
        if(World.Recordings.Any(r=>r.Id==S(a,"uploadId")&&r.ProfileId==s.ProfileId))
        {
            if(S(request,"action")=="publishRecording")return null;
            throw new InvalidOperationException("That recording has already been published.");
        }
        var u=Upload(s,a);
        if(u.Captured==null)throw new InvalidOperationException("Finish uploading the recording first.");
        return new(request.Clone(),Json.Clone(u),Fingerprint(u));
    }
    public async Task RenderAsync(RenderRequest job)
    {
        var ct=renderCancellation.Token;
        if(!renderQueue.Wait(0))throw new InvalidOperationException("The host is preparing other voices. Your recording is saved; try again shortly.");
        try
        {
            await renderWorker.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                if(renderCache.ContainsKey(job.Fingerprint))return;
                var rendered=await Task.Run(()=>
                {
                    string folder=Path.Combine(renderRoot,job.Fingerprint);Directory.CreateDirectory(folder);
                    string original=Path.Combine(folder,"original.wav"),mix=Path.Combine(folder,"mix.wav"),beat=Path.Combine(folder,"beat.wav");
                    string source=Partial(job.Upload);
                    if(!File.Exists(source)||new FileInfo(source).Length!=job.Upload.Bytes)throw new InvalidOperationException("The recording is still uploading. Retry preview.");
                    File.Copy(source,original,true);
                    using(var file=File.OpenRead(original))if(!Convert.ToHexString(SHA256.HashData(file)).Equals(job.Upload.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("The recording failed its audio integrity check.");
                    File.Copy(store.PathFor(TerritoryAudio.Get(job.Upload.BeatId).File),beat,true);
                    ct.ThrowIfCancellationRequested();
                    double duration=TerritoryAudio.Render(store,job.Upload,original,mix,beat,ct);
                    ct.ThrowIfCancellationRequested();string lowData=LowDataVariant(mix);using var renderedFile=File.OpenRead(mix);return new Rendered(original,mix,duration,Convert.ToHexString(SHA256.HashData(renderedFile)).ToLowerInvariant(),lowData);
                },ct).ConfigureAwait(false);
                renderCache[job.Fingerprint]=rendered;
            }
            finally{renderWorker.Release();}
        }
        finally{renderQueue.Release();}
    }
    // Called briefly on the serialized command thread, after the worker finishes.
    public object CompleteRender(JsonElement request,RenderRequest? job)
    {
        renderCancellation.Token.ThrowIfCancellationRequested();
        if(job!=null)
        {
            var s=Authenticate(S(request,"token"));var a=request.GetProperty("args");
            if(World.Recordings.Any(r=>r.Id==job.Upload.Id&&r.ProfileId==s.ProfileId)&&S(request,"action")=="publishRecording")return DispatchSimple(request);
            if(Fingerprint(Upload(s,a))!=job.Fingerprint)throw new InvalidOperationException("This draft changed while preparing audio. Retry preview.");
            lock(renderCache)preparedAudio=renderCache.GetValueOrDefault(job.Fingerprint)??throw new InvalidOperationException("The audio job is not ready.");
        }
        try{return DispatchSimple(request);}finally{preparedAudio=null;}
    }
    public object Dispatch(JsonElement request)
    {
        if(S(request,"action") is "profileArchive" or "promotionArchive"){var export=S(request,"action")=="promotionArchive"?PreparePromotion(request):PrepareExport(request);var path=BuildExport(export).GetAwaiter().GetResult();return CompleteExport(export,path);}
        if(S(request,"action") is "relayPreview" or "publishRelay"){var relay=PrepareRelay(request);RenderRelay(relay).GetAwaiter().GetResult();return S(request,"action")=="publishRelay"?CompleteRelayPublication(relay):CompleteRelay(relay);}
        if(S(request,"action") is not ("previewRecording" or "publishRecording"))return DispatchSimple(request);
        var job=PrepareRender(request);if(job!=null)RenderAsync(job).GetAwaiter().GetResult();return CompleteRender(request,job);
    }
    public void Dispose()
    {
        renderCancellation.Cancel();
        _=Task.Run(async()=>{await renderWorker.WaitAsync();try{if(Directory.Exists(renderRoot))Directory.Delete(renderRoot,true);}catch(IOException){}finally{renderWorker.Release();}});
    }
}
