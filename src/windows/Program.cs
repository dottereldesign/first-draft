namespace MusicLab;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if(args.Contains("--self-test"))
        {
#if FIRST_DRAFT_DISTRIBUTION
            // An unsupported test command must never fall through to the user's library.
            Environment.ExitCode=2;
#else
            SelfTest.Run(args);
#endif
            return;
        }
        AppLog.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException+=(_,e)=>
        {
            AppLog.Crash("ui-thread",e.Exception);
            MessageBox.Show("First Draft hit an interface error, but your saved library is safe.\n\n"+e.Exception.Message+"\n\nLog: "+AppLog.LastCrashFile,"First Draft recovered",MessageBoxButtons.OK,MessageBoxIcon.Error);
        };
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>AppLog.Crash("unhandled",e.ExceptionObject as Exception??new Exception(e.ExceptionObject?.ToString()??"Unknown fatal error"));
        TaskScheduler.UnobservedTaskException+=(_,e)=>{AppLog.Error("background-task",e.Exception);e.SetObserved();};
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","Library");
        int ri=Array.IndexOf(args,"--library");if(ri>=0 && ri+1<args.Length)root=args[ri+1];
        // Keep the legacy identity and data paths: both app names share one library.
        // Explicit library roots are used by isolated development and QA sessions, so
        // give each one its own mutex without weakening the normal single-app guard.
        string mutexName="Local\\MusicLabPersonal";
        if(ri>=0)
        {
            byte[] hash=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(root).ToUpperInvariant()));
            mutexName+="-"+Convert.ToHexString(hash)[..16];
        }
        using var mutex=new Mutex(true,mutexName,out bool first);
        if(!first){MessageBox.Show("First Draft is already open. Find it on your taskbar.","First Draft");return;}
        if(args.Contains("--community-contract"))
        {
            if(ri<0)throw new InvalidOperationException("Choose a separate --library directory for the offline contract runner.");
            CommunityContractRunner.Run(root);return;
        }
        try
        {
            NAudio.MediaFoundation.MediaFoundationApi.Startup();
            var store=new LibraryStore(root);
            AppLog.Write("library",$"opened projects={store.Data.Projects.Count} inspirations={store.Data.Inspirations.Count} writings={store.Data.Writings.Count}");
            int bi=Array.IndexOf(args,"--import");
            if(bi>=0 && bi+1<args.Length && File.Exists(args[bi+1]))
            {
                string name=Path.GetFileNameWithoutExtension(args[bi+1]);
                if(!store.Data.Projects.Any(p=>p.Name==name))store.Import(args[bi+1]);
            }
            Application.Run(new MainWindow(store,args.Contains("--pair-studio")));
        }
        catch(Exception e)
        {
            var log=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MusicLab","last-error.txt");
            AppLog.Crash("application",e);
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);File.WriteAllText(log,e.ToString());
            MessageBox.Show("First Draft could not open. Your library has not been reset.\n\n"+e.Message+"\n\nDetails: "+log,"First Draft",MessageBoxButtons.OK,MessageBoxIcon.Error);
        }
        finally{AppLog.Write("session","stop");AppLog.Flush();}
    }
}
