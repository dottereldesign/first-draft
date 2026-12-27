using System.Text.Json;
namespace MusicLab;

public sealed partial class TerritoryService
{
    object DeletionPreview(Session s) => new
    {
        username = Profile(s).Username,
        recordings = World.Recordings.Count(r => r.ProfileId == s.ProfileId),
        writings = store.Data.Writings.Count(w => w.OwnerProfileId == s.ProfileId),
        workspaces = Experience.Items.Count(i => i.OwnerId == s.ProfileId),
        leadsCrew = Membership(s.ProfileId)?.Leader == true,
        explanation = "Remove your identity, home, Google link, community recordings, votes, profile-owned lyrics and workspaces from this local world. Other people's projects and their captured lyric snapshots stay intact. Transfer or disband a crew you lead first. A nameless internal record preserves references in other people's reports. Separate exported and migration backups may retain older data; they cannot be recalled from this screen."
    };
    object DeleteProfile(Session s, JsonElement a)
    {
        var profile = Profile(s);
        if (S(a,"confirm") != "DELETE " + profile.Username || !B(a,"understandBackups")) throw new InvalidOperationException("Type DELETE followed by your username and acknowledge the separate backup copies.");
        if (Membership(s.ProfileId)?.Leader == true) throw new InvalidOperationException("Transfer leadership or disband your crew before deleting your profile.");
        var recordings = World.Recordings.Where(r => r.ProfileId == s.ProfileId).ToArray();
        var ids = recordings.Select(r => r.Id).ToHashSet(); var areas = recordings.Select(r => r.TerritoryId).Concat(World.Votes.Where(v=>v.ProfileId==s.ProfileId).Select(v=>v.TerritoryId)).Distinct().ToArray();
        var files = recordings.SelectMany(r => new[]{r.OriginalFile,r.MixFile,r.LowDataFile}.Where(f=>f.Length>0)).Concat(profile.AvatarFile.Length>0?[profile.AvatarFile]:Array.Empty<string>()).ToList();
        files.AddRange(Experience.Items.Where(i=>i.OwnerId==s.ProfileId&&i.PublishedFile.Length>0).Select(i=>i.PublishedFile));
        var affectedRelays=Experience.Stems.Where(x=>x.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==x.ItemId&&i.OwnerId==s.ProfileId)).Select(x=>x.ItemId).Distinct().ToArray();
        files.AddRange(Experience.Stems.Where(x=>affectedRelays.Contains(x.ItemId)&&(x.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==x.ItemId&&i.OwnerId==s.ProfileId))).Select(x=>x.File));
        Experience.RemixPermissions.RemoveAll(p=>p.OwnerId==s.ProfileId||p.RecipientId==s.ProfileId);
        Experience.Stems.RemoveAll(x=>x.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==x.ItemId&&i.OwnerId==s.ProfileId));foreach(var i in Experience.Items.Where(i=>affectedRelays.Contains(i.Id)))i.Revision++;
        var uploadIds=World.Uploads.Where(u=>u.ProfileId==s.ProfileId).Select(u=>u.Id).ToArray();
        files.AddRange(uploadIds.SelectMany(id=>new[]{"territories/uploads/"+id+".wav","territories/device-drafts/"+id+".wav"}));
        files.AddRange(ids.Select(id=>"territories/device-drafts/"+id+".wav"));
        var reportIds=World.Reports.Where(r=>ids.Contains(r.RecordingId)).Select(r=>r.Id).ToHashSet();
        World.Reports.RemoveAll(r=>reportIds.Contains(r.Id));
        Experience.Appeals.RemoveAll(x=>x.ProfileId==s.ProfileId||reportIds.Contains(x.ReportId));
        World.Votes.RemoveAll(v=>v.ProfileId==s.ProfileId||ids.Contains(v.RecordingId));
        World.Crowns.RemoveAll(c=>ids.Contains(c.RecordingId));World.Recordings.RemoveAll(r=>ids.Contains(r.Id));World.Uploads.RemoveAll(u=>u.ProfileId==s.ProfileId);
        World.Blocks.RemoveAll(b=>b.ProfileId==s.ProfileId||b.BlockedProfileId==s.ProfileId);World.Devices.RemoveAll(d=>d.ProfileId==s.ProfileId);
        World.Invites.RemoveAll(i=>i.SenderId==s.ProfileId||i.RecipientId==s.ProfileId);foreach(var m in World.Memberships.Where(m=>m.ProfileId==s.ProfileId&&m.Left==null))m.Left=Now;
        Experience.PromotionConsents.RemoveAll(c=>c.ProfileId==s.ProfileId||ids.Contains(c.RecordingId));
        Experience.Nominations.RemoveAll(n=>n.ProfileId==s.ProfileId);Experience.Corrections.RemoveAll(c=>c.ProfileId==s.ProfileId);foreach(var l in Experience.Listings){if(l.OwnerId==s.ProfileId||l.Artists.Contains(s.ProfileId)||l.Tracks.Any(ids.Contains)){l.Status="removed";l.Description="Removed by profile deletion";l.Contact="";l.Artists.Remove(s.ProfileId);l.Approvals.Remove(s.ProfileId);l.Tracks.RemoveAll(ids.Contains);}}
        Experience.Queues.RemoveAll(q=>q.ProfileId==s.ProfileId);foreach(var q in Experience.Queues){q.Tracks.RemoveAll(ids.Contains);if(ids.Contains(q.Current)){q.Current="";q.Position=0;}q.Revision++;}
        Experience.Links.RemoveAll(l=>l.OwnerId==s.ProfileId||l.RecipientId==s.ProfileId);Experience.Referrals.RemoveAll(r=>r.ProfileId==s.ProfileId||r.ReferrerId==s.ProfileId);Experience.Notices.RemoveAll(n=>n.ProfileId==s.ProfileId);Experience.Exposures.RemoveAll(e=>e.ProfileId==s.ProfileId||ids.Contains(e.RecordingId));Experience.Credits.RemoveAll(c=>c.ProfileId==s.ProfileId||ids.Contains(c.RecordingId));foreach(var season in Experience.Seasons)foreach(var row in season.Rows.Where(r=>ids.Contains(r.RecordingId))){row.Artist="Deleted artist";row.RecordingId="";}
        Experience.Preferences.RemoveAll(p=>p.ProfileId==s.ProfileId);foreach(var p in Experience.Preferences){p.Artists.Remove(s.ProfileId);if(ids.Contains(p.LastRecordingId)){p.LastRecordingId="";p.LastPosition=0;}}
        Experience.GuestPasses.RemoveAll(p=>p.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==p.ItemId&&i.OwnerId==s.ProfileId));Experience.BeatVotes.RemoveAll(v=>v.ProfileId==s.ProfileId||Experience.Items.Any(i=>i.Id==v.ItemId&&i.OwnerId==s.ProfileId));Experience.Listens.RemoveAll(l=>l.ProfileId==s.ProfileId||ids.Contains(l.RecordingId));Experience.Audit.RemoveAll(x=>x.ActorId==s.ProfileId);
        Experience.LastFounderSeat=Math.Max(Experience.LastFounderSeat,Experience.Grants.Select(g=>g.Seat).DefaultIfEmpty(0).Max());Experience.Grants.RemoveAll(g=>g.ProfileId==s.ProfileId);
        var itemIds=Experience.Items.Where(i=>i.OwnerId==s.ProfileId).Select(i=>i.Id).ToHashSet();Experience.Rematches.RemoveAll(r=>r.SenderId==s.ProfileId||r.RecipientId==s.ProfileId||itemIds.Contains(r.ItemId));Experience.Items.RemoveAll(i=>itemIds.Contains(i.Id));
        foreach(var item in Experience.Items){item.Participants.Remove(s.ProfileId);if(ids.Contains(item.RecordingId))item.RecordingId="";}
        Experience.Agreements.RemoveAll(a=>a.ProfileId==s.ProfileId||itemIds.Contains(a.ItemId));
        var writings=store.Data.Writings.Where(w=>w.OwnerProfileId==s.ProfileId).Select(w=>w.Id).ToHashSet();store.Data.Writings.RemoveAll(w=>writings.Contains(w.Id));
        foreach(var project in store.Data.Projects){if(project.WritingId!=null&&writings.Contains(project.WritingId))project.WritingId=null;foreach(var take in project.Takes){if(take.WritingId!=null&&writings.Contains(take.WritingId))take.WritingId=null;if(take.AssignedWritingId!=null&&writings.Contains(take.AssignedWritingId))take.AssignedWritingId=null;if(take.DraftWritingId!=null&&writings.Contains(take.DraftWritingId))take.DraftWritingId=null;}}
        if(store.Data.ActiveWritingId!=null&&writings.Contains(store.Data.ActiveWritingId))store.Data.ActiveWritingId=null;
        if(store.Data.ActiveProfileId==s.ProfileId)store.Data.ActiveProfileId=null;
        profile.Username="deleted_"+profile.Id[..24];profile.DisplayName="Deleted artist";profile.PasswordHash="";profile.PasswordSalt="";profile.GoogleSubject="";profile.HomeCountry="";profile.HomeCity="";profile.HomeTerritoryId="";profile.HomeClaimed=null;profile.ExploreOnboarded=false;profile.AvatarFile="";profile.Deleted=true;
        foreach(var area in areas)Recount(area);
        Experience.ErasureFiles.AddRange(files.Where(f=>!Experience.ErasureFiles.Contains(f)));AfterCommit(()=>
        {
            foreach(var item in affectedRelays)InvalidateRelay(item);foreach(var r in recordings){revoke("recording-"+r.Id);revoke("recordinglow-"+r.Id);if(previewIds.Remove(r.Id,out var preview))revoke(preview);}revoke("avatar-"+s.ProfileId);
            foreach(var pair in sessions.Where(x=>x.Value.ProfileId==s.ProfileId).ToArray()){presences.Remove(pair.Value.Id);sessions.Remove(pair.Key);}
            foreach(var key in pendingActions.Where(x=>x.Value.ProfileId==s.ProfileId||ids.Contains(x.Value.RecordingId)).Select(x=>x.Key).ToArray())pendingActions.Remove(key);
            PurgeErasedFiles();Prune();
        });
        return new { ok=true, deleted=true, deviceDrafts=uploadIds.Concat(ids).Distinct().ToArray(), backupNote="Identity is removed from the current world. Locked-file cleanup retries when the world next opens; its rolling backup is redacted during cleanup. Separate exported and migration backups cannot be recalled here." };
    }
    void PurgeErasedFiles()
    {
        var retained=World.Recordings.SelectMany(r=>new[]{r.OriginalFile,r.MixFile,r.LowDataFile}.Where(f=>f.Length>0)).Concat(Experience.Stems.Select(s=>s.File)).Concat(Experience.Items.Select(i=>i.PublishedFile)).Concat(store.Data.Profiles.Select(p=>p.AvatarFile)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var file in Experience.ErasureFiles.ToArray())
        {
            try { if(!retained.Contains(file))File.Delete(store.PathFor(file));Experience.ErasureFiles.Remove(file); }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        // A second atomic save replaces the rolling backup with the already-redacted
        // committed world. Externally exported / migration copies remain explicit.
        store.Save();
    }
}
