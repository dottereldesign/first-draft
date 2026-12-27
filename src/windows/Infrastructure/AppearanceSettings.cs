namespace MusicLab;

public static class AppearanceSettings
{
    public static readonly string[] Themes=["charcoal","midnight","neon","forest","amber","paper","colony-vanguard","crimson-ace","verdant-siege","psycho-prism","celestial-wing"];
    public static readonly string[] Waveforms=["theme","solid","bars","outline"];
    public static void Save(LibraryStore store,string theme,string waveform)
    {
        if(!Themes.Contains(theme)||!Waveforms.Contains(waveform))throw new InvalidOperationException("Choose an available theme and waveform style.");
        var s=store.Data.Settings;var old=(s.Theme,s.Waveform);s.Theme=theme;s.Waveform=waveform;
        try{store.Save();}catch{(s.Theme,s.Waveform)=old;throw;}
    }
}
