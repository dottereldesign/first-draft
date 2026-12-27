using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace MusicLab;

public static class AppLog
{
    const long MaxBytes=2*1024*1024;
    static readonly ConcurrentQueue<string> Pending=new();
    static readonly object FileGate=new();
    static int draining,initialized;
    public static string Folder { get; private set; }=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Logs");
    public static string CurrentFile=>Path.Combine(Folder,"app.log");
    public static string LastCrashFile=>Path.Combine(Folder,"last-crash.txt");

    public static void Initialize(string? testFolder=null)
    {
        if(Interlocked.Exchange(ref initialized,1)!=0)return;
        if(testFolder!=null)Folder=Path.GetFullPath(testFolder);
        Directory.CreateDirectory(Folder);
        string version=Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"unknown";
        Write("session",$"start version={version} os={Environment.OSVersion.VersionString} cpu={Environment.ProcessorCount} framework={Environment.Version}");
    }

    public static void Write(string area,string message)
    {
        string safe=message.Replace('\r',' ').Replace('\n',' ');
        Pending.Enqueue($"{DateTimeOffset.Now:O}\t{Environment.ProcessId}\t{area}\t{safe}");
        if(Pending.Count>2000)Pending.TryDequeue(out _);
        ScheduleDrain();
    }

    public static void Error(string area,Exception error)
    {
        StudioTrace.Fault(area,error);
        Write(area,$"{error.GetType().Name}: {error.Message} | {error.StackTrace}");
    }

    public static void Crash(string area,Exception error)
    {
        Error(area,error);
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(LastCrashFile,$"{DateTimeOffset.Now:O}\r\n{area}\r\n{error}",Encoding.UTF8);
        }
        catch{}
        Flush();
    }

    public static void Transfer(string area,long bytes,TimeSpan elapsed)
    {
        double seconds=Math.Max(.001,elapsed.TotalSeconds),mb=bytes/1048576d;
        Write(area,$"bytes={bytes} elapsedMs={elapsed.TotalMilliseconds:F0} rateMBps={mb/seconds:F2}");
    }

    public static void Performance(string mode,int projects,int inspirations,int cachedAudio)
    {
        try
        {
            using var process=Process.GetCurrentProcess();
            Write("performance",$"mode={mode} workingMB={process.WorkingSet64/1048576d:F1} privateMB={process.PrivateMemorySize64/1048576d:F1} managedMB={GC.GetTotalMemory(false)/1048576d:F1} handles={process.HandleCount} threads={process.Threads.Count} projects={projects} inspirations={inspirations} audioCache={cachedAudio}");
        }
        catch{}
    }

    static void ScheduleDrain()
    {
        if(Interlocked.CompareExchange(ref draining,1,0)!=0)return;
        _=Task.Run(Drain);
    }

    static void Drain()
    {
        try
        {
            var lines=new List<string>(128);while(lines.Count<512&&Pending.TryDequeue(out var line))lines.Add(line);
            if(lines.Count>0)lock(FileGate)
            {
                Directory.CreateDirectory(Folder);RotateIfNeeded();File.AppendAllLines(CurrentFile,lines,Encoding.UTF8);
            }
        }
        catch{}
        finally
        {
            Interlocked.Exchange(ref draining,0);
            if(!Pending.IsEmpty)ScheduleDrain();
        }
    }

    static void RotateIfNeeded()
    {
        if(!File.Exists(CurrentFile)||new FileInfo(CurrentFile).Length<MaxBytes)return;
        string first=CurrentFile+".1",second=CurrentFile+".2";
        if(File.Exists(second))File.Delete(second);if(File.Exists(first))File.Move(first,second);File.Move(CurrentFile,first);
    }

    public static void Flush()
    {
        var lines=new List<string>();while(Pending.TryDequeue(out var line))lines.Add(line);
        if(lines.Count==0)return;try{lock(FileGate){Directory.CreateDirectory(Folder);RotateIfNeeded();File.AppendAllLines(CurrentFile,lines,Encoding.UTF8);}}catch{}
    }
}
