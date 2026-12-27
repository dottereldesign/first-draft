namespace MusicLab;

public sealed partial class LibraryStore
{
    public void DeleteInspiration(InspirationSong song)
    {
        if(!Data.Inspirations.Remove(song))return;try{Save();}catch{Data.Inspirations.Add(song);throw;}
        try{var folder=PathFor($"inspo/{song.Id}");if(Directory.Exists(folder))Directory.Delete(folder,true);}catch{}
    }
}
