using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    // Runs on the same serial command queue as desktop saves. Stash-only
    // changes never rebuild a mix or navigate away from an active editor.
    async Task<object> SyncPhoneStash(JsonElement args)
    {
        var op=Json.Decode<StashAction>(args.GetRawText());
        if(op.Action=="list")return store.StashSnapshot();
        if(op.Action=="voice"&&remoteStudio!=null)
        {
            var clip=store.FindVoice(op.VoiceId);
            string path=store.PathFor(LibraryStore.VoicePath(clip.Id));
            return new{url=remoteStudio.AddReviewAsset("voice-"+clip.Id,path),bytes=new FileInfo(path).Length,
                sha256=RemoteStudioServer.MediaHash(path)};
        }
        if(closing||engine?.IsRecording==true||ending)return new{retry=true};
        if(op.Action!="insert")
        {
            var before=store.Data.Stash.Revision;
            var result=store.ChangeStash(op,true);
            if(before!=store.Data.Stash.Revision)
                Post(new{type="stashChanged",revision=store.Data.Stash.Revision,count=store.Data.Stash.Entries.Count});
            return result;
        }
        if(store.StashApplied(op.Id)!=null)return new{ok=true};
        if(store.Data.Writings.Find(w=>w.Id==op.WritingId)?.Lines.Any(l=>l.Id==op.Id+"_0")==true)
            return new{ok=true};
        var edit=store.PlanStashInsert(op);
        // A phone can have both an old target line and a passage which has
        // since been removed here. Return the current book so its offline
        // copy can be rescued before retiring the failed placement.
        if(edit==null)return new{conflict=true,stash=store.StashSnapshot()};
        if(ready&&web.CoreWebView2!=null&&mode is "record" or "write")
        {
            // Hand the insertion to the active editor in one JS task before
            // committing. An unsaved local draft defers the operation, leaving
            // the phone's durable queue intact. Never wait for a WebView
            // autosave here as it needs this same command queue.
            var payload=Json.Encode(new{id=edit.Next.Id,original=edit.Original.Text,
                text=edit.Next.Text,lines=edit.Next.Lines,at=edit.At,count=edit.Count,filledBlank=edit.FilledBlank});
            var accepted=await web.CoreWebView2.ExecuteScriptAsync("window.lyricStash?.acceptPhone("+payload+")");
            if(accepted!="true")return new{retry=true};
        }
        store.CommitStashInsert(op,edit);
        if(ready&&!closing)PushState();
        return new{ok=true};
    }
}
