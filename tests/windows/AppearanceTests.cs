namespace MusicLab;

public static class AppearanceTests
{
    public static void Run(string root,Action<bool,string> check)
    {
        var store=new LibraryStore(Path.Combine(root,"appearance"));store.Data.Settings.InputId="keep-mic";
        AppearanceSettings.Save(store,"psycho-prism","bars");var reopened=new LibraryStore(store.Root);
        check(reopened.Data.Settings.Theme=="psycho-prism"&&reopened.Data.Settings.Waveform=="bars"&&reopened.Data.Settings.InputId=="keep-mic","Gundam theme and waveform choices persist without changing audio devices");
        bool rejected=false;try{AppearanceSettings.Save(store,"invalid","bars");}catch(InvalidOperationException){rejected=true;}
        check(rejected&&store.Data.Settings.Theme=="psycho-prism","Unsupported theme requests cannot alter saved appearance");
        string db=store.PathFor("library.json");
        using(var locked=new FileStream(db,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            rejected=false;try{AppearanceSettings.Save(store,"paper","outline");}catch(IOException){rejected=true;}
            check(rejected&&store.Data.Settings.Theme=="psycho-prism"&&store.Data.Settings.Waveform=="bars","Failed appearance saves restore both in-memory choices");
        }
        var backup=Path.Combine(root,"appearance.musiclab");store.Backup(backup);AppearanceSettings.Save(store,"paper","theme");store.Restore(backup);
        check(store.Data.Settings.Theme=="psycho-prism"&&store.Data.Settings.Waveform=="bars","Portable backups retain the chosen theme and waveform style");
        check(Json.Decode<Settings>("{}").Theme=="charcoal"&&Json.Decode<Settings>("{}").Waveform=="theme","Older settings load with the familiar dark theme and default waveform");
    }
}
