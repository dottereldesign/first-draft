using System.Diagnostics;
using System.Text;

namespace MusicLab;

// Processes are isolated from capture. Callers publish results only after checking
// the original source revision on the UI thread; cancellation never commits work.
public sealed class AudioJobs : IDisposable
{
    CancellationTokenSource? active;
    public bool Running=>active!=null;
    public void Cancel()=>active?.Cancel();
    public async Task<string> Run(string executable,IEnumerable<string> arguments,string directory,CancellationToken token=default)
    {
        if(active!=null)throw new InvalidOperationException("Wait for the current audio task or cancel it.");
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(token);cancel.CancelAfter(TimeSpan.FromMinutes(10));active=cancel;
        try
        {
            var info=new ProcessStartInfo(executable){WorkingDirectory=directory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var argument in arguments)info.ArgumentList.Add(argument);
            using var process=Process.Start(info)??throw new IOException("Could not start the local audio engine.");
            using var registration=cancel.Token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
            async Task<string> Drain(StreamReader reader){var tail=new StringBuilder();var block=new char[2048];int n;while((n=await reader.ReadAsync(block.AsMemory(),cancel.Token))>0){tail.Append(block,0,n);if(tail.Length>8192)tail.Remove(0,tail.Length-8192);}return tail.ToString();}
            var output=Drain(process.StandardOutput);var error=Drain(process.StandardError);
            try{await process.WaitForExitAsync(cancel.Token);}
            catch{try{await process.WaitForExitAsync();await Task.WhenAll(output,error);}catch(OperationCanceledException){}throw;}
            var logs=await Task.WhenAll(output,error);
            cancel.Token.ThrowIfCancellationRequested();if(process.ExitCode!=0)throw new IOException("The local audio engine failed: "+logs[1]);return logs[0];
        }
        finally{active=null;}
    }
    public void Dispose()=>Cancel();
}
