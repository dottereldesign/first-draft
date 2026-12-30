package design.dotterel.firstdraft.pocket;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;

import android.os.Binder;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.util.Log;
import org.json.JSONObject;
import org.json.JSONArray;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.ByteArrayOutputStream;
import java.nio.charset.StandardCharsets;
import java.util.UUID;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
public final class StudioService extends Service {
    interface Listener { void changed(Snapshot snapshot); void updateReady(File apk); }
    static final class Snapshot {
        final String status, title, lyrics, performer, coverPath, route,recordingMode,aecStatus;
        final String updateVersion;final boolean latestAvailable,latestEffectAvailable;
        final int progress, positionMs, durationMs, pending, takeMode;
        final String[] mixerLabels;final boolean[] mixerMuted,mixerSolo;
        final double bpm;final double[] takeStarts,takeDurations;
        final boolean ready, playing, recording, updateAvailable, desktopOnline,latestCleanAvailable,latestUseClean;
        final int cleanQuality;final double cleanReductionDb,echoDelayMs;
        Snapshot(String status, String title, String lyrics,String performer,String coverPath,String route,String recordingMode,String aecStatus, String updateVersion, int progress, int positionMs, int durationMs, int pending,int takeMode,String[] mixerLabels,boolean[] mixerMuted,boolean[] mixerSolo,double bpm,double[] takeStarts,double[] takeDurations, boolean ready, boolean playing, boolean recording, boolean updateAvailable,boolean desktopOnline,boolean latestCleanAvailable,boolean latestUseClean,int cleanQuality,double cleanReductionDb,double echoDelayMs,boolean latestAvailable,boolean latestEffectAvailable) {
            this.status=status;this.title=title;this.lyrics=lyrics;this.performer=performer;this.coverPath=coverPath;this.route=route;this.recordingMode=recordingMode;this.aecStatus=aecStatus;this.updateVersion=updateVersion;this.progress=progress;this.positionMs=positionMs;this.durationMs=durationMs;this.pending=pending;this.takeMode=takeMode;this.mixerLabels=mixerLabels;this.mixerMuted=mixerMuted;this.mixerSolo=mixerSolo;this.ready=ready;this.playing=playing;this.recording=recording;this.updateAvailable=updateAvailable;this.desktopOnline=desktopOnline;this.latestCleanAvailable=latestCleanAvailable;this.latestUseClean=latestUseClean;this.cleanQuality=cleanQuality;this.cleanReductionDb=cleanReductionDb;this.echoDelayMs=echoDelayMs;
            this.latestAvailable=latestAvailable;this.latestEffectAvailable=latestEffectAvailable;this.bpm=bpm;this.takeStarts=takeStarts;this.takeDurations=takeDurations;
        }
    }
    final class LocalBinder extends Binder { StudioService service() { return StudioService.this; } }
    private final LocalBinder binder = new LocalBinder();
    private final ExecutorService network = Executors.newSingleThreadExecutor();
    private final ExecutorService controls = Executors.newSingleThreadExecutor();
    private final Handler main = new Handler(Looper.getMainLooper());
    private Listener listener;
    private StudioOutput player,voicePlayer;
    private Runnable voiceDone;
    private int voiceRequest;
    void stopVoice(){
        voiceRequest++;
        if(voicePlayer!=null){voicePlayer.release();voicePlayer=null;}
        if(voiceDone!=null){Runnable done=voiceDone;voiceDone=null;done.run();}
    }
    private void playVoice(java.util.concurrent.Callable<LocalAudio> load,Runnable done){
        stopVoice();
        if(localRecording){done.run();return;}
        voiceDone=done;
        int version=voiceRequest;
        recordingIO.execute(()->{
            try{
                LocalAudio audio=load.call();
                main.post(()->{
                    if(destroyed||localRecording||version!=voiceRequest)return;
                    voicePlayer=new StudioOutput(audio,error->{
                        if(version!=voiceRequest)return;
                        stopVoice();if(!error.isEmpty())update(error,-1);
                    });
                    voicePlayer.start();
                });
            }catch(Exception error){
                main.post(()->{if(version==voiceRequest){stopVoice();update("Voice unavailable · sync with Studio and try again.",-1);}});
            }
        });
    }
    void hearVoice(String id,Runnable done){
        PocketLibrary db=library;
        playVoice(()->LocalAudio.read(db.voices.file(id)),done);
    }
    LocalAudio voiceSource(JSONObject row){
        TrackPlayer source=libraryTakes.get(PocketLibrary.key(row));
        return source==null?null:source.player;
    }
    double voiceStart(JSONObject row){
        TrackPlayer source=libraryTakes.get(PocketLibrary.key(row));
        return source==null?0:source.asset.sourceOffset+Math.max(0,-source.asset.start);
    }
    void previewVoice(LocalAudio audio,double start,double length,Runnable done){
        playVoice(()->VoiceClips.slice(audio,start,length),done);
    }
    void saveVoice(JSONObject op,LocalAudio source,JSONObject row,double start,double length,java.util.function.Consumer<String> result){
        PocketLibrary db=library;
        recordingIO.execute(()->{
            try{
                db.voices.prepare(op,source,row,start,length);
                db.stash.enqueue(op);
                main.post(()->{if(!destroyed){stashEdited(false);result.accept("");}});
            }catch(Exception error){main.post(()->{if(!destroyed)result.accept(message(error));});}
        });
    }
    private LocalAudio latestPlayer;
    private RouteTiming activeRoute;
    private boolean calibrating;
    private volatile boolean localRecording;
    private final ExecutorService recordingIO=Executors.newSingleThreadExecutor();
    RecordingJournal recordings;
    volatile boolean saving;
    private long activeFrom,activeTo;
    private LoopClock loopClock;
    private String loopLabel="",recordingWarning="";
    private void recoverRecordings(){
        File[] previous=recordings.oversized();
        if(previous.length==0&&recordings.entries(true).length==0)return;
        saving=true;
        recordingIO.execute(()->{
            boolean failed=false;
            for(File original:previous)try{recordings.adopt(original);}catch(Exception e){failed=true;}
            for(File meta:recordings.entries(true))try{recordings.publish(meta);}catch(Exception e){failed=true;}
            boolean retry=failed;
            main.post(()->{
                saving=false;if(destroyed)return;
                pendingCount=pendingFiles().length;
                if(available())loadLocal(currentSong(),false);
                status=retry?"Free storage and reopen Pocket to finish saving. Original kept.":"Recovered your recording";
                retryPending();emit();
            });
        });
    }
    private double reviewEnd;
    private String timingResult="";
    private int timingRevision;
    private final Runnable stopCalibration=()->{if(calibrating)toggleRecord();};

    private final List<TrackPlayer> trackPlayers=new ArrayList<>();
    private AudioCapture capture;
    private volatile SessionClient.Manifest manifest;
    private PowerManager.WakeLock wakeLock;
    private String status="Scan the QR code shown in Studio.", title="First Draft Pocket", lyrics="", sessionUrl="";
    private String performer="Guest",coverPath="",clientId="";
    private String recordingMode="speaker_clean";
    private boolean latestEffectAvailable,sharedRefreshInFlight;
    private int takeMode;
    private double activePressedAt,activePreRoll;
    private double latestPressedAt,latestPreRoll;
    private boolean beatMuted,beatSolo,latestMuted,latestSolo;
    private float beatGain=1f;
    private int progress=-1;
    private File activeTake, activeMeta;
    private File latestOriginalFile,latestCleanFile;
    private String latestTakeId="";
    private boolean latestUseClean;private int cleanQuality;private double cleanReductionDb,echoDelayMs;
    private final Set<String> uploadsInFlight=Collections.synchronizedSet(new HashSet<>());
    private final Map<String,Integer> retryAttempts=Collections.synchronizedMap(new HashMap<>());
    private boolean retryScheduled;
    private boolean transportPollInFlight;
    private long lastDesktopTransportRevision;
    private long lastDesktopContact;
    private int controlFailures,pairGeneration;
    private volatile boolean destroyed;
    private SessionClient.Manifest updateManifest;private long nextUpdateCheck;private boolean updateCheckInFlight;
    private String desktopInstance="";
    private boolean desktopOnline;
    private String lastNotificationText="";
    private boolean lastNotificationOngoing;
    @Override public void onCreate() {
        super.onCreate();
        LibraryJob.studioOpen=true;
        PocketLog.initialize(this);
        createChannel(); foregroundMode(false);
        PowerManager manager=(PowerManager)getSystemService(POWER_SERVICE);wakeLock=manager.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK,"FirstDraft:Pocket");
        wakeLock.setReferenceCounted(false);
        recordings=new RecordingJournal(getFilesDir());recoverRecordings();
        capture=new AudioCapture(message->main.post(()->{
            if(destroyed||!capture.isCapturing())return;
            recordingWarning=message;
            toggleRecord();
        }));
        performer=getSharedPreferences("pocket",MODE_PRIVATE).getString("performer","Guest");recordingMode=getSharedPreferences("pocket",MODE_PRIVATE).getString("recordingMode","speaker_clean");clientId=getSharedPreferences("pocket",MODE_PRIVATE).getString("clientId","");if(clientId.isBlank()){clientId=UUID.randomUUID().toString();getSharedPreferences("pocket",MODE_PRIVATE).edit().putString("clientId",clientId).apply();}
        pendingCount=pendingFiles().length;main.post(tick);String previous=getSharedPreferences("pocket",MODE_PRIVATE).getString("lastSession","");if(previous.isBlank()){PocketLibrary local=new PocketLibrary(this,"");if(local.ready(local.last())){library=local;loadLocal(local.last(),true);}}else main.postDelayed(()->{if(pairGeneration==0){PocketLog.write("auto-reconnect","trying previous session");restore(previous);}},900);
    }
    @Override public IBinder onBind(Intent intent) { return binder; }
    @Override public int onStartCommand(Intent intent,int flags,int startId) { return START_STICKY; }
    void setListener(Listener value) { listener=value; emit(); }
    // The saved address belongs to Windows. Only its current project changes.
    private void followDesktop(SessionClient.Manifest source,String targetId){
        if(library!=null){
            if(source!=manifest||localRecording)return;
            markDesktopOnline();
            if(!targetId.equals(previousDesktop)){previousDesktop=targetId;localChoice=false;nextCatalog=0;}
            if(!localChoice&&!localRecording&&!player.isPlaying()&&library.ready(targetId)&&!targetId.equals(currentSong())&&!choosing){
                choosing=true;loadLocal(targetId,true);main.postDelayed(()->choosing=false,2500);
            }
            return;
        }
        if(manifest!=source||!source.kind.equals("record")||targetId.isEmpty()||source.targetId.equals(targetId))return;
        if(capture!=null&&capture.isCapturing()){
            status="Finish this take to switch songs. It stays with "+title;
            return;
        }
        // Invalidate delayed network replies before fetching the next beat.
        manifest=null;studioConnected=false;takes=new org.json.JSONArray();takeRevision="";
        releasePlayers();
        title="Loading Studio…";
        lyrics=activePage=selectedWriting=coverPath="";
        book=new org.json.JSONArray();
        bookRevision="switch-"+pairGeneration;
        desktopOnline=false;
        pair(sessionUrl);
    }
    boolean importing;
    void importBeat(android.net.Uri uri){
        if(localRecording||saving||importing||uri==null)return;
        String previous=getSharedPreferences("pocket",MODE_PRIVATE).getString("lastSession","");
        if(library==null)library=new PocketLibrary(this,previous);
        PocketLibrary db=library;
        importing=true;pairGeneration++;captureGeneration++;
        sessionUrl=previous;
        status="Importing audio…";progress=-1;emit();
        recordingIO.execute(()->{
            File temp=null;
            try{
                String name="Phone instrumental";
                String field=android.provider.OpenableColumns.DISPLAY_NAME;
                try(android.database.Cursor cursor=getContentResolver().query(uri,new String[]{field},null,null,null)){
                    if(cursor!=null&&cursor.moveToFirst()&&!cursor.isNull(0))name=cursor.getString(0);
                }
                name=name.replaceFirst("\\.[^.]+$","").replaceAll("[\\p{Cntrl}]"," ").trim();
                if(name.isEmpty())name="Phone instrumental";
                if(name.length()>120)name=name.substring(0,120);
                temp=File.createTempFile("beat-",".audio",getCacheDir());
                try(java.io.InputStream in=getContentResolver().openInputStream(uri);FileOutputStream out=new FileOutputStream(temp)){
                    if(in==null)throw new java.io.IOException("Could not open this file.");
                    long total=0;byte[] buffer=new byte[128*1024];
                    for(int n;(n=in.read(buffer))>=0;){
                        total+=n;
                        if(total>512_000_044L||temp.getUsableSpace()<32_000_000L)throw new java.io.IOException("Choose a smaller file or free some space.");
                        out.write(buffer,0,n);
                    }
                }
                String id=db.importBeat(temp,name);
                main.post(()->{
                    importing=false;
                    if(destroyed||library!=db)return;
                    localChoice=true;nextCatalog=0;loadLocal(id,true);
                });
            }catch(Exception error){
                main.post(()->{importing=false;if(!destroyed)update("Could not import audio · "+message(error),-1);});
            }finally{if(temp!=null)temp.delete();}
        });
    }
    void pair(String rawUrl) {
        if(importing||saving){update("Wait for the save to finish.",-1);return;}
        if(capture!=null&&capture.isCapturing()){update("Save your recording before changing session.",-1);return;}
        int generation=++pairGeneration;String endpoint=endpoint(rawUrl);PocketLog.write("pair-start","attempt="+generation+" endpoint="+endpoint);
        updateManifest=null;
        nextUpdateCheck=android.os.SystemClock.elapsedRealtime()+60000;
        updates.execute(()->{
            try{
                SessionClient.Manifest offer=SessionClient.fetchUpdate(rawUrl);
                main.post(()->{if(!destroyed&&generation==pairGeneration){updateManifest=offer;emit();}});
            }catch(Exception ignored){}
        });
        update("Opening private session…",0);
        network.execute(()->{
            try {
                String alternate=getSharedPreferences("pocket",MODE_PRIVATE).getString("lastAlternate","");
                SessionClient.Manifest next=SessionClient.fetchManifest(rawUrl,alternate);
                PocketLog.write("manifest","attempt="+generation+" kind="+next.kind+" target="+shortId(next.targetId)+" route="+route(next)+" bytes="+next.bytes+" assets="+next.assets.size());
                File folder=new File(getFilesDir(),"sessions/"+safe(next.targetId));if(!folder.isDirectory()&&!folder.mkdirs())throw new Exception("Could not create the phone cache.");
                File beat=new File(folder,"instrumental.cache"),stamp=new File(folder,"instrumental.sha256");
                String saved=stamp.isFile()?readText(stamp):"";
                if(!beat.isFile()||beat.length()!=next.bytes||!saved.equalsIgnoreCase(next.sha256)) {
                    update("Caching instrumental on this phone…",0);
                    SessionClient.downloadInstrumental(next,beat,(done,total)->update("Caching instrumental on this phone…",percent(done,total)));
                    writeText(stamp,next.sha256);PocketLog.write("beat-cached","target="+shortId(next.targetId)+" bytes="+beat.length());
                }else PocketLog.write("beat-cache-hit","target="+shortId(next.targetId)+" bytes="+beat.length());
                int assetIndex=0;for(SessionClient.Asset asset:next.assets){File cached=new File(folder,"asset-"+(assetIndex++)+".cache");SessionClient.downloadAsset(next,asset,cached,(done,total)->update("Caching "+asset.label+"…",percent(done,total)));asset.file=cached;}
                LocalAudio decoded=LocalAudio.read(beat);
                main.post(()->{if(!destroyed&&generation==pairGeneration){if(capture!=null&&capture.isCapturing())update("Save your take, then connect to the new session.",-1);else prepare(next,beat,decoded,false);}});
            } catch(Exception error) { Log.e("FirstDraftPocket","Pairing failed",error);PocketLog.write("pair-failed","attempt="+generation+" endpoint="+endpoint+" type="+error.getClass().getSimpleName()+" message="+message(error));main.post(()->{
                if(destroyed||generation!=pairGeneration)return;
                String remembered=getSharedPreferences("pocket",MODE_PRIVATE).getString("lastSession","");
                boolean reconnect=rawUrl.equals(remembered);
                status=reconnect?"Waiting for your desktop · reconnecting automatically":"Could not pair: "+message(error);progress=-1;emit();
                if(reconnect)main.postDelayed(()->{if(!destroyed&&generation==pairGeneration)pair(remembered);},5000);
            }); }
        });
    }
    private final java.util.concurrent.atomic.AtomicBoolean downloadingUpdate=new java.util.concurrent.atomic.AtomicBoolean();
    void downloadUpdate() {
        SessionClient.Manifest current=updateManifest!=null?updateManifest:manifest;if(current==null||current.appVersionCode<=BuildConfig.VERSION_CODE||current.appUrl.isBlank()){update("First Draft Pocket is already current.",-1);return;}
        if(capture!=null&&capture.isCapturing()){update("Stop recording before updating First Draft Pocket.",-1);return;}
        if(!downloadingUpdate.compareAndSet(false,true))return;
        update("Downloading First Draft Pocket "+current.appVersionName+"…",0);
        updates.execute(()->{try{File folder=new File(getCacheDir(),"updates");if(!folder.isDirectory()&&!folder.mkdirs())throw new Exception("Could not create the update cache.");File apk=new File(folder,"FirstDraftPocket-"+current.appVersionCode+".apk");SessionClient.downloadApp(current,apk,(done,total)->update("Downloading First Draft Pocket "+current.appVersionName+"…",percent(done,total)));
        android.content.pm.PackageManager pm=getPackageManager();
        int flags=android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES;
        android.content.pm.PackageInfo candidate=pm.getPackageArchiveInfo(apk.getAbsolutePath(),flags);
        android.content.pm.PackageInfo installed=pm.getPackageInfo(getPackageName(),flags);
        if(candidate==null||!getPackageName().equals(candidate.packageName)||candidate.getLongVersionCode()!=current.appVersionCode||
           candidate.signingInfo==null||!java.util.Arrays.equals(candidate.signingInfo.getApkContentsSigners(),installed.signingInfo.getApkContentsSigners()))
            throw new Exception("The update must match this app, version and signing key.");
        main.post(()->{status="Update ready · confirm it with Android";progress=100;emit();if(listener!=null)listener.updateReady(apk);});}catch(Exception error){update("Could not download update: "+message(error),-1);}finally{downloadingUpdate.set(false);}});
    }
    private void prepare(SessionClient.Manifest next,File beat,LocalAudio decoded,boolean cached) {
        try {
            if(manifest==null||!manifest.targetId.equals(next.targetId)){mutedTakes.clear();allMuted=false;muteRevision++;}
            releasePlayers();loopLabel="";beatMuted=beatSolo=latestMuted=latestSolo=false;latestEffectAvailable=false;latestOriginalFile=latestCleanFile=null;latestTakeId="";latestUseClean=false;cleanQuality=0;cleanReductionDb=echoDelayMs=0;lastDesktopTransportRevision=0;desktopInstance="";
            player=new StudioOutput(decoded,error->{
                if(!error.isEmpty()){
                    status=error;
                    if(capture.isCapturing()){recordingWarning=error;toggleRecord();return;}
                }
                if(!capture.isCapturing())mirrorTransport(false);
                emit();
            });

            for(SessionClient.Asset asset:next.assets)if(asset.file!=null&&asset.file.isFile()&&(asset.kind.equals("take")||asset.kind.equals("stem"))){LocalAudio media=media(asset.file);trackPlayers.add(new TrackPlayer(asset,media));}
            takes=new org.json.JSONArray();takeRevision="";studioConnected=false;manifest=next;beatGain=1f;coverPath=missingVocals="";if(!cached)loadCover(next,beat.getParentFile());studioBpm=next.bpm;book=new org.json.JSONArray();selectedWriting="";bookRevision=next.targetId;activePage="";mixRevision=next.deferredMix?"loading":next.mixId;nextStudioCheck=0;if(!cached&&!next.deferredMix)updateManifest=next;sessionUrl=next.baseUrl;title=next.title;lyrics=next.lyrics;takeMode=next.kind.equals("record")?2:0;progress=100;desktopOnline=true;controlFailures=0;lastDesktopContact=System.currentTimeMillis();status="Ready · instrumental cached locally";PocketLog.write("pair-ready","target="+shortId(next.targetId)+" route="+route(next)+" duration="+next.duration+" capture="+recordingMode+" aec="+capture.aecEnabled()+" source="+capture.audioSource());
            if(cached){if(!wakeLock.isHeld())wakeLock.acquire(2*60*60*1000L);return;}
            openingId="";loadRevision++;libraryTakes.clear();pageFingerprint="";
            library=next.kind.equals("record")?PocketLibrary.forConnection(this,next.baseUrl):null;
            if(library!=null){library.select(next.targetId);previousDesktop=next.targetId;localChoice=false;nextCatalog=0;syncLabel="Saving offline…";}
            rememberRoutes(next);
            if(!wakeLock.isHeld())wakeLock.acquire(2*60*60*1000L);mirrorOutput();mirrorTransport(false);emit();syncStudio();retryPending();
        } catch(Exception error) { update("Could not prepare audio: "+message(error),-1); }
    }
    String loopName(){return preview!=null?"Take":loopLabel;}
    boolean beatLoop(){return !loopLabel.isEmpty()&&preview==null;}
    boolean isLooping(){return player!=null&&player.repeatTo()>0;}
    String recordingLabel(){
        long frames=capture.frames();
        String clock=String.format(java.util.Locale.ROOT,"%d:%02d",frames/48000/60,frames/48000%60);
        if(activeTo<=activeFrom)return clock;
        long elapsed=frames+Math.round((activePressedAt-activePreRoll)*48000)-activeFrom;
        return clock+" · Pass "+(1+Math.max(0,elapsed)/(activeTo-activeFrom));
    }
    void setBeatLoop(int bars){
        if(player==null||localRecording)return;
        if(bars>0&&studioBpm<=0){update("Choose a beat with a tempo to loop bars.",-1);return;}
        if(bars>=0&&player.length<PassPlan.RATE){update("Choose a longer instrumental to loop.",-1);return;}
        boolean resume=player.isPlaying();
        if(bars>0)player.pause();
        endPreview();
        player.clearLoop();
        player.repeat(bars==0);
        if(bars>0){
            long length=Math.round(48000.0*240*bars/studioBpm);
            long start=Math.min(player.playhead(),Math.max(0,player.length-length));
            player.loopFrames(start,start+length);
        }
        loopLabel=bars<0?"":bars==0?"Beat":bars+" bars";
        if(bars>=0){
            if(player.playhead()>=player.length)player.seekTo(0);
            beatMuted=false;
        }
        syncTracks(true);
        if((resume||bars>=0)&&!player.isPlaying())player.start();
        status=bars<0?"Loop off":"Looping instrumental · tap Record for separate takes";
        mirrorTransport(player.isPlaying());emit();
    }
    void togglePlay() {
        if(player==null||capture!=null&&capture.isCapturing())return;
        if(preview!=null){
            if(player.isPlaying()){player.pause();}
            else{syncTracks(true);player.start();}
            mirrorTransport(player.isPlaying());emit();return;
        }
        if(player.isPlaying())player.pause();else{if(player.getCurrentPosition()>=player.getDuration()-50)player.seekTo(0);syncTracks(true);player.start();}
        syncTracks(true);mirrorTransport(player.isPlaying());emit();
    }
    void seekTo(int milliseconds) { if(player!=null&&(capture==null||!capture.isCapturing())){endPreview();if(player.repeatFrom()>0||player.repeatTo()>0&&!player.repeating()){player.clearLoop();loopLabel="";}player.seekTo(Math.max(0,Math.min(milliseconds,player.getDuration())));syncTracks(true);mirrorTransport(player.isPlaying());emit();} }
    void restart(){if(player!=null&&(capture==null||!capture.isCapturing())){if(preview!=null){rewindLoop();return;}player.seekTo((int)(player.repeatFrom()/48));player.start();syncTracks(true);mirrorTransport(true);emit();}}
    void stopPlayback(){if(player!=null&&!capture.isCapturing()){if(player.isPlaying())player.pause();player.seekTo(0);pauseTracks();mirrorTransport(false);emit();}}
    void scratchBy(int milliseconds){if(player!=null)seekTo(player.getCurrentPosition()+milliseconds);}
    void setTakeMode(int mode){if(capture!=null&&capture.isCapturing())return;pauseTracks();endPreview();takeMode=Math.max(0,Math.min(2,mode));if(takeMode==0)pauseTracks();else syncTracks(true);emit();}
    private TrackPlayer preview;
    private boolean choosing;
    private void endPreview(){
        if(preview==null)return;
        if(player!=null)player.clearLoop();

        loopId="";
        trackPlayers.remove(preview);

        preview=null;
        takeMode=2;
    }
    PocketLibrary library;
    private final ExecutorService catalogThread=Executors.newSingleThreadExecutor();
    private volatile int captureGeneration;
    private long nextCatalog;
    private int loadRevision;
    private String openingId="";
    private boolean catalogBusy,localChoice;
    private String pageFingerprint="",playbackFingerprint="",previousDesktop="",syncLabel="";
    private Map<String,TrackPlayer> libraryTakes=new HashMap<>();
    boolean available(){return library!=null&&library.ready(currentSong());}
    int queued(){return pendingCount+(library==null?0:library.count());}
    String syncStatus(){
        if(library==null)return "";
        if(library.standalone)return "On this phone · pair to sync";
        int n=queued();
        if(!openingId.isEmpty())return "Opening saved instrumental…";
        if(!desktopOnline)return "Offline"+(n>0?" · "+n+" saved":"");
        if(catalogBusy&&n>0)return "Syncing · "+n+" pending";
        if(library.stash.needsReview())return "Review placement in Lyrics";
        if(!library.conflict().isEmpty())return "Review changes in Session";
        if(n>0&&n==library.stash.pending())return "Stash · "+n+" pending";
        if(syncLabel.startsWith("Some songs"))return syncLabel;
        if(n>0)return n+" changes pending";
        return syncLabel;
    }
    void syncNow(){nextCatalog=0;syncLibrary();}
    void stashEdited(boolean lyricsChanged){
        if(lyricsChanged&&available()&&!localRecording)loadLocal(currentSong(),false);
        main.removeCallbacks(sendStash);
        main.postDelayed(sendStash,PocketStash.UNDO_MS+100);
        emit();
    }
    private final Runnable sendStash=()->{if(!destroyed)syncNow();};
    private void syncLibrary(){
        if(library==null||library.standalone||manifest==null||catalogBusy||localRecording||saving||destroyed||android.os.SystemClock.elapsedRealtime()<nextCatalog)return;
        PocketLibrary db=library;
        SessionClient.Manifest source=manifest;
        int generation=captureGeneration;
        catalogBusy=true;
        catalogThread.execute(()->{
            try{
                String result=db.sync(source,()->destroyed||localRecording||generation!=captureGeneration||db!=library);
                main.post(()->{
                    if(destroyed||library!=db||localRecording||saving||generation!=captureGeneration)return;
                    pendingCount=pendingFiles().length;
                    syncLabel=result;
                    markDesktopOnline();
                    String pc=db.connectedSong;
                    boolean changed=!pc.equals(previousDesktop);
                    if(changed&&!previousDesktop.isEmpty())localChoice=false;
                    if(!pc.isEmpty())previousDesktop=pc;
                    if(!localChoice&&!pc.isEmpty()&&!pc.equals(currentSong())&&!player.isPlaying()&&db.ready(pc))
                        loadLocal(pc,true);
                    else if(available())loadLocal(currentSong(),false);
                });
            }catch(Exception error){
                main.post(()->{if(!destroyed&&!localRecording&&library==db){syncLabel="Waiting to sync";markDesktopOffline(error);}});
            }finally{
                main.post(()->{
                    catalogBusy=false;
                    nextCatalog=android.os.SystemClock.elapsedRealtime()+(desktopOnline?6500:12000);
                    emit();
                });
            }
        });
    }
    private void loadLocal(String id,boolean open){
        PocketLibrary db=library;
        if(db==null||!db.ready(id)||localRecording)return;
        if(!openingId.isEmpty()&&(!open||id.equals(openingId)))return;
        if(open){openingId=id;status="Opening saved instrumental…";emit();}
        int version=++loadRevision;
        String primary=sessionUrl,alt=getSharedPreferences("pocket",MODE_PRIVATE).getString("lastAlternate","");
        boolean replace=open||manifest==null||!manifest.targetId.equals(id);
        String previous=pageFingerprint;
        String previousAudio=playbackFingerprint;
        vocals.execute(()->{
            try{
                JSONObject page=db.view(id),snap=page.getJSONObject("snapshot");
                String fingerprint=page.toString();
                if(!replace&&previous.equals(fingerprint))return;
                SessionClient.Manifest m=new SessionClient.Manifest(primary,alt,page);
                String playback=m.sha256+"|"+m.coverSha256+"|"+snap.optString("mixId")+"|"+snap.optString("takes")+"|"+page.optString("assets");
                if(!replace&&previousAudio.equals(playback)){
                    // Editing lyrics should not decode every vocal again or
                    // reset the selected take, loop, playhead or mute state.
                    main.post(()->{
                        if(version!=loadRevision||destroyed||library!=db||localRecording)return;
                        pageFingerprint=fingerprint;title=m.title;studioBpm=m.bpm;beatGain=(float)snap.optDouble("beatGain",1);
                        applyBook(snap,id);emit();
                    });
                    return;
                }
                File file=db.blob(m.sha256);
                boolean reload=replace||manifest==null||!manifest.sha256.equals(m.sha256);
                LocalAudio beat=reload?LocalAudio.read(file):null;
                JSONArray rows=snap.getJSONArray("takes"),assets=page.getJSONArray("assets");
                Map<String,TrackPlayer> audio=new HashMap<>();
                for(int i=0;i<assets.length();i++){
                    JSONObject item=assets.getJSONObject(i);
                    SessionClient.Asset asset=new SessionClient.Asset(item);
                    if(PocketLibrary.find(rows,asset.id)<0||PocketLibrary.unavailable(item))continue;
                    asset.file=db.audio(item);
                    audio.put(asset.id,new TrackPlayer(asset,media(asset.file)));
                }
                String art=m.coverSha256.isEmpty()?"":db.blob(m.coverSha256).getAbsolutePath();
                main.post(()->{
                    if(version!=loadRevision||destroyed||library!=db)return;
                    openingId="";
                    if(localRecording)return;
                    if(reload&&player!=null&&player.isPlaying()&&!open)return;
                    if(reload){
                        boolean online=desktopOnline;
                        prepare(m,file,beat,true);
                        desktopOnline=online;
                        db.select(id);
                        if(online&&!localChoice)mirrorOutput();
                    }
                    pageFingerprint=fingerprint;playbackFingerprint=playback;
                    libraryTakes=audio;
                    title=m.title;studioBpm=m.bpm;coverPath=art;beatGain=(float)snap.optDouble("beatGain",1);
                    applyBook(snap,id);
                    trackPlayers.removeIf(t->t!=preview);
                    for(int k=0;k<rows.length();k++){
                        JSONObject row=rows.optJSONObject(k);
                        String key=PocketLibrary.key(row);
                        TrackPlayer t=audio.get(key);
                        if(t!=null&&row.optBoolean("included")&&!key.equals(latestTakeId))trackPlayers.add(t);
                    }
                    if(!latestTakeId.isEmpty()&&audio.containsKey(latestTakeId)){
                        TrackPlayer latest=audio.get(latestTakeId);
                        latestPressedAt=Math.max(0,latest.asset.start);
                        latestPreRoll=latest.asset.sourceOffset+Math.max(0,-latest.asset.start);
                    }
                    acceptRows(snap);
                    takeRevision=snap.optString("takeRevision")+"-"+fingerprint.hashCode();
                    studioConnected=true;progress=-1;status="Connected";emit();
                });
            }catch(Exception e){
                main.post(()->{if(version!=loadRevision)return;openingId="";if(manifest==null&&!destroyed&&!db.standalone)pair(primary);else update("Could not open offline song · "+message(e),-1);});
            }
        });
    }
    private void applyBook(JSONObject snap,String id){
        book=snap.optJSONArray("pages");if(book==null)book=new JSONArray();
        bookRevision=id+snap.optString("revision");activePage=snap.optString("active");
    }
    private void restore(String url){
        LibraryJob.schedule(this);
        library=new PocketLibrary(this,url);
        sessionUrl=url;
        if(library.ready(library.last())){
            desktopOnline=false;
            loadLocal(library.last(),true);
        }else pair(url);
    }
    void resolveEdit(boolean usePhone){
        try{library.resolve(usePhone);loadLocal(currentSong(),false);syncNow();}
        catch(Exception error){update(message(error),-1);}
    }
    private boolean canBrowse(){return manifest!=null&&desktopOnline&&!choosing&&!(capture!=null&&capture.isCapturing());}
    String currentSong(){return manifest==null?"":manifest.targetId;}
    void browse(java.util.function.Consumer<JSONObject> show){
        if(library!=null&&library.songs().length()>0&&!localRecording){
            try{
                JSONArray songs=library.songs(),visible=new JSONArray();
                for(int i=0;i<songs.length();i++){
                    JSONObject item=songs.getJSONObject(i);
                    if(desktopOnline||library.ready(item.getString("id")))
                        visible.put(item.put("active",item.getString("id").equals(currentSong())));
                }
                show.accept(new JSONObject().put("songs",visible).put("takes",takes));
            }catch(Exception e){update(message(e),-1);}
            return;
        }
        if(!canBrowse())return;
        SessionClient.Manifest source=manifest;
        choosing=true;
        network.execute(()->{
            try{
                JSONObject list=SessionClient.studioAction(source,"browse","");
                main.post(()->{if(manifest==source&&listener!=null&&!capture.isCapturing())show.accept(list);});
            }catch(Exception error){update("Could not list the Windows library: "+message(error),-1);}
            finally{main.post(()->choosing=false);}
        });
    }
    void openSong(String id){
        if(localRecording||manifest==null)return;
        if(library!=null&&!library.pinned(id))library.pin(id,true);
        if(library!=null&&library.ready(id)&&!id.equals(currentSong())){
            localChoice=true;
            loadLocal(id,true);
            if(!desktopOnline)return;
        }
        if(!canBrowse()||manifest.targetId.equals(id))return;
        SessionClient.Manifest source=manifest;
        if(player.isPlaying())togglePlay();
        choosing=true;
        update("Opening instrumental in Windows Studio…",0);
        network.execute(()->{
            try{
                SessionClient.studioAction(source,"open",id);
                // The regular transport poll will follow only after Windows has loaded it.
                main.postDelayed(()->{if(manifest==source&&!capture.isCapturing())update("Still on "+title+". Check Studio on Windows.",-1);},12000);
            }catch(Exception error){main.post(()->{if(manifest==source)update(message(error),-1);});}
            finally{main.post(()->choosing=false);}
        });
    }
    org.json.JSONArray takes=new org.json.JSONArray();
    String takeRevision="",loopId="",loadingId="";
    boolean studioConnected;
    private int loopStartMs,loopEndMs;
    private final Set<String> mutedTakes=new HashSet<>();
    boolean allMuted,editingTake;
    int muteRevision;
    boolean isMuted(String audioId){return mutedTakes.contains(audioId);}
    boolean loopMuted(){return preview!=null&&(allMuted||preview.muted||isMuted(preview.asset.id));}
    void toggleMuteAll(){
        allMuted=!allMuted;muteRevision++;
        syncTracks(true);emit();
    }
    void toggleTakeMute(String audioId){
        if(!mutedTakes.remove(audioId))mutedTakes.add(audioId);
        muteRevision++;syncTracks(true);emit();
    }
    private void acceptRows(JSONObject data){
        org.json.JSONArray rows=data.optJSONArray("takes");
        if(rows==null)return;
        Set<String> live=new HashSet<>();
        boolean hasLoop=false;
        for(int i=0;i<rows.length();i++){
            JSONObject row=rows.optJSONObject(i);
            String id=row.optString("id");
            live.add(row.optString("audioId",id));live.add("take-"+id);
            if(id.equals(loopId))hasLoop=true;
        }
        for(int i=0;i<takes.length();i++){
            JSONObject old=takes.optJSONObject(i);
            String key=old.optString("audioId",old.optString("id"));
            if(!live.contains(key)&&key.equals(latestTakeId)){
                latestPlayer=null;latestOriginalFile=latestCleanFile=null;latestTakeId="";
                if(takeMode==1)takeMode=2;
            }
        }
        takes=rows;takeRevision=data.optString("takeRevision");
        if(preview!=null&&!hasLoop)stopLoop();
        trackPlayers.removeIf(t->t!=preview&&t.asset.kind.equals("take")&&!live.contains(t.asset.id));
        syncTracks(true);
    }
    void editTake(String action,String id,String revision,String name,int position){
        if(!openingId.isEmpty())return;
        if(available()&&!localRecording&&revision.equals(takeRevision)){
            try{
                library.edit(currentSong(),takes,id,action,name,position);
                loadLocal(currentSong(),false);nextCatalog=0;emit();
            }catch(Exception e){update(message(e),-1);}
            return;
        }
        if(!canBrowse()||editingTake||!revision.equals(takeRevision)){
            update("Check the connection and take list, then try again.",-1);return;
        }
        SessionClient.Manifest source=manifest;
        editingTake=true;emit();
        network.execute(()->{
            try{
                JSONObject result=SessionClient.editTake(source,action,id,revision,name,position);
                main.post(()->{
                    if(manifest!=source)return;
                    acceptRows(result);
                    status=action.equals("trashTake")?"Moved to Windows Trash":"Take updated";
                });
            }catch(Exception error){
                main.post(()->{if(manifest==source)status=message(error);});
            }finally{
                main.post(()->{editingTake=false;nextStudioCheck=0;emit();});
            }
        });
    }
    void stopLoop(){
        if(preview==null)return;
        if(player.isPlaying())player.pause();pauseTracks();endPreview();
        mirrorTransport(false);status="Connected";emit();
    }
    private void rewindLoop(){
        if(preview==null)return;
        player.loop(loopStartMs,loopEndMs);
        syncTracks(true);player.start();mirrorTransport(true);
    }

    private void startLoop(SessionClient.Asset asset,LocalAudio decoded,String id,String writingId){
        try{
            LocalAudio audio=decoded!=null?decoded:media(asset.file);
            player.pause();pauseTracks();endPreview();loopLabel="";player.repeat(false);
            preview=new TrackPlayer(asset,audio);
            trackPlayers.add(preview);takeMode=3;loopId=id;
            loopStartMs=Math.max(0,(int)Math.round(asset.start*1000));
            loopEndMs=Math.min(player.getDuration(),(int)Math.round((asset.start+asset.duration)*1000));
            for(int i=0;i<takes.length();i++){
                JSONObject row=takes.optJSONObject(i);
                if(row.optString("id").equals(id)){
                    int trimmed=(int)Math.round(row.optDouble("duration")*1000);
                    if(trimmed>0)loopEndMs=Math.min(loopEndMs,loopStartMs+trimmed);
                }
            }
            if(loopEndMs<=loopStartMs)throw new Exception("The take is outside the beat.");
            beatMuted=beatSolo=latestSolo=false;
            for(TrackPlayer t:trackPlayers)t.solo=false;
            if(!writingId.isEmpty())requestedWriting=writingId;
            status="Connected";progress=-1;
            rewindLoop();emit();
        }catch(Exception e){endPreview();update(message(e),-1);}
    }
    void playTake(String id,String writingId){
        if(localRecording)return;
        if(id.equals(loopId)){stopLoop();return;}
        for(int i=0;i<takes.length();i++){
            JSONObject row=takes.optJSONObject(i);
            if(!id.equals(row.optString("id")))continue;
            TrackPlayer cached=libraryTakes.get(PocketLibrary.key(row));
            if(cached!=null){startLoop(cached.asset,cached.player,id,writingId);return;}
        }
        if(!canBrowse())return;
        SessionClient.Manifest source=manifest;
        choosing=true;loadingId=id;
        update("Loading take…",0);
        network.execute(()->{
            try{
                List<SessionClient.Asset> result=SessionClient.fetchSharedTakes(source,id);
                if(result.size()!=1||!result.get(0).enabled)throw new Exception("This take is unavailable on Windows.");
                SessionClient.Asset asset=result.get(0);
                File file;
                if(!asset.sha256.isEmpty()){
                    file=cachedTrack(source,asset,new File(getFilesDir(),"sessions/"+safe(source.targetId)));
                }else{
                    file=new File(getCacheDir(),"studio-preview.wav");
                    SessionClient.downloadReview(source,asset.url,file);
                }
                asset.file=file;
                main.post(()->{
                    if(manifest==source&&!capture.isCapturing()&&loadingId.equals(id))
                        startLoop(asset,null,id,writingId);
                });
            }catch(Exception error){update("Could not play take: "+message(error),-1);}
            finally{main.post(()->{choosing=false;loadingId="";emit();});}
        });
    }
    String requestedWriting="";
    void toggleTakes(){setTakeMode(takeMode==2?0:2);}
    void setPerformer(String value){String before=performer;performer=value==null||value.trim().isEmpty()?"Guest":value.trim();if(performer.length()>60)performer=performer.substring(0,60);if(before.equals(performer))return;getSharedPreferences("pocket",MODE_PRIVATE).edit().putString("performer",performer).apply();emit();}
    void setRecordingMode(String value){String next="raw".equals(value)||"headphones".equals(value)?value:"speaker_clean";if(next.equals(recordingMode))return;if(capture!=null&&capture.isCapturing()){update("Stop recording before changing microphone mode.",-1);return;}try{recordingMode=next;getSharedPreferences("pocket",MODE_PRIVATE).edit().putString("recordingMode",recordingMode).apply();status=recordingMode.equals("speaker_clean")?"Speaker Clean ready · original voice preserved; cleanup on desktop":recordingMode.equals("headphones")?"Headphones mode · full vocal dynamics":"Raw mode · no echo processing";PocketLog.write("capture-mode","mode="+recordingMode+" aecAvailable="+capture.aecAvailable()+" aecEnabled="+capture.aecEnabled()+" source="+capture.audioSource());emit();}catch(Exception error){update("Could not change microphone mode: "+message(error),-1);}}
    void setLatestVersion(boolean processed){
        if(capture!=null&&capture.isCapturing())return;
        if(processed&&(latestCleanFile==null||!latestCleanFile.isFile())){update("The processed copy is not ready yet.",-1);return;}
        boolean previous=latestUseClean;try{latestUseClean=processed;loadLatestVersion();if(takeMode==1)reviewLatest();else syncTracks(true);status=processed?"Playing the processed copy":"Playing the original recording";emit();}catch(Exception error){latestUseClean=previous;update("Could not switch take version: "+message(error),-1);}
    }
    void toggleLatestVersion(){setLatestVersion(!latestUseClean);}
    void reviewLatest(){
        if(latestPlayer==null||player==null||capture!=null&&capture.isCapturing())return;
        pauseTracks();endPreview();takeMode=1;beatMuted=beatSolo=latestMuted=latestSolo=false;for(TrackPlayer track:trackPlayers)track.solo=false;
        player.pause();
        player.seekTo((int)Math.round(latestPressedAt*1000));
        reviewEnd=latestPressedAt-latestPreRoll+latestPlayer.getDuration()/1000.0;
        syncTracks(true);player.start();mirrorTransport(true);status="Playing your latest take with the beat";emit();
    }
    org.json.JSONArray book=new org.json.JSONArray();
    String selectedWriting="",bookRevision="initial",activePage="",mixRevision;
    private double studioBpm;
    private boolean checkingStudio;
    private long nextStudioCheck;

    private void syncStudio(){
        if(library!=null){syncLibrary();return;}
        SessionClient.Manifest current=manifest;
        long now=android.os.SystemClock.elapsedRealtime();
        if(current==null||!current.kind.equals("record")||checkingStudio||editingTake||listener==null||
           !desktopOnline||now<nextStudioCheck||capture!=null&&capture.isCapturing())return;
        nextStudioCheck=now+3000;
        checkingStudio=true;
        String revision=bookRevision,knownTakes=takeRevision;
        network.execute(()->{
            try{
                JSONObject data=SessionClient.studio(current,revision,knownTakes);
                main.post(()->{
                    if(manifest!=current||localRecording)return;
                    if(data.has("targetId")){followDesktop(current,data.optString("targetId"));return;}
                    if(!studioConnected){status="Connected";progress=-1;}
                    studioConnected=true;
                    if(!editingTake&&takeRevision.equals(knownTakes))acceptRows(data);
                    title=data.optString("name",title);
                    studioBpm=data.optDouble("bpm",studioBpm);
                    beatGain=(float)data.optDouble("beatGain",1);applyMixerVolumes();
                    if(data.has("pages")){
                        book=data.optJSONArray("pages");
                        bookRevision=data.optString("revision");
                        activePage=data.optString("active");
                        lyrics="";
                    }
                    String mix=data.optString("mixId");
                    if(mixRevision==null)mixRevision=mix;
                    else if(preview==null&&!mixRevision.equals(mix)&&!sharedRefreshInFlight&&(!player.isPlaying()||mixRevision.equals("loading")||mixRevision.equals("retry")))refreshSharedTakes(mix);
                    emit();
                });
            }catch(Exception unavailable){
                // Older hosts still supply the track lyric in their manifest.
                main.post(()->{if(manifest!=current||localRecording)return;
                    nextStudioCheck=android.os.SystemClock.elapsedRealtime()+5000;
                    if(unavailable instanceof SessionClient.HttpFailure&&((SessionClient.HttpFailure)unavailable).status==405){
                        studioConnected=false;status=message(unavailable);emit();
                    }});
            }finally{main.post(()->checkingStudio=false);}
        });
    }
    private final ExecutorService vocals=Executors.newSingleThreadExecutor();
    private final ExecutorService updates=Executors.newSingleThreadExecutor();
    private String missingVocals="";
    boolean hasMissingVocals(){return !missingVocals.isEmpty();}
    void retryVocals(){
        if(!canBrowse()||sharedRefreshInFlight)return;
        mixRevision="retry";
        nextStudioCheck=0;
        missingVocals="";
        update("Retrying vocals…",-1);
    }
    private synchronized File cachedTrack(SessionClient.Manifest source,SessionClient.Asset asset,File folder)throws Exception{
        if(!asset.enabled||asset.url.isBlank())throw new Exception("Unavailable on Windows");
        String key=safe(asset.id);
        File file=new File(folder,"mix-"+key+".wav");
        File stamp=new File(folder,"mix-"+key+".sha256");
        if(!asset.sha256.isBlank()&&file.isFile()&&file.length()==asset.bytes&&stamp.isFile()&&readText(stamp).equals(asset.sha256)){
            PocketLog.write("vocal-cache-hit","id="+shortId(asset.id));return file;
        }
        if(stamp.exists()&&!stamp.delete())throw new Exception("Could not reset cached take");
        SessionClient.downloadAsset(source,asset,file,(done,total)->{});
        writeText(stamp,asset.sha256);
        return file;
    }
    void refreshSharedTakes(String mix){
        SessionClient.Manifest current=manifest;
        if(current==null||sharedRefreshInFlight||capture.isCapturing())return;
        sharedRefreshInFlight=true;
        String ownLatest=latestTakeId,startRevision=takeRevision;
        vocals.execute(()->{
            List<TrackPlayer> prepared=new ArrayList<>();
            List<String> failed=new ArrayList<>();
            try{
                File folder=new File(getFilesDir(),"sessions/"+safe(current.targetId));
                for(SessionClient.Asset asset:SessionClient.fetchSharedTakes(current,"")){
                    if(manifest!=current||destroyed||localRecording)break;
                    if(asset.id.equals(ownLatest)){
                        main.post(()->{
                            if(current==manifest&&ownLatest.equals(latestTakeId)&&!localRecording){
                                latestPressedAt=Math.max(0,asset.start);
                                latestPreRoll=asset.sourceOffset+Math.max(0,-asset.start);
                            }
                        });
                        continue;
                    }
                    try{
                        File file=cachedTrack(current,asset,folder);
                        prepared.add(new TrackPlayer(asset,media(file)));
                    }catch(Exception failure){
                        failed.add(asset.label);
                        PocketLog.write("take-skipped","id="+shortId(asset.id)+" reason="+message(failure));
                    }
                }
            }catch(Exception failure){failed.add("Windows mix");}
            main.post(()->{
                sharedRefreshInFlight=false;
                if(destroyed||manifest!=current||preview!=null||capture.isCapturing()||editingTake||!takeRevision.equals(startRevision)){

                    return;
                }
                prepared.removeIf(t->{if(!t.asset.id.equals(latestTakeId))return false;return true;});
                if(!prepared.isEmpty()||failed.isEmpty()){
                    pauseTracks();
                    for(TrackPlayer old:trackPlayers){
                        for(TrackPlayer t:prepared)if(t.asset.id.equals(old.asset.id)){t.solo=old.solo;t.muted=old.muted;}

                    }
                    trackPlayers.clear();trackPlayers.addAll(prepared);
                    syncTracks(true);
                }
                mixRevision=mix;
                missingVocals=String.join(", ",failed);
                status=failed.isEmpty()?"Connected":"Skipped · "+missingVocals;
                progress=-1;
                PocketLog.write("mix-ready","loaded="+prepared.size()+" skipped="+failed.size());
                emit();
            });
        });
    }
    private void loadCover(SessionClient.Manifest source,File folder){
        if(source.coverUrl.isBlank()||source.coverBytes<=0)return;
        vocals.execute(()->{
            try{
                File cover=new File(folder,"cover.cache");
                SessionClient.downloadCover(source,cover,(done,total)->{});
                main.post(()->{if(manifest==source){coverPath=cover.getAbsolutePath();emit();}});
            }catch(Exception ignored){}
        });
    }
    void toggleMixerMute(int index){if(index==0)beatMuted=!beatMuted;else if(index<=trackPlayers.size())trackPlayers.get(index-1).muted=!trackPlayers.get(index-1).muted;else latestMuted=!latestMuted;applyMixerVolumes();syncTracks(true);emit();}
    void toggleMixerSolo(int index){if(index==0)beatSolo=!beatSolo;else if(index<=trackPlayers.size())trackPlayers.get(index-1).solo=!trackPlayers.get(index-1).solo;else latestSolo=!latestSolo;applyMixerVolumes();syncTracks(true);emit();}
    private void foregroundMode(boolean recording){
        Notification note=notification(recording?"Recording on phone":"Studio · microphone off");
        if(Build.VERSION.SDK_INT>=29){
            int types=android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK;
            if(recording&&Build.VERSION.SDK_INT>=30)types|=android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE;
            startForeground(41,note,types);
        }else startForeground(41,note);
    }
    void disconnect(){
        if(capture.isCapturing())return;
        SessionClient.Manifest source=manifest;
        manifest=null;pairGeneration++;listener=null;destroyed=true;
        main.removeCallbacks(tick);
        releasePlayers();
        if(wakeLock.isHeld())wakeLock.release();
        if(source!=null&&!source.baseUrl.isEmpty())controls.execute(()->{
            try{SessionClient.sendControl(source,"disconnect",0,false,0,clientId,performer);}
            catch(Exception ignored){}
        });
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
    }
    void toggleRecord() {
        if(importing||saving){update("Still saving your last recording…",-1);return;}
        if(!openingId.isEmpty()&&!capture.isCapturing()){update("Wait for the selected song to load.",-1);return;}
        if(manifest==null||player==null){update("Import an instrumental or pair with your PC first.",-1);return;}
        try {
            if(capture.isCapturing())finishTake();
            else{foregroundMode(true);beginTake();}
        } catch(Exception error) { update("Recording error: "+message(error),-1); }
        finally{if(!capture.isCapturing()){localRecording=false;calibrating=false;main.removeCallbacks(stopCalibration);capture.release();foregroundMode(false);}}
    }
    private RouteTiming routeTiming(){return new RouteTiming(this,recordingMode);}
    String timingLabel(){
        RouteTiming r=routeTiming();
        return r.name+" · "+r.correction()+" ms"+(r.bluetooth&&!r.saved()?" · Calibration recommended":"")+"\n"+timingResult;
    }
    void adjustTiming(int change){
        if(capture.isCapturing())return;
        RouteTiming r=routeTiming();
        timingRevision++;
        if(change==0)r.reset();else r.set(r.correction()+change);
        timingResult="";emit();
    }
    void calibrate(){
        if(player==null||capture.isCapturing())return;
        player.pause();endPreview();
        if(player.getDuration()-player.getCurrentPosition()<6000)player.seekTo(0);
        timingRevision++;calibrating=true;timingResult="Measuring for five seconds…";
        toggleRecord();
        if(capture.isCapturing())main.postDelayed(stopCalibration,5000);
    }
    private void beginTake() throws Exception {
        stopVoice();captureGeneration++;localRecording=true;activeRoute=routeTiming();loadingId="";recordingWarning="";
        // Leave the active stream and section alone. Clearing a take preview
        // here would close the output and throw away queued Bluetooth audio.
        activeFrom=player.repeatFrom();activeTo=player.repeatTo();
        loopClock=new LoopClock();
        if(activeTo>0&&activeTo-activeFrom<PassPlan.MIN)throw new java.io.IOException("Choose a longer loop.");
        capture.arm(recordingMode,getSystemService(android.media.AudioManager.class),activeRoute.bluetooth);
        String id=UUID.randomUUID().toString();
        activeTake=calibrating?new File(getCacheDir(),id+".wav"):recordings.wav(id);
        activeMeta=calibrating?new File(getCacheDir(),id+".json"):recordings.journal(id);
        if(!player.isPlaying()&&player.playhead()>=(activeTo>0?activeTo:player.length)-2400)
            player.seekTo((int)(activeFrom/48));
        double pressedAt=player.playhead()/48000.0;
        double preRoll=capture.startTake(activeTake);
        activePressedAt=pressedAt;activePreRoll=preRoll;
        pauseTracks();applyMixerVolumes();
        if(!player.isPlaying())player.start();
        JSONObject metadata=new JSONObject().put("id",id).put("writingId",selectedWriting)
            .put("targetId",manifest.targetId).put("songName",title).put("beatHash",manifest.sha256)
            .put("pairing",library==null?"":library.identity()).put("start",pressedAt-preRoll)
            .put("loopFrom",activeFrom).put("loopTo",activeTo).put("pressedAt",pressedAt)
            .put("preRoll",preRoll).put("performer",performer).put("recordingMode",recordingMode)
            .put("hardwareAec",capture.aecEnabled()).put("created",System.currentTimeMillis());
        for(int i=0;i<book.length();i++){
            JSONObject page=book.optJSONObject(i);
            if(selectedWriting.equals(page.optString("id"))){
                metadata.put("words",page.optString("text"));break;
            }
        }
        try{RecordingJournal.save(activeMeta,metadata);}
        catch(Exception error){capture.stopTake();syncTracks(true);throw error;}
        wakeLock.acquire(7*60*60*1000L);
        status=activeRoute.bluetooth?"Recording · Bluetooth playback":"Recording on phone";
        progress=-1;emit();
    }
    private void finishTake() throws Exception {
        File take=capture.stopTake(),meta=activeMeta;activeTake=activeMeta=null;

        localRecording=false;
        if(take==null||meta==null)return;
        double estimated=activePressedAt-activePreRoll;
        boolean clockReady=loopClock.micOrigin!=0;
        long mic=clockReady?loopClock.micOrigin:capture.firstSampleNs();
        long output=PassPlan.origin(mic,clockReady?loopClock.outputOrigin:player.songOrigin,estimated,activeFrom,activeTo);
        double baseline=TakeTiming.placement(mic,output,estimated,0);
        if(calibrating){
            player.pause();syncTracks(true);calibrating=false;main.removeCallbacks(stopCalibration);
            LocalAudio beat=player.beat;
            RouteTiming route=activeRoute;
            int revision=timingRevision;
            timingResult="Checking alignment…";emit();
            network.execute(()->{
                Integer measured=null;
                try{if(mic!=0&&output!=0&&Math.abs((mic-output)*1e-9-estimated)<1.5)measured=RouteTiming.measure(beat,media(take),baseline);}
                catch(Exception ignored){}
                finally{take.delete();meta.delete();}
                Integer result=measured;
                main.post(()->{
                    if(revision!=timingRevision||destroyed)return;
                    if(result!=null&&route.key.equals(routeTiming().key)){
                        route.set(result);timingResult="Calibration saved";
                    }else timingResult="No clear match. Try a louder section with distinct drums.";
                    emit();
                });
            });
            return;
        }
        boolean validClock=mic!=0&&output!=0&&Math.abs((mic-output)*1e-9-estimated)<1.5;
        boolean sameRoute=activeRoute.key.equals(routeTiming().key);
        double start=TakeTiming.placement(mic,output,estimated,sameRoute?activeRoute.correction():0);
        if(validClock&&sameRoute&&activeRoute.speaker&&!activeRoute.saved()&&take.length()>480000){
            // A strong, consistent acoustic match can calibrate future speaker takes.
            // Process the local file off the UI thread, ahead of its upload.
            LocalAudio beat=player.beat;
            RouteTiming route=activeRoute;
            network.execute(()->{
                try{
                    if(localRecording)return;
                    Integer residual=RouteTiming.measure(beat,media(take),baseline);
                    if(residual!=null&&!route.saved())route.set(residual);
                }catch(Exception ignored){}
            });
        }
        JSONObject info=new JSONObject(readText(meta)).put("start",start)
            .put("timingReliable",validClock&&sameRoute&&(!activeRoute.bluetooth||activeRoute.saved()));
        RecordingJournal.setTiming(info,loopClock,(take.length()-44)/2);
        RecordingJournal.save(meta,info);
        wakeLock.acquire(2*60*60*1000L);
        saving=true;
        status="Saving takes…";progress=-1;
        // A new pass is always auditioned on its own. Never layer a whole
        // freestyle session (or the preceding review) on the backing track.
        if(activeTo>0){
            latestPlayer=null;latestTakeId="";latestOriginalFile=latestCleanFile=null;
            if(preview!=null){
                trackPlayers.remove(preview);preview=null;loopId="";loopLabel="Section";takeMode=2;
            }
        }
        syncTracks(true);mirrorTransport(player.isPlaying());emit();
        String song=currentSong();
        recordingIO.execute(()->{
            try{
                RecordingJournal.Result result=recordings.publish(meta);
                main.post(()->{
                    saving=false;if(destroyed)return;
                    pendingCount=pendingFiles().length;
                    status=result.continuous?"Saved full recording · "+result.count+" takes":"Take saved on phone";
                    if(!recordingWarning.isEmpty())status=recordingWarning+" "+status;
                    if(song.equals(currentSong())){
                        if(!result.continuous&&result.last!=null)try{
                            prepareLatest(result.last,Math.max(0,result.start),Math.max(0,-result.start));
                        }catch(Exception e){status="Take saved · preview unavailable";}
                        if(library!=null)loadLocal(song,false);
                        if(takeMode==1)reviewLatest();else syncTracks(true);
                    }
                    retryPending();emit();
                });
            }catch(Exception error){
                main.post(()->{saving=false;if(!destroyed)update("Original kept. Free space and reopen Pocket to finish saving.",-1);});
            }
        });
    }
    private void upload(File take,File meta) {
        String key=take.getName();if(destroyed||!uploadsInFlight.add(key))return;
        network.execute(()->{
            try {
                if(localRecording){scheduleRetry(5);return;}
                JSONObject saved=new JSONObject(readText(meta));
                SessionClient.Manifest uploadSession=manifest;String id=saved.getString("id"),target=saved.optString("targetId");if(uploadSession==null||!target.equals(uploadSession.targetId))return; // prepare() retries saved takes when their song reopens.
                AudioCapture.repairWav(take);update("Sending saved take to the desktop…",0);
                JSONObject result=SessionClient.uploadTake(uploadSession,saved,take,()->localRecording,(done,total)->update("Sending saved take to the desktop…",percent(done,total)));
                if(uploadSession.kind.equals("record")&&result.optString("takeId").isEmpty())
                    throw new java.io.IOException("Waiting for Windows to confirm the saved take.");
                // A review download is optional. Never re-upload a committed original because its preview failed.
                boolean effect=result.optBoolean("effectAvailable");String reviewUrl=effect?result.optString("effectUrl"):result.optString("cleanUrl");
                if(!localRecording&&!reviewUrl.isBlank())try{
                    File folder=new File(getFilesDir(),"sessions/"+safe(target)),clean=new File(folder,"phone-take-processed-"+safe(id)+".wav");SessionClient.downloadReview(uploadSession,reviewUrl,clean);
                    main.post(()->{if(localRecording||manifest!=uploadSession||!id.equals(latestTakeId))return;try{latestCleanFile=clean;latestEffectAvailable=effect;latestUseClean=effect||result.optBoolean("useClean",true);cleanQuality=result.optInt("quality");cleanReductionDb=result.optDouble("reductionDb");echoDelayMs=result.optDouble("delayMs");loadLatestVersion();syncTracks(true);emit();}catch(Exception error){PocketLog.write("clean-review-failed","message="+message(error));}});
                }catch(Exception reviewError){PocketLog.write("review-download-failed","message="+message(reviewError));}
                retryAttempts.remove(key);PocketLog.write("upload-complete","id="+shortId(id)+" bytes="+take.length()+" take="+result.optString("takeName","Take"));if(!take.delete())take.deleteOnExit();if(!meta.delete())meta.deleteOnExit();pendingCount=pendingFiles().length;update(result.optString("takeName","Take")+" added to "+result.optString("projectName","First Draft")+".",100);nextStudioCheck=0;
            } catch(Exception error) {
                if(error instanceof SessionClient.UploadPaused){scheduleRetry(1);return;}
                Log.e("FirstDraftPocket","Take upload retained for retry",error);int attempt=retryAttempts.getOrDefault(key,0)+1;retryAttempts.put(key,attempt);int seconds=Math.max(SessionClient.retryAfterSeconds(error),Math.min(300,5*(1<<Math.min(6,attempt-1))));PocketLog.write("upload-retry","file="+key+" attempt="+attempt+" inSeconds="+seconds+" message="+message(error));
                update("Take safe on phone · retrying in "+seconds+"s: "+message(error),-1);scheduleRetry(seconds);
            } finally { uploadsInFlight.remove(key); }
        });
    }
    private volatile int pendingCount;
    private File[] pendingFiles(){
        File folder=new File(getFilesDir(),"takes");
        File[] files=folder.listFiles((dir,name)->name.endsWith(".json")&&
            new File(dir,name.substring(0,name.length()-5)+".wav").isFile());
        return files==null?new File[0]:files;
    }
    interface QueueResult{ void show(String[] names,String[] ids); }
    void queue(QueueResult result){
        SessionClient.Manifest source=manifest;
        network.execute(()->{
            Map<String,String> songs=new HashMap<>();
            if(source!=null&&desktopOnline)try{
                org.json.JSONArray list=SessionClient.studioAction(source,"browse","").getJSONArray("songs");
                for(int i=0;i<list.length();i++){
                    JSONObject song=list.getJSONObject(i);
                    songs.put(song.getString("id"),song.getString("name"));
                }
            }catch(Exception ignored){}
            List<String> names=new ArrayList<>(),ids=new ArrayList<>();
            for(File file:pendingFiles())try{
                JSONObject item=new JSONObject(readText(file));
                String id=item.getString("targetId");
                String name=songs.getOrDefault(id,item.optString("songName","Saved song "+shortId(id)));
                String time=java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.SHORT,java.text.DateFormat.SHORT)
                    .format(new java.util.Date(item.optLong("created",file.lastModified())));
                names.add(name+"  ·  "+time);ids.add(id);
            }catch(Exception ignored){names.add("Cannot read take details · kept on phone");ids.add("");}
            main.post(()->{if(!destroyed&&listener!=null)result.show(names.toArray(new String[0]),ids.toArray(new String[0]));});
        });
    }
    void retrySong(String id){
        if(id.isEmpty())return;
        if(!canBrowse()){update("Connect to Studio and stop recording to sync.",-1);return;}
        if(id.equals(currentSong()))retryPending();else openSong(id);
    }
    private void retryPending() {
        if(library!=null){nextCatalog=0;return;}
        retryScheduled=false;
        if(destroyed||manifest==null||capture.isCapturing())return;
        File folder=new File(getFilesDir(),"takes");
        File[] files=pendingFiles();pendingCount=files.length;
        for(File meta:files){File take=new File(folder,meta.getName().replace(".json",".wav"));if(take.isFile())upload(take,meta);}
    }
    private void scheduleRetry(int seconds){main.post(()->{if(retryScheduled)return;retryScheduled=true;main.postDelayed(this::retryPending,Math.max(5,seconds)*1000L);});}
    private void mirrorOutput(){SessionClient.Manifest current=manifest;if(current==null)return;long revision=lastDesktopTransportRevision;controls.execute(()->{try{acceptDesktopTransport(current,SessionClient.sendControl(current,"output",0,false,revision,clientId,performer));}catch(Exception error){Log.w("FirstDraftPocket","Desktop output mode deferred",error);markDesktopOffline(error);}});}
    private void mirrorTransport(boolean play){if(localRecording||!desktopOnline)return;SessionClient.Manifest current=manifest;if(current==null||player==null)return;double seconds=player.getCurrentPosition()/1000.0;long revision=lastDesktopTransportRevision;controls.execute(()->{try{acceptDesktopTransport(current,SessionClient.sendControl(current,"seek",seconds,play,revision,clientId,performer));}catch(Exception error){Log.w("FirstDraftPocket","Desktop transport mirror deferred",error);markDesktopOffline(error);}});}
    private long nextRouteCheck;
    private boolean checkingRoutes;
    private String lastPrimary="",lastAlternate="";
    private void rememberRoutes(SessionClient.Manifest source){
        if(library!=null)LibraryJob.schedule(this);
        if(source!=manifest||destroyed)return;
        String primary,alternate;
        synchronized(source){primary=source.baseUrl;alternate=source.fallbackUrl;}
        if(!SessionClient.samePair(primary,alternate))alternate="";
        if(primary.equals(lastPrimary)&&alternate.equals(lastAlternate))return;
        sessionUrl=lastPrimary=primary;lastAlternate=alternate;
        getSharedPreferences("pocket",MODE_PRIVATE).edit().putString("lastSession",primary)
            .putString("lastAlternate",alternate).apply();
        PocketLog.write("studio-route","primary="+endpoint(primary)+" alternate="+!alternate.isEmpty());
    }
    private void checkRoutes(){
        long now=android.os.SystemClock.elapsedRealtime();
        SessionClient.Manifest source=manifest;
        if(source==null||!desktopOnline||checkingRoutes||now<nextRouteCheck||
           capture.isCapturing()||!source.kind.equals("record"))return;
        nextRouteCheck=now+15000;checkingRoutes=true;
        updates.execute(()->{
            try{SessionClient.refreshRoutes(source);}catch(Exception ignored){}
            finally{main.post(()->{checkingRoutes=false;rememberRoutes(source);});}
        });
    }
    void checkOnOpen(){if(localRecording)return;nextCatalog=0;nextOfflinePoll=0;nextRouteCheck=0;nextUpdateCheck=0;checkForUpdate(false);}
    void checkUpdateNow(){checkForUpdate(true);}
    private void checkForUpdate(boolean manual){
        SessionClient.Manifest source=manifest;long now=android.os.SystemClock.elapsedRealtime();
        if(source==null||source.baseUrl.isEmpty()){if(manual)update("Pair with Windows Studio to check for updates over Wi-Fi.",-1);return;}
        if(capture!=null&&capture.isCapturing()){if(manual)update("Stop recording before checking for updates.",-1);return;}
        if(updateCheckInFlight||downloadingUpdate.get()||!manual&&(!desktopOnline||now<nextUpdateCheck))return;
        updateCheckInFlight=true;nextUpdateCheck=now+60000;if(manual)update("Checking for updates…",-1);
        updates.execute(()->{try{SessionClient.Manifest fresh=SessionClient.fetchUpdate(source.baseUrl);main.post(()->{if(destroyed||manifest!=source||localRecording)return;updateManifest=fresh;markDesktopOnline();if(manual)update(fresh.appUrl.isBlank()?"This Windows build has no phone update. Update Windows first.":fresh.appVersionCode>BuildConfig.VERSION_CODE?"First Draft Pocket "+fresh.appVersionName+" is available. Tap Update to install.":"First Draft Pocket is up to date ("+BuildConfig.VERSION_NAME+").",100);else emit();});}catch(Exception ignored){if(manual)main.post(()->{if(!destroyed&&manifest==source)update("Could not check for updates. Keep Windows Studio open on the same Wi-Fi, then retry.",-1);});}finally{main.post(()->updateCheckInFlight=false);}});
    }
    private long nextOfflinePoll;
    private void exchangeTransport(){
        checkForUpdate(false);checkRoutes();
        if(!desktopOnline&&android.os.SystemClock.elapsedRealtime()<nextOfflinePoll)return;
        nextOfflinePoll=android.os.SystemClock.elapsedRealtime()+4000;
        SessionClient.Manifest current=manifest;if(current==null||player==null||transportPollInFlight)return;transportPollInFlight=true;double seconds=player.getCurrentPosition()/1000.0;boolean playing=player.isPlaying();
        long revision=lastDesktopTransportRevision;controls.execute(()->{try{SessionClient.Transport state=SessionClient.sendControl(current,"clock",seconds,playing,revision,clientId,performer);acceptDesktopTransport(current,state);}catch(Exception error){Log.d("FirstDraftPocket","Desktop transport temporarily unavailable: "+message(error));markDesktopOffline(error);}finally{main.post(()->transportPollInFlight=false);}});
    }
    private void acceptDesktopTransport(SessionClient.Manifest source,SessionClient.Transport state){
        main.post(()->{if(manifest!=source||player==null||capture.isCapturing())return;if(!lastPrimary.equals(source.baseUrl))rememberRoutes(source);if(!state.targetId.isEmpty()&&!state.targetId.equals(source.targetId)){followDesktop(source,state.targetId);return;}if(localChoice&&state.targetId.equals(currentSong()))localChoice=false;boolean restoring=library!=null&&(!desktopOnline||desktopInstance.isEmpty());if(!state.instanceId.equals(desktopInstance)){desktopInstance=state.instanceId;lastDesktopTransportRevision=-1;}boolean reconnected=!desktopOnline;markDesktopOnline();if(state.revision<=lastDesktopTransportRevision){if(reconnected)emit();return;}lastDesktopTransportRevision=state.revision;if((restoring||isLooping())&&player.isPlaying())return;if(capture!=null&&capture.isCapturing()){emit();return;}int target=(int)Math.max(0,Math.min(player.getDuration(),Math.round(state.position*1000)));if(preview!=null&&state.revision>0)endPreview();if(Math.abs(player.getCurrentPosition()-target)>70)player.seekTo(target);if(state.playing&&!player.isPlaying())player.start();else if(!state.playing&&player.isPlaying())player.pause();syncTracks(true);emit();});
    }
    private void markDesktopOnline(){lastDesktopContact=System.currentTimeMillis();controlFailures=0;if(desktopOnline)return;desktopOnline=true;PocketLog.write("desktop-reconnected","route="+(manifest==null?"none":route(manifest)));if(capture==null||!capture.isCapturing())status="Desktop reconnected · session ready";retryPending();}
    private void markDesktopOffline(Exception error){main.post(()->{controlFailures++;if(controlFailures<3||!desktopOnline)return;desktopOnline=false;PocketLog.write("desktop-disconnected","failures="+controlFailures+" message="+message(error));if(capture==null||!capture.isCapturing())status="Desktop reconnecting · playback and recording stay local";emit();});}
    String diagnosticReport(){long age=lastDesktopContact==0?-1:System.currentTimeMillis()-lastDesktopContact;String summary="ready="+(manifest!=null)+" desktopOnline="+desktopOnline+" route="+(manifest==null?"none":route(manifest))+" target="+(manifest==null?"none":shortId(manifest.targetId))+" pending="+snapshot().pending+" recording="+(capture!=null&&capture.isCapturing())+" recordingMode="+recordingMode+" aecAvailable="+(capture!=null&&capture.aecAvailable())+" aecEnabled="+(capture!=null&&capture.aecEnabled())+" audioSource="+(capture==null?-1:capture.audioSource())+" lastDesktopContactMs="+age;return PocketLog.report(this,summary);}
    Snapshot snapshot() {
        int position=player==null?0:player.getCurrentPosition(),duration=player==null?0:player.getDuration();
        List<String> labels=new ArrayList<>();List<Boolean> muted=new ArrayList<>(),solo=new ArrayList<>();List<Double> starts=new ArrayList<>(),durations=new ArrayList<>();labels.add("Instrumental");muted.add(beatMuted);solo.add(beatSolo);for(TrackPlayer track:trackPlayers){labels.add(track.asset.label);muted.add(track.muted);solo.add(track.solo);starts.add(track.asset.start);durations.add(track.asset.duration>0?track.asset.duration:track.player.getDuration()/1000.0);}if(latestPlayer!=null){labels.add("Latest phone take");muted.add(latestMuted);solo.add(latestSolo);starts.add(latestPressedAt);durations.add(latestPlayer.getDuration()/1000.0);}SessionClient.Manifest offered=updateManifest!=null?updateManifest:manifest;boolean update=offered!=null&&offered.appVersionCode>BuildConfig.VERSION_CODE&&!offered.appUrl.isBlank();boolean[] muteValues=new boolean[muted.size()],soloValues=new boolean[solo.size()];for(int i=0;i<muted.size();i++){muteValues[i]=muted.get(i);soloValues[i]=solo.get(i);}double[] startValues=new double[starts.size()],durationValues=new double[durations.size()];for(int i=0;i<starts.size();i++){startValues[i]=starts.get(i);durationValues[i]=durations.get(i);}String aec=!capture.isCapturing()?"Microphone off · tap Record to start":recordingMode.equals("speaker_clean")?"VOICE PRESERVED · CLEANUP ON DESKTOP":recordingMode.equals("headphones")?"AEC OFF · HEADPHONES":capture.audioSource()==android.media.MediaRecorder.AudioSource.UNPROCESSED?"Raw microphone input":"Raw unavailable · using standard microphone";return new Snapshot(status,title,lyrics,performer,coverPath,manifest==null?"":route(manifest),recordingMode,aec,offered==null?"":offered.appVersionName,progress,position,duration,pendingCount,takeMode,labels.toArray(new String[0]),muteValues,soloValues,studioBpm,startValues,durationValues,manifest!=null,player!=null&&player.isPlaying(),capture!=null&&capture.isCapturing(),update,desktopOnline,latestCleanFile!=null&&latestCleanFile.isFile(),latestUseClean,cleanQuality,cleanReductionDb,echoDelayMs,latestPlayer!=null,latestEffectAvailable);
    }
    private final Runnable tick=new Runnable(){@Override public void run(){
        if(capture.isCapturing()){
            if(player!=null&&loopClock!=null&&activeTo>activeFrom)
                loopClock.sample(capture.frames(),player.presented,capture.firstSampleNs(),player.songOrigin);
        }else{
            if(player!=null&&takeMode==1&&player.getCurrentPosition()>=reviewEnd*1000){
                takeMode=2;syncTracks(true);
            }
            if(library==null||!library.standalone){exchangeTransport();syncStudio();}
        }
        if(listener!=null&&player!=null&&(player.isPlaying()||capture.isCapturing()))emit();
        main.postDelayed(this,120);
    }};
    private void update(String next,int nextProgress){main.post(()->{status=next;progress=nextProgress;emit();});}
    private void emit(){
        if(destroyed)return;if(listener!=null)listener.changed(snapshot());String notice=capture!=null&&capture.isCapturing()?"Recording safely on phone":status;boolean ongoing=capture!=null&&capture.isCapturing();
        if(!notice.equals(lastNotificationText)||ongoing!=lastNotificationOngoing){lastNotificationText=notice;lastNotificationOngoing=ongoing;NotificationManager manager=(NotificationManager)getSystemService(NOTIFICATION_SERVICE);manager.notify(41,notification(notice));}
    }
    @Override public void onDestroy() {
        LibraryJob.studioOpen=false;destroyed=true;pairGeneration++;
        PocketLog.write("app-stop","recording="+(capture!=null&&capture.isCapturing())+" pending="+snapshot().pending);
        main.removeCallbacksAndMessages(null);
        try { if(capture!=null&&capture.isCapturing())capture.stopTake(); } catch(Exception ignored) {}
        if(capture!=null)capture.release();releasePlayers();catalogThread.shutdownNow();recordingIO.shutdown();network.shutdownNow();vocals.shutdownNow();updates.shutdownNow();controls.shutdown();if(wakeLock!=null&&wakeLock.isHeld())wakeLock.release();super.onDestroy();
    }
    private LocalAudio media(File file)throws Exception{return LocalAudio.read(file);}
    private void prepareLatest(File take,double pressedAt,double preRoll)throws Exception{latestPressedAt=pressedAt;latestPreRoll=preRoll;latestTakeId=take.getName().replaceFirst("\\.wav$","");File folder=new File(getFilesDir(),"sessions/"+safe(manifest.targetId)),copy=new File(folder,"latest-phone-take.wav");try(FileInputStream input=new FileInputStream(take);FileOutputStream output=new FileOutputStream(copy,false)){byte[] bytes=new byte[64*1024];int n;while((n=input.read(bytes))>=0)output.write(bytes,0,n);}latestOriginalFile=copy;latestCleanFile=null;latestUseClean=false;latestEffectAvailable=false;cleanQuality=0;cleanReductionDb=echoDelayMs=0;loadLatestVersion();}
    private void loadLatestVersion()throws Exception{
        File selected=latestUseClean&&latestCleanFile!=null&&latestCleanFile.isFile()?latestCleanFile:latestOriginalFile;
        if(selected!=null&&selected.isFile())latestPlayer=media(selected);
    }
    private void syncTracks(boolean force){
        if(player==null)return;
        applyMixerVolumes();
        if(capture.isCapturing()||allMuted||beatLoop()){player.tracks();return;}
        List<StudioOutput.Clip> clips=new ArrayList<>();
        for(TrackPlayer t:trackPlayers){
            SessionClient.Asset a=t.asset;
            if((takeMode==2||preview==t)&&a.enabled&&!isMuted(a.id))
                clips.add(new StudioOutput.Clip(t.player,a.start,a.sourceOffset,a.duration));
        }
        if(latestPlayer!=null&&!isMuted(latestTakeId)&&(takeMode==1||takeMode==2))
            clips.add(new StudioOutput.Clip(latestPlayer,latestPressedAt,latestPreRoll,0));
        player.tracks(clips.toArray(new StudioOutput.Clip[0]));
    }

    private void applyMixerVolumes(){
        // Keep relative PC levels when a fader exceeds the Android player limit of 1.
        float max=Math.max(1,beatGain);
        for(TrackPlayer track:trackPlayers)if(!allMuted&&!track.muted&&!isMuted(track.asset.id)&&(track==preview||takeMode==2))max=Math.max(max,(float)track.asset.gain);
        boolean recording=capture!=null&&capture.isCapturing();boolean anySolo=beatSolo||latestSolo;for(TrackPlayer track:trackPlayers)anySolo|=track.solo;float beat=recording?1:allMuted?beatGain/max:(beatMuted||anySolo&&!beatSolo)?0:beatGain/max;if(player!=null)player.setVolume(beat,beat);for(TrackPlayer track:trackPlayers){float gain=(track.muted||anySolo&&!track.solo)?0:(float)(track.asset.gain/max);track.player.setVolume(gain,gain);}if(latestPlayer!=null){float gain=(latestMuted||anySolo&&!latestSolo)?0:1/max;latestPlayer.setVolume(gain,gain);}}
    private void pauseTracks(){if(player!=null)player.tracks();}
    private void releasePlayers(){
        stopVoice();if(player!=null)player.release();
        endPreview();requestedWriting="";player=null;latestPlayer=null;trackPlayers.clear();
    }

    private static final class TrackPlayer{final SessionClient.Asset asset;final LocalAudio player;boolean muted,solo;TrackPlayer(SessionClient.Asset asset,LocalAudio player){this.asset=asset;this.player=player;}}
    private void createChannel(){NotificationChannel channel=new NotificationChannel("pocket_studio","First Draft Pocket",NotificationManager.IMPORTANCE_LOW);channel.setDescription("Keeps local playback, recording and take recovery active.");((NotificationManager)getSystemService(NOTIFICATION_SERVICE)).createNotificationChannel(channel);}
    private Notification notification(String text){return new Notification.Builder(this,"pocket_studio").setSmallIcon(R.drawable.ic_notification).setContentTitle("First Draft Pocket").setContentText(text).setOngoing(capture!=null&&capture.isCapturing()).build();}
    private static int percent(long done,long total){return total<=0?-1:(int)Math.max(0,Math.min(100,done*100/total));}
    private static String route(SessionClient.Manifest value){return value.baseUrl.startsWith("http://")?"direct-wifi":"internet-fallback";}
    private static String endpoint(String value){try{java.net.URI uri=java.net.URI.create(value==null?"":value.trim());return (uri.getScheme()==null?"?":uri.getScheme())+"://"+(uri.getHost()==null?"?":uri.getHost());}catch(Exception ignored){return "invalid";}}
    private static String shortId(String value){return value==null||value.isBlank()?"none":value.substring(0,Math.min(8,value.length()));}
    private static String safe(String value){return value==null?"session":value.replaceAll("[^A-Za-z0-9_-]","");}
    private static String message(Exception error){return error.getMessage()==null?error.getClass().getSimpleName():error.getMessage();}
    private static String readText(File file)throws Exception{try(FileInputStream input=new FileInputStream(file);ByteArrayOutputStream output=new ByteArrayOutputStream()){byte[] buffer=new byte[8192];int count;while((count=input.read(buffer))>=0)output.write(buffer,0,count);return new String(output.toByteArray(),StandardCharsets.UTF_8);}}
    private static void writeText(File file,String value)throws Exception{File parent=file.getParentFile();if(parent!=null&&!parent.isDirectory())parent.mkdirs();try(FileOutputStream output=new FileOutputStream(file,false)){output.write(value.getBytes(StandardCharsets.UTF_8));output.getFD().sync();}}
}
