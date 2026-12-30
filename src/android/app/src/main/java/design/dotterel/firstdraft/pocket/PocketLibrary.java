package design.dotterel.firstdraft.pocket;

import android.content.*;
import org.json.*;
import java.io.*;
import java.util.*;
import java.util.function.BooleanSupplier;
import java.nio.file.Files;

// One private library per pairing. File names are content hashes, so a partial
// refresh cannot overwrite audio referenced by the previous committed snapshot.
final class PocketLibrary {
    static final Object LOCK=new Object();
    static final java.util.concurrent.atomic.AtomicBoolean running=new java.util.concurrent.atomic.AtomicBoolean();
    final SharedPreferences db;
    final PocketStash stash;
    final VoiceClips voices;
    final File folder,pending;
    volatile String connectedSong="";
    private final String pairing;
    final boolean standalone;
    // Unpaired recordings belong to the first PC explicitly paired by this
    // user. Future pairings receive a separate namespace, including uploads.
    private static String pairId(String url){
        return UUID.nameUUIDFromBytes(java.net.URI.create(url).getPath().getBytes(java.nio.charset.StandardCharsets.UTF_8)).toString();
    }
    static PocketLibrary forConnection(Context context,String url)throws IOException{
        SharedPreferences prefs=context.getSharedPreferences("pocket",Context.MODE_PRIVATE);
        synchronized(LOCK){
            if(!prefs.contains("firstPocketPair")&&new PocketLibrary(context,"").songs().length()>0&&
                !prefs.edit().putString("firstPocketPair",pairId(url)).commit())
                throw new IOException("Could not save your phone pairing.");
        }
        return new PocketLibrary(context,url);
    }
    PocketLibrary(Context context,String url){
        standalone=url.isEmpty();
        String actual=pairId(url);
        pairing=standalone||actual.equals(context.getSharedPreferences("pocket",Context.MODE_PRIVATE).getString("firstPocketPair",""))?
            "on-device":actual;
        db=context.getSharedPreferences("library-"+pairing,Context.MODE_PRIVATE);
        stash=new PocketStash(context,pairing);
        folder=new File(context.getFilesDir(),"library/"+pairing);folder.mkdirs();
        voices=new VoiceClips(folder);
        pending=new File(context.getFilesDir(),"takes");
    }
    String last(){return db.getString("last","");}
    void select(String id){db.edit().putString("last",id).apply();}
    boolean ready(String id){return db.contains("song."+id);}
    private static JSONArray array(String text){
        try{return new JSONArray(text);}catch(Exception e){throw new IllegalStateException(e);}
    }
    JSONArray songs(){return array(db.getString("songs","[]"));}
    private JSONArray changes(){return array(db.getString("changes","[]"));}
    private JSONArray imports(){return array(db.getString("imports","[]"));}
    int count(){return changes().length()+stash.pending()+imports().length();}
    String importBeat(File source,String title)throws Exception{
        LocalAudio audio=LocalAudio.read(source);
        if(audio.getDuration()<1000)throw new IOException("Choose a beat longer than one second.");
        File temp=File.createTempFile("import-",".wav",folder);
        try{
            audio.saveWave(temp);
            String hash=SessionClient.sha256(temp);
            String id=UUID.randomUUID().toString().replace("-","");
            JSONObject snapshot=new JSONObject().put("takes",new JSONArray()).put("pages",new JSONArray())
                .put("name",title).put("beatGain",1).put("revision","local").put("takeRevision","local");
            JSONObject page=new JSONObject().put("targetId",id).put("title",title)
                .put("instrumentalSha256",hash).put("instrumentalBytes",temp.length())
                .put("duration",audio.frames/(double)audio.rate).put("snapshot",snapshot).put("assets",new JSONArray());
            synchronized(LOCK){
                File file=blob(hash);
                if(!file.exists()||file.length()!=temp.length())android.system.Os.rename(temp.getPath(),file.getPath());
                JSONArray songs=songs().put(new JSONObject().put("id",id).put("name",title).put("imported",true));
                if(!db.edit().putString("songs",songs.toString()).putString("song."+id,page.toString())
                    .putString("imports",imports().put(id).toString()).putString("last",id).commit())
                    throw new IOException("Couldn’t save the instrumental.");
            }
            return id;
        }finally{temp.delete();}
    }
    private boolean pushImports(SessionClient.Manifest link,BooleanSupplier paused)throws Exception{
        JSONArray todo=imports();
        boolean ready=true;
        for(int i=0;i<todo.length();i++){
            check(paused);
            String id=todo.getString(i);
            try{
                JSONObject page=raw(id);
                JSONObject ack=SessionClient.uploadBeat(link,page,blob(page.getString("instrumentalSha256")),paused);
                if(!id.equals(ack.optString("projectId"))||!page.getString("instrumentalSha256").equals(ack.optString("beatHash")))
                    throw new IOException("Waiting for instrumental confirmation.");
                synchronized(LOCK){
                    JSONArray left=imports();
                    for(int j=0;j<left.length();j++)if(id.equals(left.optString(j))){left.remove(j);break;}
                    if(!db.edit().putString("imports",left.toString()).commit())throw new IOException("Storage full");
                }
            }catch(Exception e){check(paused);ready=false;}
        }
        return ready;
    }
    boolean pinned(String id){return !db.getBoolean("skip."+id,false);}
    void pin(String id,boolean yes){db.edit().putBoolean("skip."+id,!yes).apply();}
    File blob(String hash)throws IOException{
        if(!hash.matches("[a-fA-F0-9]{64}"))throw new IOException("Invalid audio reference");
        return new File(folder,hash.toLowerCase(Locale.ROOT));
    }
    static String key(JSONObject row){return row.optString("audioId",row.optString("id"));}
    static int find(JSONArray rows,String key){
        for(int i=0;i<rows.length();i++)if(key(rows.optJSONObject(i)).equals(key))return i;
        return -1;
    }
    private static void move(JSONArray rows,int from,int to)throws JSONException{
        Object item=rows.remove(from);
        for(int i=rows.length();i>to;i--)rows.put(i,rows.get(i-1));
        rows.put(to,item);
    }
    private static String neighbor(JSONArray rows,int pos){
        return pos>=0&&pos<rows.length()?key(rows.optJSONObject(pos)):"";
    }
    private static int destination(JSONArray rows,int at,String before){
        if(before.isEmpty())return rows.length()-1;
        int target=find(rows,before);
        return target>at?target-1:target;
    }
    void edit(String song,JSONArray rows,String id,String action,String name,int position)throws Exception{
        synchronized(LOCK){
            JSONObject row=null;
            for(int i=0;i<rows.length();i++)if(id.equals(rows.getJSONObject(i).optString("id")))row=rows.getJSONObject(i);
            if(row==null)throw new IOException("Take changed");
            String audio=key(row);
            int at=find(rows,audio);
            JSONObject op=new JSONObject().put("targetId",song).put("action",action).put("audio",audio)
                .put("beatHash",raw(song).getString("instrumentalSha256"))
                .put("previous",row.optString(action.equals("assignTake")?"writingId":"name"))
                .put("name",name).put("after",neighbor(rows,at+1))
                .put("before",neighbor(rows,position>=at?position+1:position));
            JSONArray queue=changes().put(op);
            if(!db.edit().putString("changes",queue.toString()).commit())throw new IOException("Cannot save edit");
        }
    }
    private JSONObject raw(String song)throws JSONException{return new JSONObject(db.getString("song."+song,"{}"));}
    File[] queue(){
        File[] files=pending.listFiles((dir,name)->name.endsWith(".json"));
        if(files==null)return new File[0];
        Arrays.sort(files,Comparator.comparingLong(File::lastModified));return files;
    }
    static JSONObject read(File file)throws Exception{return new JSONObject(new String(Files.readAllBytes(file.toPath()),java.nio.charset.StandardCharsets.UTF_8));}
    File wav(JSONObject saved)throws Exception{
        String id=UUID.fromString(saved.getString("id")).toString();
        return new File(pending,id+".wav");
    }
    boolean owns(JSONObject saved){return pairing.equals(saved.optString("pairing",pairing));}
    String identity(){return pairing;}
    JSONObject view(String song)throws Exception{
        synchronized(LOCK){
            JSONObject page=raw(song),snapshot=page.getJSONObject("snapshot");
            JSONArray rows=snapshot.getJSONArray("takes"),assets=page.getJSONArray("assets");
            for(File meta:queue()){
                if(!meta.isFile())continue;
                JSONObject saved;
                try{saved=read(meta);}catch(Exception ignored){continue;}
                String id=saved.optString("id");
                if(!owns(saved)||!song.equals(saved.optString("targetId"))||find(rows,id)>=0||!wav(saved).isFile())continue;
                double start=saved.optDouble("start",0),duration=Math.max(0,(wav(saved).length()-44)/96000.0);
                String name="Phone · "+new java.text.SimpleDateFormat("HH:mm:ss",Locale.ROOT).format(new Date(saved.optLong("created")));
                if(saved.optBoolean("loopTake"))name+=" · Pass "+saved.optInt("pass");
                if(saved.optInt("part")>1)name+=" · Part "+saved.optInt("part");
                JSONObject row=new JSONObject().put("id",id).put("audioId",id).put("name",name).put("start",Math.max(0,start))
                    .put("writingId",saved.optString("writingId")).put("duration",duration).put("words",saved.optString("words")).put("pending",true);
                rows.put(row);move(rows,rows.length()-1,0);
                assets.put(new JSONObject().put("id",id).put("kind","take").put("local",true).put("label",name).put("duration",duration).put("start",start));
            }
            JSONArray queue=changes();
            for(int i=0;i<queue.length();i++){
                JSONObject op=queue.getJSONObject(i);
                if(!song.equals(op.optString("targetId")))continue;
                int at=find(rows,op.getString("audio"));if(at<0)continue;
                JSONObject row=rows.getJSONObject(at);
                switch(op.getString("action")){
                    case "trashTake":rows.remove(at);break;
                    case "renameTake":row.put("name",op.getString("name"));break;
                    case "assignTake":row.put("writingId",op.getString("name"));break;
                    case "moveTake":int to=destination(rows,at,op.optString("before"));if(to>=0)move(rows,at,to);break;
                }
            }
            stash.overlay(song,snapshot);
            return page;
        }
    }
    File audio(JSONObject asset)throws Exception{return asset.optBoolean("local")?wav(asset):blob(asset.getString("sha256"));}
    static boolean unavailable(JSONObject asset){
        return !asset.optBoolean("enabled",true)&&!asset.has("sha256")&&!asset.optBoolean("local");
    }
    private void check(BooleanSupplier paused)throws SessionClient.UploadPaused{
        if(paused.getAsBoolean()||Thread.currentThread().isInterrupted())throw new SessionClient.UploadPaused();
    }
    private void download(SessionClient.Manifest link,JSONObject asset,BooleanSupplier paused)throws Exception{
        check(paused);
        if(unavailable(asset))return;
        SessionClient.Asset a=new SessionClient.Asset(asset);
        File file=blob(a.sha256);
        if(file.length()==a.bytes&&a.bytes>0)return;
        // A take just sent by this phone is already here. Only reuse it if
        // the desktop is serving the exact same bytes, not an effect render.
        if(a.id.matches("[0-9a-fA-F-]{36}")){
            File source=new File(pending,a.id+".wav");
            if(source.length()==a.bytes&&a.bytes>44&&SessionClient.sha256(source).equalsIgnoreCase(a.sha256)){
                try{Files.createLink(file.toPath(),source.toPath());return;}
                catch(IOException|UnsupportedOperationException ignored){ /* normal download below */ }
            }
        }
        if(folder.getUsableSpace()<a.bytes+32000000)throw new IOException("Free space on phone");
        SessionClient.downloadAsset(link,a,file,(n,total)->{if(paused.getAsBoolean())throw new java.util.concurrent.CancellationException();});
    }
    private JSONObject pull(SessionClient.Manifest link,String song,BooleanSupplier paused)throws Exception{
        check(paused);
        JSONObject page=SessionClient.library(link,new JSONObject().put("action","offline").put("targetId",song));
        if(!song.equals(page.optString("targetId")))throw new IOException("Song unavailable");
        SessionClient.Manifest m=new SessionClient.Manifest(link.baseUrl,link.fallbackUrl,page);
        download(link,new JSONObject().put("url",m.audioUrl).put("sha256",m.sha256).put("bytes",m.bytes),paused);
        if(!m.coverUrl.isEmpty())download(link,new JSONObject().put("url",m.coverUrl).put("sha256",m.coverSha256).put("bytes",m.coverBytes),paused);
        JSONArray assets=page.getJSONArray("assets");
        for(int i=0;i<assets.length();i++)download(link,assets.getJSONObject(i),paused);
        return page;
    }
    private static boolean pendingName(JSONObject op){return op.optString("previous").startsWith("Phone · ");}
    private boolean replay(SessionClient.Manifest link,JSONObject page,JSONObject op)throws Exception{
        JSONObject snapshot=page.getJSONObject("snapshot");
        JSONArray rows=snapshot.getJSONArray("takes");
        int at=find(rows,op.getString("audio"));
        String action=op.getString("action");
        if(!op.getString("beatHash").equals(page.getString("instrumentalSha256")))return false;
        if(at<0)return action.equals("trashTake");
        JSONObject row=rows.getJSONObject(at);
        String old=row.optString(action.equals("assignTake")?"writingId":"name");
        int pos=-1;
        if(action.equals("moveTake")){
            pos=destination(rows,at,op.optString("before"));
            if(pos==at)return true;
            if(pos<0||!op.optBoolean("force")&&!neighbor(rows,at+1).equals(op.optString("after")))return false;
        }else{
            if(!action.equals("trashTake")&&old.equals(op.optString("name")))return true;
            if(!op.optBoolean("force")&&!pendingName(op)&&!old.equals(op.optString("previous")))return false;
        }
        JSONObject request=new JSONObject(op.toString()).put("offline",true).put("takeId",row.getString("id"))
            .put("takeRevision",snapshot.getString("takeRevision")).put("position",pos);
        JSONObject response=SessionClient.library(link,request);
        return response.optBoolean("ok");
    }
    String conflict(){return db.getString("conflict","");}
    void resolve(boolean phone)throws Exception{
        synchronized(LOCK){
            JSONArray q=changes();
            for(int i=0;i<q.length();i++)if(q.getJSONObject(i).toString().equals(conflict())){
                if(phone)q.getJSONObject(i).put("force",true);else q.remove(i);
                break;
            }
            db.edit().remove("conflict").putString("changes",q.toString()).commit();
        }
    }
    String summary(){
        JSONArray list=songs();int saved=0;long size=0;
        for(int i=0;i<list.length();i++)if(ready(list.optJSONObject(i).optString("id")))saved++;
        File[] files=folder.listFiles();if(files!=null)for(File file:files)size+=file.length();
        return saved+" / "+list.length()+" songs offline · "+(size/1048576)+" MB";
    }
    // Retain every reference in a committed song, including orphaned projects.
    // Never evict a song with local edits, an upload, or an open player.
    private void prune()throws Exception{
        synchronized(LOCK){
            Set<String> protect=new HashSet<>();
            JSONArray local=imports();
            for(int i=0;i<local.length();i++)protect.add(local.getString(i));
            for(File meta:queue())protect.add(read(meta).getString("targetId"));
            JSONArray ops=changes();
            for(int k=0;k<ops.length();k++)protect.add(ops.getJSONObject(k).getString("targetId"));
            Set<String> used=new HashSet<>();
            for(String entry:db.getAll().keySet()){
                if(!entry.startsWith("song."))continue;
                String song=entry.substring(5);
                if(!pinned(song)&&!song.equals(last())&&!protect.contains(song)){
                    if(!db.edit().remove(entry).commit())return;
                    continue;
                }
                JSONObject page=raw(song);
                used.add(page.getString("instrumentalSha256"));used.add(page.optString("coverSha256"));
                JSONArray assets=page.getJSONArray("assets");
                for(int i=0;i<assets.length();i++)used.add(assets.getJSONObject(i).getString("sha256"));
            }
            File[] files=folder.listFiles();
            if(files!=null)for(File f:files)if(f.getName().matches("[0-9a-f]{64}")&&!used.contains(f.getName()))f.delete();
        }
    }
    private boolean workFor(String song,JSONArray ops,Set<String> uploads){
        if(uploads.contains(song))return true;
        for(int i=0;i<ops.length();i++)if(song.equals(ops.optJSONObject(i).optString("targetId")))return true;
        return false;
    }
    String sync(SessionClient.Manifest link,BooleanSupplier paused)throws Exception{
        if(standalone)return "On this phone";
        if(!running.compareAndSet(false,true))throw new SessionClient.UploadPaused();
        try{
            check(paused);
            boolean incomplete=!pushImports(link,paused);
            JSONObject index=SessionClient.library(link,new JSONObject().put("action","catalog").put("targetId",link.targetId));
            connectedSong=index.getString("current");
            JSONArray songs=index.getJSONArray("songs");
            Set<String> known=new HashSet<>();
            for(int i=0;i<songs.length();i++)known.add(songs.getJSONObject(i).getString("id"));
            synchronized(LOCK){
            JSONArray previous=songs();
            for(int i=0;i<previous.length();i++){
                JSONObject old=previous.getJSONObject(i);
                String id=old.getString("id");
                if(!known.contains(id)&&ready(id))songs.put(old.put("orphan",true));
            }
            db.edit().putString("songs",songs.toString()).apply();
            }
            Map<String,List<File>> uploads=new HashMap<>();
            // Sync once per pairing, not once per beat. A Stash retry should
            // never hold up a take upload or mark the audio session offline.
            try{
                boolean supported=index.optBoolean("voiceStash");
                stash.sync(index.optString("stashRevision"),op->voices.send(link,op,supported),paused);
                if(supported)voices.pull(link,stash,paused);
            }catch(Exception error){
                check(paused);incomplete=true;
                PocketLog.write("stash-sync","retry "+error.getClass().getSimpleName());
            }
            for(File file:queue()){
                check(paused);
                try{
                    JSONObject saved=read(file);
                    if(!owns(saved))continue;
                    String song=saved.getString("targetId");
                    uploads.computeIfAbsent(song,k->new ArrayList<>()).add(file);
                }catch(Exception e){incomplete=true;}
            }
            for(int i=0;i<songs.length();i++){
                if(songs.getJSONObject(i).optBoolean("orphan"))continue;
                String song=songs.getJSONObject(i).getString("id");
                check(paused);
                if(!pinned(song)&&!song.equals(last())&&!workFor(song,changes(),uploads.keySet())&&!stash.needsPull(song))continue;
                try{
                    JSONObject page=pull(link,song,paused);
                    String beat=page.getString("instrumentalSha256");
                    if(ready(song)&&!beat.equals(raw(song).optString("instrumentalSha256"))&&workFor(song,changes(),uploads.keySet())){
                        incomplete=true;continue;
                    }
                    List<File> files=uploads.remove(song);
                    if(files!=null){
                        JSONArray rows=page.getJSONObject("snapshot").getJSONArray("takes");
                        for(File meta:files){
                            check(paused);
                            try{
                                JSONObject saved=read(meta);
                                if(find(rows,saved.getString("id"))>=0)continue;
                                if(!beat.equals(saved.optString("beatHash",beat))){incomplete=true;continue;}
                                File audio=wav(saved);
                                AudioCapture.repairWav(audio);
                                SessionClient.Manifest target=new SessionClient.Manifest(link.baseUrl,link.fallbackUrl,page);
                                JSONObject ack=SessionClient.uploadTake(target,saved,audio,paused,(n,total)->{});
                                if(ack.optString("takeId").isEmpty())throw new IOException("Waiting for confirmation");
                            }catch(Exception e){
                                // Retain this original, but don't strand later takes on the same song.
                                check(paused);incomplete=true;
                                PocketLog.write("take-sync","retry "+e.getClass().getSimpleName());
                            }
                        }
                        page=pull(link,song,paused);
                    }
                    commit(song,page,files);
                    stash.pulled(song);
                    JSONArray ops=changes();
                    for(int k=0;k<ops.length();k++){
                        JSONObject op=ops.getJSONObject(k);
                        if(!song.equals(op.getString("targetId")))continue;
                        check(paused);
                        if(!replay(link,page,op)){
                            db.edit().putString("conflict",op.toString()).apply();break;
                        }
                        page=pull(link,song,paused);
                        synchronized(LOCK){
                            JSONArray queue=changes();
                            for(int z=0;z<queue.length();z++)if(queue.getJSONObject(z).toString().equals(op.toString())){queue.remove(z);break;}
                            SharedPreferences.Editor editor=db.edit().putString("song."+song,page.toString()).putString("changes",queue.toString());
                            if(conflict().equals(op.toString()))editor.remove("conflict");
                            if(!editor.commit())throw new IOException("Storage full");
                        }
                    }
                }catch(Exception error){
                    check(paused);incomplete=true;
                    PocketLog.write("library-sync","retry "+error.getClass().getSimpleName());
                }
            }
            if(!incomplete)prune();
            if(!conflict().isEmpty())return "Review changes in Session";
            if(incomplete||!uploads.isEmpty()||count()>0||queue().length>0)return "Some songs pending · originals kept";
            return "Synced";
        }finally{running.set(false);}
    }
    private void commit(String song,JSONObject page,List<File> files)throws Exception{
        List<File> confirmed=new ArrayList<>();
        if(files!=null){
            JSONArray rows=page.getJSONObject("snapshot").getJSONArray("takes");
            JSONArray assets=page.getJSONArray("assets");
            for(File meta:files){
                JSONObject saved=read(meta);
                String id=saved.getString("id");
                int index=find(assets,id);
                if(index<0||find(rows,id)<0)continue;
                JSONObject asset=assets.getJSONObject(index);
                if(unavailable(asset))continue;
                // An effect preview can have a different hash. Confirm the
                // original before discarding the local outbox copy.
                String hash=asset.optString("sourceSha256");
                if(!hash.isEmpty()&&!SessionClient.sha256(wav(saved)).equalsIgnoreCase(hash))continue;
                confirmed.add(meta);
            }
        }
        synchronized(LOCK){
            String json=page.toString();
            if(!json.equals(db.getString("song."+song,""))&&!db.edit().putString("song."+song,json).commit())
                throw new IOException("Storage full");
            for(File meta:confirmed){
                JSONObject saved=read(meta);
                if(meta.delete())wav(saved).delete();
            }
        }
    }
}
