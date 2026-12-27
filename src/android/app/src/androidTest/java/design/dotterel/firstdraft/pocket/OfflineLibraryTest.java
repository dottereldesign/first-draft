package design.dotterel.firstdraft.pocket;

import android.content.Context;
import org.json.JSONArray;
import org.json.JSONObject;

// Exercises the persisted overlay without network calls or a real pairing.
final class OfflineLibraryTest {
    static void check(Context context)throws Exception{
        String url="http://localhost/test-offline/";
        PocketLibrary db=new PocketLibrary(context,url);
        String song="test-offline";
        try{
            JSONArray rows=new JSONArray();
            for(int i=0;i<3;i++)rows.put(new JSONObject().put("id","take"+i)
                .put("audioId","audio"+i).put("name","Take "+i));
            JSONObject page=new JSONObject().put("snapshot",new JSONObject().put("takes",rows))
                .put("assets",new JSONArray()).put("instrumentalSha256","test");
            db.db.edit().clear().putString("song."+song,page.toString()).commit();
            db.select(song);
            db.edit(song,rows,"take0","moveTake","",2);
            db.edit(song,rows,"take1","renameTake","Second",-1);
            db.edit(song,rows,"take0","assignTake","Hook",-1);
            db.edit(song,rows,"take2","trashTake","",-1);
            PocketLibrary reopened=new PocketLibrary(context,url);
            JSONArray local=reopened.view(reopened.last()).getJSONObject("snapshot").getJSONArray("takes");
            if(reopened.count()!=4||local.length()!=2||!"Second".equals(local.getJSONObject(0).getString("name"))
                ||!"Hook".equals(local.getJSONObject(1).getString("writingId")))
                throw new AssertionError("Offline changes must survive reopening the library");
        }finally{db.db.edit().clear().commit();}
    }
}
