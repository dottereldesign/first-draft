using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    void ApplyAppearance()
    {
        bool light=store.Data.Settings.Theme=="paper";
        var background=light?Color.FromArgb(244,243,239):Color.FromArgb(18,19,20);
        BackColor=background;web.DefaultBackgroundColor=background;
        if(IsHandleCreated){int dark=light?0:1;DwmSetWindowAttribute(Handle,20,ref dark,4);}
    }
    async Task ApplyDevices(JsonElement args)
    {
        string input=S(args,"inputId"),output=S(args,"outputId");devices=AudioEngine.Devices();
        var list=JsonSerializer.SerializeToElement(devices,Json.Options);
        bool Available(string key,string id)=>list.GetProperty(key).EnumerateArray().Any(d=>d.GetProperty("id").GetString()==id);
        if(!Available("inputs",input)||!Available("outputs",output))throw new InvalidOperationException("A selected device is unavailable. Refresh and choose an available microphone and playback device.");
        if(remoteRecordPlaying||remotePaused)SendRemoteDesktopTransport(store.Current,"stop");
        engine!.Stop();engine.Monitor=false;
        // Keep the previous engine available until both replacement endpoints and the save succeed.
        var next=new AudioEngine(input,output);
        try
        {
            await next.WaitReady();
            if(!next.InputReady||!next.OutputReady)throw new InvalidOperationException(next.Error??"The selected devices could not start. Your previous devices are still selected.");
            var settings=store.Data.Settings;var previous=(settings.InputId,settings.OutputId);
            settings.InputId=input;settings.OutputId=output;
            try{store.Save();}catch{(settings.InputId,settings.OutputId)=previous;throw;}
            var old=engine;engine=next;old.Dispose();
        }
        finally{if(!ReferenceEquals(engine,next))next.Dispose();}
    }
}
