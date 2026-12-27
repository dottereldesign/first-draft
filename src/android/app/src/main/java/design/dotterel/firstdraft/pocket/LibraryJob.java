package design.dotterel.firstdraft.pocket;

import android.app.job.*;
import android.content.*;
import android.net.*;
import org.json.JSONObject;

// Studio handles immediate sync while open. The OS can also wake a closed app
// on Wi-Fi, without starting the microphone or taking over the PC transport.
public final class LibraryJob extends JobService {
    static volatile boolean studioOpen;
    private volatile Thread task;
    static void schedule(Context context){
        JobScheduler jobs=context.getSystemService(JobScheduler.class);
        if(jobs==null||jobs.getPendingJob(4219)!=null)return;
        JobInfo job=new JobInfo.Builder(4219,new ComponentName(context,LibraryJob.class))
            .setRequiredNetwork(new NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build())
            .setPeriodic(15*60*1000L).setPersisted(true).build();
        jobs.schedule(job);
    }
    @Override public boolean onStartJob(JobParameters params){
        if(studioOpen)return false;
        task=new Thread(()->{
            try{
                SharedPreferences prefs=getSharedPreferences("pocket",MODE_PRIVATE);
                String url=prefs.getString("lastSession","");
                if(url.isEmpty())return;
                PocketLibrary db=new PocketLibrary(this,url);
                SessionClient.Manifest m=new SessionClient.Manifest(url,prefs.getString("lastAlternate",""),new JSONObject().put("targetId",db.last()));
                db.sync(m,()->studioOpen||Thread.currentThread().isInterrupted());
            }catch(Exception ignored){
                // Windows can be asleep. Keep pending files for the next attempt.
            }finally{if(task==Thread.currentThread())jobFinished(params,false);}
        },"OfflineLibraryJob");
        task.start();return true;
    }
    @Override public boolean onStopJob(JobParameters params){
        Thread running=task;task=null;if(running!=null)running.interrupt();return false;
    }
}
