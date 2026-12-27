using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    TerritoryService? territoryService;
    void EnsureTerritories()
    {
        // Google sign-in still uses the local profile service. No world server is started.
        territoryService ??= new TerritoryService(store, new TerritoryCatalog(
            Path.Combine(AppContext.BaseDirectory,"assets","territories","christchurch.geojson")));
    }
    Task<T> TerritoryCommand<T>(TerritoryService service,Func<T> work)
    {
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(closing){completion.SetException(new InvalidOperationException("The Windows host is closing."));return completion.Task;}
        BeginInvoke((Action)(async()=>{await commands.WaitAsync();try{if(closing||!ReferenceEquals(service,territoryService))throw new InvalidOperationException("This world has closed. Reconnect to Windows.");completion.SetResult(work());}catch(Exception e){completion.SetException(e);}finally{commands.Release();}}));return completion.Task;
    }
    void StopTerritories(){territoryService?.Dispose();territoryService=null;}
}
