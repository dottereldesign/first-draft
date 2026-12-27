package design.dotterel.firstdraft.pocket;

import android.content.Context;
import org.json.*;
import java.io.IOException;

final class OfflineStashTest {
    private static void require(boolean ok,String message){if(!ok)throw new AssertionError(message);}
    static void check(Context context)throws Exception{
        String key="test-"+PocketStash.key();
        long[] now={1000};
        try{
            PocketStash db=new PocketStash(context,key,()->now[0]);
            JSONObject idea=PocketStash.passage("First line\nNext line",new JSONArray().put(5).put(6),
                "Verse","source","Other beat","other",69);
            db.enqueue(idea);
            PocketStash reopened=new PocketStash(context,key,()->now[0]);
            require(reopened.count()==1&&reopened.pending()==1,"An offline passage must survive closing");
            JSONObject entry=reopened.entries().getJSONObject(0);
            JSONObject page=new JSONObject().put("id","page").put("text","Before\n\nAfter")
                .put("lines",new JSONArray().put(new JSONObject().put("id","before")).put(new JSONObject().put("id","gap"))
                    .put(new JSONObject().put("id","after").put("alternatives",new JSONArray().put("other"))));
            JSONObject insert=PocketStash.placement(entry,page,"target",1);
            db.enqueue(insert);
            JSONObject snapshot=new JSONObject().put("pages",new JSONArray().put(page));
            reopened.overlay("target",snapshot);
            require(page.getString("text").equals("Before\nFirst line\nNext line\nAfter")&&
                page.getJSONArray("lines").getJSONObject(2).getInt("syllables")==6&&
                page.getJSONArray("lines").getJSONObject(3).has("alternatives"),"Fill a blank and preserve line metadata");
            require(PocketStash.place(page,insert)&&page.optString("text").split("\n").length==4,"No double overlay");
            require(db.undo(insert.getString("id"))&&db.pending()==1,"Undo removes only the unsent insertion");
            JSONObject pin=PocketStash.operation("pin").put("entryId",idea.getString("id")).put("pinned",true);
            db.enqueue(pin);
            require(reopened.entries().getJSONObject(0).getBoolean("pinned"),"Offline pin overlay");
            db.sync("empty",op->{
                require(op.getString("action").equals("list"),"Keep Undo local before sync");
                return new JSONObject().put("revision","empty").put("entries",new JSONArray());
            },()->false);
            now[0]+=PocketStash.UNDO_MS+1;
            try{db.sync("empty",op->{throw new IOException("Disconnected");},()->false);}catch(IOException expected){}
            require(reopened.pending()==2,"Retain changed entries on network loss");
            String canonical=PocketStash.key();
            db.sync("empty",op->{
                String action=op.getString("action");
                if(action.equals("pin"))require(op.getString("entryId").equals(canonical),"Follow desktop deduplication");
                JSONObject item=new JSONObject(entry.toString()).put("id",canonical).put("pinned",action.equals("pin"));
                return new JSONObject().put("entryId",canonical).put("revision",action).put("entries",new JSONArray().put(item));
            },()->false);
            require(db.pending()==0&&reopened.entries().getJSONObject(0).getBoolean("pinned"),"Windows confirmation");
            JSONObject put=PocketStash.placement(reopened.entries().getJSONObject(0),page,"target",0);
            db.enqueue(put);now[0]+=PocketStash.UNDO_MS+1;
            db.sync("pin",op->new JSONObject().put("retry",true),()->false);
            require(db.pending()==1,"A busy desktop must retry later");
            db.sync("pin",op->new JSONObject().put("conflict",true),()->false);
            require(db.needsReview()&&db.pending()==0&&db.count()==1,"A changed anchor leaves the saved original available");
            db.dismissReview();
            JSONObject put2=PocketStash.placement(reopened.entries().getJSONObject(0),page,"target",1);
            db.enqueue(put2);now[0]+=PocketStash.UNDO_MS+1;
            db.sync("pin",op->new JSONObject().put("ok",true),()->false);
            db.sync("pin",op->{throw new AssertionError("Already confirmed");},()->false);
            require(db.needsPull("target")&&!db.needsPull("unrelated"),"Refresh the edited song even when it isn't pinned");
            db.pulled("target");require(db.pending()==0&&!db.needsReview(),"Retire the overlay after the song is downloaded");
            JSONObject lost=PocketStash.placement(reopened.entries().getJSONObject(0),page,"target",0);
            db.enqueue(lost);now[0]+=PocketStash.UNDO_MS+1;
            db.sync("removed",op->{
                if(op.getString("action").equals("insert"))return new JSONObject().put("conflict",true)
                    .put("stash",new JSONObject().put("revision","removed").put("entries",new JSONArray()));
                require(op.getString("action").equals("save")&&op.getString("text").equals(entry.getString("text"))&&
                    op.getDouble("bpm")==69,"Restore a copy when Windows also removed the source entry");
                return new JSONObject().put("entryId",op.getString("id")).put("revision","rescued").put("entries",new JSONArray().put(op));
            },()->false);
            require(db.needsReview()&&db.count()==1&&db.pending()==0&&db.revision().equals("rescued"),"An unplaceable passage is rescued");
            db.dismissReview();
            db.sync("pc-edit",op->new JSONObject().put("revision","pc-edit").put("entries",new JSONArray()),()->false);
            require(reopened.count()==0,"A Windows removal propagates to the phone");
        }finally{context.deleteSharedPreferences("stash-"+key);}
    }
}
