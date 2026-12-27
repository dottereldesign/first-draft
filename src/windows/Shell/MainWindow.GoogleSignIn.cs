using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    CancellationTokenSource? googleSignIn;
    async Task HandleGoogleSignInMessage(JsonElement incoming)
    {
        string id=S(incoming,"id");
        if(S(incoming,"command")=="profileGoogleCancel"){googleSignIn?.Cancel();Post(new{type="result",id});return;}
        if(googleSignIn!=null){Post(new{type="error",id,message="Finish or cancel the current Google sign-in first."});return;}
        using var cancellation=new CancellationTokenSource();googleSignIn=cancellation;
        try
        {
            var settings=GoogleSignInSettings.Load();settings.Client("windows");
            string linkToken="";TerritoryService service;
            await commands.WaitAsync();try{if(closing||engine?.IsRecording==true)throw new InvalidOperationException("Finish recording before signing in.");EnsureTerritories();service=territoryService!;if(S(incoming,"command")=="profileGoogleLink"){if(string.IsNullOrEmpty(store.Data.ActiveProfileId))throw new InvalidOperationException("Sign into your existing profile before linking Google.");linkToken=service.DesktopSession(store.Data.ActiveProfileId);}}finally{commands.Release();}
            var start=JsonSerializer.SerializeToElement(await TerritoryCommand(service,()=>service.BeginGoogle(JsonSerializer.SerializeToElement(new{platform="windows",link=linkToken.Length>0}),linkToken,settings)));
            string nonce=start.GetProperty("nonce").GetString()!;
            string idToken=await GoogleDesktopSignIn.Run(nonce,settings,cancellation.Token);
            var args=JsonSerializer.SerializeToElement(new{nonce,idToken});
            var attempt=await TerritoryCommand(service,()=>service.ConsumeGoogle(args));
            var identity=await GoogleTokenVerifier.Verify(idToken,attempt.Audience,attempt.Nonce);
            cancellation.Token.ThrowIfCancellationRequested();
            var result=await TerritoryCommand(service,()=>{
                var signed=JsonSerializer.SerializeToElement(service.CompleteGoogle(attempt,identity));
                store.Data.ActiveProfileId=signed.GetProperty("profileId").GetString();store.Save();PushState();return ActiveProfileState();
            });
            Post(new{type="result",id,result});
        }
        catch(OperationCanceledException){Post(new{type="error",id,message="Google sign-in cancelled or timed out. Your local profile is still available."});}
        catch(Exception e){Post(new{type="error",id,message=e.Message});}
        finally{googleSignIn=null;}
    }
}
