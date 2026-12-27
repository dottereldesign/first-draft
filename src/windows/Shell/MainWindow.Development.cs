namespace MusicLab;

public sealed partial class MainWindow
{
    string InterfaceDirectory()
    {
#if DEBUG
        var source = Environment.GetEnvironmentVariable("FIRST_DRAFT_UI");
        if (!string.IsNullOrEmpty(source) && File.Exists(Path.Combine(source, "index.html")))
        {
            var debounce = new System.Windows.Forms.Timer { Interval = 500 };
            var watcher = new FileSystemWatcher(source)
            {
                IncludeSubdirectories = true,
                SynchronizingObject = this,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName
            };
            void Changed(object sender, FileSystemEventArgs args)
            {
                if (closing) return;
                debounce.Stop();
                debounce.Start();
            }
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Renamed += Changed;
            watcher.Deleted += Changed;
            debounce.Tick += async (_, _) =>
            {
                if (!ready || closing || engine?.IsRecording == true || engine?.IsPlaying == true || !commands.Wait(0)) return;
                debounce.Stop();
                try
                {
                    await SaveOpenDraft();
                    if (!closing) web.Reload();
                }
                catch (Exception error) { AppLog.Error("interface-reload", error); }
                finally { commands.Release(); }
            };
            FormClosed += (_, _) =>
            {
                watcher.Dispose();
                debounce.Dispose();
                var name = Environment.GetEnvironmentVariable("FIRST_DRAFT_CLOSE_EVENT");
                if (name != null && EventWaitHandle.TryOpenExisting(name, out var signal))
                {
                    using (signal) signal.Set();
                }
            };
            watcher.EnableRaisingEvents = true;
            return source;
        }
#endif
        return Path.Combine(AppContext.BaseDirectory, "ui");
    }
}
