namespace MusicLab;

public sealed partial class LibraryStore
{
    // Work on isolated community state. A failed disk commit leaves every live
    // profile/world reference at the previous committed version.
    public T CommitTerritories<T>(Func<T> change,bool includeCreative=false)
    {
        lock(gate)
        {
            var profiles=Data.Profiles;var world=Data.Territories;
            var writings=Data.Writings;var projects=Data.Projects;var activeProfile=Data.ActiveProfileId;var activeWriting=Data.ActiveWritingId;
            Data.Profiles=Json.Clone(profiles);Data.Territories=Json.Clone(world);
            if(includeCreative){Data.Writings=Json.Clone(writings);Data.Projects=Json.Clone(projects);}
            try {var result=change();Save();return result;}
            catch {Data.Profiles=profiles;Data.Territories=world;Data.ActiveProfileId=activeProfile;Data.ActiveWritingId=activeWriting;if(includeCreative){Data.Writings=writings;Data.Projects=projects;}throw;}
        }
    }
}
