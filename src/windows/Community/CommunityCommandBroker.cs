using System.Text.Json;
namespace MusicLab;

// Transport boundary shared by the offline contract runner and a future service.
// Persistence and contest rules remain authoritative inside TerritoryService.
public sealed class CommunityCommandBroker(TerritoryService service)
{
    readonly SemaphoreSlim commands=new(1);
    public async Task<JsonElement> Invoke(JsonElement request)
    {
        if(request.ValueKind!=JsonValueKind.Object||!request.TryGetProperty("action",out var action)||action.ValueKind!=JsonValueKind.String)throw new InvalidDataException("An action is required.");
        if(action.GetString() is "profileArchive" or "promotionArchive")
        {
            TerritoryService.ExportJob export;await commands.WaitAsync();try{export=action.GetString()=="promotionArchive"?service.PreparePromotion(request):service.PrepareExport(request);}finally{commands.Release();}
            var path=await service.BuildExport(export);await commands.WaitAsync();try{return JsonSerializer.SerializeToElement(service.CompleteExport(export,path));}finally{commands.Release();}
        }
        if(action.GetString() is "relayPreview" or "publishRelay")
        {
            TerritoryService.RelayJob relay;await commands.WaitAsync();try{relay=service.PrepareRelay(request);}finally{commands.Release();}
            await service.RenderRelay(relay);await commands.WaitAsync();try{return JsonSerializer.SerializeToElement(action.GetString()=="publishRelay"?service.CompleteRelayPublication(relay):service.CompleteRelay(relay));}finally{commands.Release();}
        }
        TerritoryService.RenderRequest? render=null;
        bool isRender=action.GetString() is "previewRecording" or "publishRecording";
        await commands.WaitAsync();
        try{if(!isRender)return JsonSerializer.SerializeToElement(service.Dispatch(request));render=service.PrepareRender(request);}
        finally{commands.Release();}
        if(render!=null)await service.RenderAsync(render);
        await commands.WaitAsync();
        try{return JsonSerializer.SerializeToElement(service.CompleteRender(request,render));}
        finally{commands.Release();}
    }
}

public static class CommunityContractRunner
{
    public static void Run(string root)
    {
        // JSONL is local process I/O. It does not expose the paired desktop HTTP
        // server, open a listener, enable payments or choose a hosting vendor.
        NAudio.MediaFoundation.MediaFoundationApi.Startup();
        var store=new LibraryStore(root);using var service=new TerritoryService(store,new TerritoryCatalog(Path.Combine(AppContext.BaseDirectory,"assets/territories/christchurch.geojson")));
        var broker=new CommunityCommandBroker(service);using var input=new StreamReader(Console.OpenStandardInput());using var output=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};string? line;
        while((line=input.ReadLine())!=null)
        {
            try{if(line.Length>400000)throw new InvalidDataException("Command exceeds the local 400 KB request limit.");using var request=JsonDocument.Parse(line);var result=broker.Invoke(request.RootElement).GetAwaiter().GetResult();output.WriteLine(JsonSerializer.Serialize(new{result}));}
            catch(Exception e)when(e is InvalidDataException or InvalidOperationException or UnauthorizedAccessException or JsonException or ArgumentException){output.WriteLine(JsonSerializer.Serialize(new{error=e.Message}));}
        }
    }
}
