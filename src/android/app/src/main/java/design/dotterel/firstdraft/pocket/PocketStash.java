package design.dotterel.firstdraft.pocket;

import android.content.Context;
import android.content.SharedPreferences;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.UUID;
import java.util.function.BooleanSupplier;
import java.util.function.LongSupplier;

// A confirmed collection plus a durable ordered outbox, scoped to the
// existing Windows pairing. No audio, project paths or pairing secrets here.
final class PocketStash {
    private static final Object lock=new Object();
    static final long UNDO_MS=7500;
    private final SharedPreferences store;
    private final LongSupplier clock;
    interface Exchange { JSONObject send(JSONObject operation)throws Exception; }
    PocketStash(Context context,String pairing){
        this(context,pairing,System::currentTimeMillis);
    }
    PocketStash(Context context,String pairing,LongSupplier clock){
        this.clock=clock;
        store=context.getSharedPreferences("stash-"+pairing,Context.MODE_PRIVATE);
    }
    static String key(){return UUID.randomUUID().toString().replace("-","");}
    long serial(){return store.getLong("serial",0);}
    int pending(){return store.getInt("pending",0);}
    int count(){return store.getInt("count",0);}
    String revision(){return store.getString("revision","");}
    boolean needsReview(){return store.getBoolean("review",false);}
    private JSONArray read(String name)throws JSONException{return new JSONArray(store.getString(name,"[]"));}
    private static String normal(String s){return s.trim().replaceAll("\\s+"," ").toLowerCase(Locale.ROOT);}
    private static int index(JSONArray array,String id)throws JSONException{
        for(int i=0;i<array.length();i++)if(array.getJSONObject(i).getString("id").equals(id))return i;
        return -1;
    }
    static JSONObject operation(String action)throws JSONException{
        return new JSONObject().put("action",action).put("id",key());
    }
    static JSONObject passage(String text,JSONArray counts,String title,String writing,String song,String target,double bpm)throws JSONException{
        return operation("save").put("text",text).put("syllables",counts).put("title",title).put("writingId",writing)
            .put("song",song).put("targetId",target).put("bpm",bpm).put("pinned",false);
    }
    static JSONObject placement(JSONObject entry,JSONObject page,String song,int line)throws JSONException{
        String[] words=page.optString("text").split("\n",-1);
        if(line<0||line>=words.length)throw new JSONException("Select a line again");
        JSONArray lines=page.optJSONArray("lines");
        JSONObject anchor=lines==null?null:lines.optJSONObject(line);
        return operation("insert").put("entryId",entry.getString("id")).put("writingId",page.getString("id"))
            .put("targetId",song).put("line",line).put("anchorId",anchor==null?"":anchor.optString("id"))
            .put("anchor",words[line]).put("passage",entry);
    }
    private JSONArray visible(JSONArray base,JSONArray queue)throws JSONException{
        List<JSONObject> rows=new ArrayList<>();
        for(int i=0;i<base.length();i++)rows.add(new JSONObject(base.getJSONObject(i).toString()));
        for(int i=0;i<queue.length();i++){
            JSONObject op=queue.getJSONObject(i);
            String action=op.getString("action");
            if(action.equals("insert"))continue;
            if(action.equals("save")){
                String value=normal(op.getString("text"));
                JSONObject found=null;
                for(JSONObject item:rows)if(normal(item.getString("text")).equals(value)){found=item;break;}
                if(found!=null)rows.remove(found);
                JSONObject entry=found==null?new JSONObject(op.toString()):found;
                if(op.has("voice")){
                    JSONArray voices=entry.optJSONArray("voices"),merged=new JSONArray().put(op.getJSONObject("voice"));
                    for(int k=0;voices!=null&&k<voices.length();k++)
                        if(!op.getString("id").equals(voices.getJSONObject(k).getString("id")))merged.put(voices.getJSONObject(k));
                    entry.put("voices",merged);entry.remove("voice");
                }
                rows.add(0,entry);
            }else{
                String id=op.getString("entryId");
                for(int k=0;k<rows.size();k++){
                    JSONObject item=rows.get(k);
                    if(!id.equals(item.getString("id")))continue;
                    if(action.equals("remove"))rows.remove(k);
                    else if(action.equals("pin"))item.put("pinned",op.getBoolean("pinned"));
                    break;
                }
            }
        }
        rows.sort((a,b)->Boolean.compare(b.optBoolean("pinned"),a.optBoolean("pinned")));
        return new JSONArray(rows);
    }
    JSONArray entries()throws JSONException{
        synchronized(lock){return visible(read("entries"),read("outbox"));}
    }
    private void commit(JSONArray queue,JSONObject response,boolean review)throws Exception{
        JSONArray base=response==null?read("entries"):response.getJSONArray("entries");
        SharedPreferences.Editor edit=store.edit().putString("outbox",queue.toString())
            .putLong("serial",serial()+1).putInt("pending",queue.length()).putInt("count",visible(base,queue).length())
            .putBoolean("review",review);
        if(response!=null)edit.putString("entries",base.toString()).putString("revision",response.getString("revision"));
        if(!edit.commit())throw new IOException("Could not save Stash on this phone");
    }
    void enqueue(JSONObject op)throws Exception{
        synchronized(lock){
            if(op.getString("action").equals("save")&&(op.getString("text").isBlank()||op.getString("text").length()>500000))
                throw new IOException("Choose a shorter, non-empty passage");
            // Undo is local, even on a fast network. A send never races a
            // cancellation because the short grace period is persisted too.
            op.put("until",clock.getAsLong()+UNDO_MS);
            JSONArray queue=read("outbox").put(op);
            commit(queue,null,needsReview());
        }
    }
    boolean undo(String id)throws Exception{
        synchronized(lock){
            JSONArray q=read("outbox");
            JSONObject last=q.optJSONObject(q.length()-1);
            if(last==null||!id.equals(last.optString("id"))||last.optLong("until")<=clock.getAsLong())return false;
            q.remove(q.length()-1);
            commit(q,null,needsReview());return true;
        }
    }
    void dismissReview()throws Exception{
        synchronized(lock){commit(read("outbox"),null,false);}
    }

    // The UI overlays pending inserts without mutating the confirmed version.
    // Stable IDs match the IDs Windows creates, so a second offline insert can
    // use the first one as its anchor.
    static boolean place(JSONObject page,JSONObject op)throws JSONException{
        String[] source=page.optString("text").split("\n",-1);
        JSONArray lines=page.optJSONArray("lines");if(lines==null)lines=new JSONArray();
        int at=op.getInt("line");String anchor=op.optString("anchorId");
        if(!anchor.isEmpty())at=-1;
        for(int i=0;i<lines.length();i++){
            JSONObject meta=lines.optJSONObject(i);if(meta==null)continue;
            String id=meta.optString("id");
            if(id.equals(op.getString("id")+"_0"))return true;
            if(!anchor.isEmpty()&&anchor.equals(id))at=i;
        }
        if(at<0||at>=source.length||!source[at].equals(op.getString("anchor")))return false;
        JSONObject entry=op.getJSONObject("passage");
        String[] added=entry.getString("text").split("\n",-1);
        JSONArray counts=entry.optJSONArray("syllables");
        JSONObject old=lines.optJSONObject(at);
        JSONArray alts=old==null?null:old.optJSONArray("alternatives");
        boolean empty=source[at].isBlank()&&(alts==null||alts.length()==0);
        ArrayList<String> words=new ArrayList<>();JSONArray meta=new JSONArray();
        for(int i=0;i<source.length;i++){
            if(i!=at||!empty){words.add(source[i]);meta.put(lines.optJSONObject(i)==null?new JSONObject():lines.optJSONObject(i));}
            if(i==at)for(int j=0;j<added.length;j++){
                words.add(added[j]);
                meta.put(new JSONObject().put("id",op.getString("id")+"_"+j)
                    .put("syllables",counts==null?null:counts.opt(j)));
            }
        }
        page.put("text",String.join("\n",words)).put("lines",meta);
        return true;
    }
    void overlay(String song,JSONObject snapshot)throws JSONException{
        synchronized(lock){
            if(pending()==0)return;
            JSONArray q=read("outbox"),pages=snapshot.optJSONArray("pages");
            if(pages==null)return;
            StringBuilder revision=new StringBuilder(snapshot.optString("revision"));
            for(int i=0;i<q.length();i++){
                JSONObject op=q.getJSONObject(i);
                if(!"insert".equals(op.optString("action"))||!song.equals(op.optString("targetId")))continue;
                int at=index(pages,op.getString("writingId"));
                if(at>=0&&place(pages.getJSONObject(at),op))revision.append('-').append(op.getString("id"));
            }
            snapshot.put("revision",revision.toString());
        }
    }
    void pulled(String song)throws Exception{
        if(pending()==0)return;
        synchronized(lock){
            JSONArray q=read("outbox");int before=q.length();
            for(int i=q.length()-1;i>=0;i--){
                JSONObject op=q.getJSONObject(i);
                if(op.optBoolean("confirmed")&&song.equals(op.optString("targetId")))q.remove(i);
            }
            if(before!=q.length())commit(q,null,needsReview());
        }
    }
    boolean needsPull(String song)throws JSONException{
        if(pending()==0)return false;
        synchronized(lock){
            JSONArray q=read("outbox");
            for(int i=0;i<q.length();i++){
                JSONObject op=q.getJSONObject(i);
                if(op.optBoolean("confirmed")&&song.equals(op.optString("targetId")))return true;
            }
            return false;
        }
    }
    // Never hold lock during I/O. Re-read the outbox before committing an
    // acknowledgement to retain new ideas typed while a request was in flight.
    void sync(String remote,Exchange exchange,BooleanSupplier paused)throws Exception{
        if(remote.isEmpty())return; // An older host can still sync songs.
        boolean fetched=false;
        while(!paused.getAsBoolean()){
            JSONObject op=null;
            synchronized(lock){
                JSONArray q=read("outbox");
                for(int i=0;i<q.length();i++)if(!q.getJSONObject(i).optBoolean("confirmed")){
                    op=q.getJSONObject(i);break;
                }
            }
            if(op==null||op.optLong("until")>clock.getAsLong())break;
            JSONObject wire=new JSONObject(op.toString());wire.remove("passage");wire.remove("until");
            JSONObject reply=exchange.send(wire);
            if(reply.optBoolean("retry"))break;
            synchronized(lock){
                JSONArray q=read("outbox");int at=index(q,op.getString("id"));
                if(at<0)continue;
                if("insert".equals(op.getString("action"))){
                    if(reply.optBoolean("conflict")){
                        // Keep the passage available, even if it disappeared
                        // from Windows while the phone was offline.
                        q.remove(at);
                        JSONObject saved=op.getJSONObject("passage"),current=reply.optJSONObject("stash");
                        JSONArray base=current==null?read("entries"):current.getJSONArray("entries");
                        JSONArray available=visible(base,q);
                        String text=normal(saved.getString("text"));
                        boolean exists=false;
                        for(int i=0;i<available.length();i++){
                            if(normal(available.getJSONObject(i).getString("text")).equals(text)){exists=true;break;}
                        }
                        if(!exists)
                            q.put(passage(saved.getString("text"),saved.optJSONArray("syllables"),saved.optString("title"),
                                saved.optString("writingId"),saved.optString("song"),saved.optString("targetId"),saved.optDouble("bpm",0)));
                        commit(q,current,true);
                        if(current!=null)fetched=true;
                    }else if(reply.optBoolean("ok")){
                        q.getJSONObject(at).put("confirmed",true);commit(q,null,needsReview());
                    }else throw new IOException("Waiting for Windows to confirm the insert");
                }else{
                    String canonical=reply.getString("entryId");
                    q.remove(at);
                    if("save".equals(op.getString("action"))&&!canonical.equals(op.getString("id")))
                        for(int i=0;i<q.length();i++){
                            JSONObject next=q.getJSONObject(i);
                            if(op.getString("id").equals(next.optString("entryId")))next.put("entryId",canonical);
                        }
                    commit(q,reply,needsReview());fetched=true;
                }
            }
        }
        if(!fetched&&!paused.getAsBoolean()&&!remote.equals(revision())){
            JSONObject state=exchange.send(operation("list"));
            synchronized(lock){commit(read("outbox"),state,needsReview());}
        }
    }
}
