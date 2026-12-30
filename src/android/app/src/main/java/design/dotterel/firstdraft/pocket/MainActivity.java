package design.dotterel.firstdraft.pocket;
import android.Manifest;
import android.app.Dialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.provider.Settings;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.View;
import android.view.Window;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.GridLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.ArrayAdapter;
import android.widget.AdapterView;
import android.text.TextUtils;
import android.view.inputmethod.InputMethodManager;
import android.widget.TextView;
import androidx.activity.ComponentActivity;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import androidx.core.content.FileProvider;
import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowCompat;
import androidx.core.view.WindowInsetsCompat;
import com.journeyapps.barcodescanner.ScanContract;
import com.journeyapps.barcodescanner.ScanIntentResult;
import com.journeyapps.barcodescanner.ScanOptions;
import java.io.File;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
public final class MainActivity extends ComponentActivity implements StudioService.Listener {
    private final int bg=Color.rgb(9,14,12),panel=Color.rgb(21,29,25),raised=Color.rgb(34,43,39),line=Color.rgb(54,65,60),text=Color.rgb(245,246,242),muted=Color.rgb(151,161,155),mint=Color.rgb(111,220,163),amber=Color.rgb(230,153,55),red=Color.rgb(239,77,87);
    private StudioService service;private String pendingUrl="",mixerKey="",lastCover="";private LinearLayout updateNotice;private TextView updateNoticeText;private Button updateNoticeInstall;private File pendingUpdate;private EditText session,performer;private TextView state,title,time,pending,connection,bpmView,takeIndicator,echoStatus,cleanScore;private ProgressBar progress;private ImageView cover;private Button play,record,update,loopButton,loopMenu;private LinearLayout pairPanel,mixerList,recordDock;private FrameLayout pages;private TakeTimelineView timeline;private final Button[] modeButtons=new Button[3],recordModeButtons=new Button[3];private final List<Button> muteButtons=new ArrayList<>(),soloButtons=new ArrayList<>();private boolean bound,editingName;
    private StudioService.Snapshot lastSnapshot;
    private View playerView,bottomNavigation;
    private final View[] studioViews=new View[5];
    private final Button[] studioTabs=new Button[5];
    private LinearLayout reviewCard;
    private TextView studioHint,modeHint,mixerHint;
    private Button settingsOpen,reviewLatest,originalVersion,processedVersion;

    private boolean pairExpanded;
    private int studioTab;
    private final ActivityResultLauncher<ScanOptions> qrScanner=registerForActivityResult(new ScanContract(),this::scanned);
    private final ActivityResultLauncher<String[]> permissionRequest=registerForActivityResult(new ActivityResultContracts.RequestMultiplePermissions(),result->{if(!hasMic())state.setText("Microphone permission is required to record.");else if(service!=null&&lastSnapshot!=null&&lastSnapshot.ready&&!lastSnapshot.recording)service.toggleRecord();});
    private final ServiceConnection connectionService=new ServiceConnection(){@Override public void onServiceConnected(ComponentName name,IBinder binder){service=((StudioService.LocalBinder)binder).service();service.setListener(MainActivity.this);pairPending();service.checkOnOpen();}@Override public void onServiceDisconnected(ComponentName name){service=null;state.setText("Studio disconnected · reopen First Draft Pocket.");}};
    @Override public void onCreate(Bundle saved){super.onCreate(saved);Window window=getWindow();WindowCompat.setDecorFitsSystemWindows(window,false);window.setStatusBarColor(Color.TRANSPARENT);window.setNavigationBarColor(Color.TRANSPARENT);window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);buildUi();if(saved!=null){exportId=saved.getString("exportId","");pairExpanded=saved.getBoolean("pairExpanded");showStudioTab(Math.max(0,Math.min(4,saved.getInt("studioTab"))));}if(saved==null){readDeepLink(getIntent());}startAndBind();}
    @Override protected void onSaveInstanceState(Bundle saved){saved.putString("exportId",exportId);saved.putInt("studioTab",studioTab);saved.putBoolean("pairExpanded",pairExpanded);super.onSaveInstanceState(saved);}
    @Override protected void onNewIntent(Intent intent){super.onNewIntent(intent);setIntent(intent);readDeepLink(intent);if(service!=null&&!pendingUrl.isEmpty()){String value=pendingUrl;pendingUrl="";session.setText(value);service.pair(value);}}
    @Override protected void onResume(){super.onResume();foreground=true;if(service!=null)service.checkOnOpen();if(pendingUpdate!=null&&lastSnapshot!=null&&!lastSnapshot.recording&&getPackageManager().canRequestPackageInstalls()&&!lastSnapshot.playing&&!lastSnapshot.updateVersion.equals(getSharedPreferences("updates",MODE_PRIVATE).getString("dismissedVersion","")))installUpdate(pendingUpdate);}
    @Override protected void onDestroy(){if(service!=null)service.setListener(null);if(bound)try{unbindService(connectionService);}catch(Exception ignored){}super.onDestroy();}
    private static boolean isPairLink(Uri uri){return uri!=null&&"pair".equals(uri.getHost())&&("firstdraft".equals(uri.getScheme())||"marginnmix".equals(uri.getScheme()));}
    private void readDeepLink(Intent intent){Uri data=intent.getData();if(isPairLink(data))acceptSession(data.toString());}
    private boolean hasMic(){return checkSelfPermission(Manifest.permission.RECORD_AUDIO)==PackageManager.PERMISSION_GRANTED;}
    private void requestPermissionsIfNeeded(){List<String> permissions=new ArrayList<>();if(!hasMic())permissions.add(Manifest.permission.RECORD_AUDIO);if(Build.VERSION.SDK_INT>=33&&checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)permissions.add(Manifest.permission.POST_NOTIFICATIONS);if(!permissions.isEmpty())permissionRequest.launch(permissions.toArray(new String[0]));}
    private void startAndBind(){if(bound)return;Intent intent=new Intent(this,StudioService.class);startForegroundService(intent);bound=bindService(intent,connectionService,Context.BIND_AUTO_CREATE);}
    private final ActivityResultLauncher<String[]> pickAudio=registerForActivityResult(
        new ActivityResultContracts.OpenDocument(),uri->{
            if(uri!=null&&service!=null){showStudioTab(0);service.importBeat(uri);}
        });
    private Button importButton(){
        Button add=button("+  Import instrumental",raised);
        add.setOnClickListener(v->{
            if(lastSnapshot!=null&&lastSnapshot.recording){toast("Save this take before importing.");return;}
            pickAudio.launch(new String[]{"audio/*"});
        });
        return add;
    }
    private void scanSession(){qrScanner.launch(new ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setPrompt("Scan the QR in First Draft Studio").setBeepEnabled(false).setOrientationLocked(false));}
    private void scanned(ScanIntentResult result){if(result.getContents()!=null){pairExpanded=false;acceptSession(result.getContents());}else state.setText("Scan cancelled · scan again whenever you are ready.");}
    private void acceptSession(String raw){String value=raw==null?"":raw.trim();try{Uri uri=Uri.parse(value);if(isPairLink(uri))value=uri.getQueryParameter("url");}catch(Exception ignored){}if(value==null||value.isBlank()){state.setText("That QR does not contain a First Draft Pocket session.");return;}pendingUrl=value;session.setText(value);startAndBind();pairPending();}
    private void pairPending(){if(service==null||pendingUrl.isEmpty())return;String value=pendingUrl;pendingUrl="";service.pair(value);}
    private void buildUi(){
        LinearLayout root=column();root.setBackgroundColor(bg);
        ViewCompat.setOnApplyWindowInsetsListener(root,(view,insets)->{Insets bars=insets.getInsets(WindowInsetsCompat.Type.systemBars());Insets ime=insets.getInsets(WindowInsetsCompat.Type.ime());view.setPadding(dp(16),bars.top+dp(4),dp(16),Math.max(bars.bottom,ime.bottom)+dp(4));boolean typing=ime.bottom>bars.bottom;if(playerView!=null)playerView.setVisibility(typing?View.GONE:View.VISIBLE);if(bottomNavigation!=null)bottomNavigation.setVisibility(typing?View.GONE:View.VISIBLE);return insets;});
        LinearLayout top=row();top.setGravity(Gravity.CENTER_VERTICAL);
        ImageView logo=new ImageView(this);logo.setImageResource(R.drawable.first_draft_23);
        logo.setScaleType(ImageView.ScaleType.FIT_START);logo.setContentDescription("First Draft Pocket");
        top.addView(logo,new LinearLayout.LayoutParams(0,dp(52),1));
        settingsOpen=icon("","Settings");settingsOpen.setCompoundDrawablesWithIntrinsicBounds(R.drawable.ic_settings,0,0,0);settingsOpen.setPadding(dp(12),0,dp(12),0);settingsOpen.setOnClickListener(v->openStudioTab(2));top.addView(settingsOpen,new LinearLayout.LayoutParams(dp(48),dp(48)));
        root.addView(top,new LinearLayout.LayoutParams(-1,dp(56)));
        LinearLayout statusRow=row();statusRow.setGravity(Gravity.CENTER_VERTICAL);connection=label("●",12,muted);connection.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);statusRow.addView(connection,new LinearLayout.LayoutParams(dp(20),-2));state=label("Pair with your desktop to start a song",12,muted);state.setMaxLines(2);state.setEllipsize(TextUtils.TruncateAt.END);statusRow.addView(state,new LinearLayout.LayoutParams(0,-2,1));root.addView(statusRow,box(-1,-2,dp(6),dp(4),0,0));
        progress=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);progress.setMax(100);progress.setProgressTintList(ColorStateList.valueOf(mint));root.addView(progress,box(-1,dp(3),0,dp(4),0,0));pending=label("",13,mint);pending.setOnClickListener(v->showQueue());pending.setPadding(0,dp(6),0,dp(6));pending.setVisibility(View.GONE);root.addView(pending,box(-1,-2,0,dp(4),0,0));
        updateNotice=column();updateNotice.setPadding(dp(12),dp(8),dp(12),dp(8));updateNotice.setBackground(round(panel,12));updateNoticeText=label("",13,text);updateNoticeText.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);updateNotice.addView(updateNoticeText);LinearLayout updateActions=row();updateNoticeInstall=button("Update",mint);updateNoticeInstall.setTextColor(Color.BLACK);updateNoticeInstall.setOnClickListener(v->{if(pendingUpdate!=null)installUpdate(pendingUpdate);else if(service!=null)service.downloadUpdate();});Button updateLater=button("Later",Color.TRANSPARENT);updateLater.setOnClickListener(v->{if(lastSnapshot!=null)getSharedPreferences("updates",MODE_PRIVATE).edit().putString("dismissedVersion",lastSnapshot.updateVersion).apply();updateNotice.setVisibility(View.GONE);});updateActions.addView(updateNoticeInstall,new LinearLayout.LayoutParams(0,dp(44),1));updateActions.addView(updateLater,new LinearLayout.LayoutParams(0,dp(44),1));updateNotice.addView(updateActions);updateNotice.setVisibility(View.GONE);root.addView(updateNotice,box(-1,-2,dp(6),0,0,0));
        pages=new FrameLayout(this);root.addView(pages,new LinearLayout.LayoutParams(-1,0,1));pages.addView(studioPage(),new FrameLayout.LayoutParams(-1,-1));
        recordDock=row();
        loopButton=button("↻  Loop beat",raised);
        loopButton.setOnClickListener(v->{if(service!=null)service.setBeatLoop(service.isLooping()?-1:0);});
        loopMenu=icon("⌄","Choose a loop for recording takes");loopMenu.setOnClickListener(v->loopOptions());
        recordDock.addView(loopButton,box(dp(94),dp(56),0,0,0,dp(3)));
        recordDock.addView(loopMenu,box(dp(44),dp(56),0,0,0,dp(7)));
        record=button("●  TAP TO RECORD",red);record.setTextSize(15);record.setTypeface(Typeface.DEFAULT_BOLD);record.setOnClickListener(v->{v.performHapticFeedback(HapticFeedbackConstants.CONFIRM);savePerformer();if(!hasMic()){requestPermissionsIfNeeded();return;}if(service!=null){service.toggleRecord();}});record.setLongClickable(false);record.setOnLongClickListener(v->true);recordDock.addView(record,new LinearLayout.LayoutParams(0,dp(56),1));root.addView(recordDock,box(-1,dp(56),dp(8),0,0,0));
        playerView=playerCard();root.addView(playerView,box(-1,dp(116),dp(8),0,0,0));bottomNavigation=dock();root.addView(bottomNavigation,box(-1,dp(64),dp(8),0,0,0));setContentView(root);showStudioTab(0);ViewCompat.requestApplyInsets(root);
    }
    private View studioPage(){
        FrameLayout studio=new FrameLayout(this);studioViews[0]=recordPage();studioViews[1]=lyricsPage();studioViews[2]=settingsPage();studioViews[3]=mixerPage();studioViews[4]=sessionPage();for(View view:studioViews)studio.addView(view,new FrameLayout.LayoutParams(-1,-1));return studio;
    }
    private Button chooseBeat,chooseTake,pairStudio,disconnect,retryVocals;
    private LinearLayout versions;
    private String autoVersion="";
    private boolean foreground;
    @Override protected void onPause(){foreground=false;super.onPause();}
    private void browseStudio(boolean songs){
        if(service==null)return;
        service.browse(data->{
            if(!foreground||isFinishing()||isDestroyed())return;
            org.json.JSONArray list=data.optJSONArray(songs?"songs":"takes");
            if(list==null||list.length()==0){
                state.setText(list==null?"Update First Draft on Windows.":songs?"No instrumentals in Studio.":"No takes yet for this beat.");
                return;
            }
            String[] labels=new String[list.length()];
            for(int i=0;i<labels.length;i++){
                org.json.JSONObject item=list.optJSONObject(i);
                double bpm=item.optDouble("bpm",0);
                labels[i]=(item.optBoolean("active")?"✓  ":"")+item.optString("name")+(item.optBoolean("orphan")?" · Phone only":"")+
                    (songs?(bpm>0?String.format(Locale.ROOT,"  ·  %.1f BPM",bpm):""):(item.optBoolean("included")?"  ·  In song":""));
            }
            String current=service.currentSong();
            new android.app.AlertDialog.Builder(this,android.R.style.Theme_Material_Dialog_Alert)
                .setTitle(songs?(lastSnapshot.desktopOnline?"Open on phone and PC":"Offline instrumentals"):"Play a take with the beat")
                .setItems(labels,(dialog,index)->{
                    if(service==null||!current.equals(service.currentSong()))return;
                    org.json.JSONObject item=list.optJSONObject(index);
                    if(songs){showStudioTab(0);service.openSong(item.optString("id"));}
                    else{showStudioTab(0);service.playTake(item.optString("id"),item.optString("writingId",""));}
                }).setNegativeButton("Cancel",null).show();
        });
    }
    private void showQueue(){
        if(service==null)return;
        service.queue((names,ids)->{
            if(!foreground||isFinishing()||isDestroyed())return;
            new android.app.AlertDialog.Builder(this,android.R.style.Theme_Material_Dialog_Alert)
                .setTitle("Pending takes · open song to sync")
                .setItems(names,(dialog,index)->{if(service!=null)service.retrySong(ids[index]);})
                .setNegativeButton("Close",null).show();
        });
    }
    private LinearLayout takeRows;
    private TextView takeCount;
    private Button muteAll;
    private Button takeAction(int drawable,String description,int color){
        Button action=icon("",description);
        android.graphics.drawable.Drawable image=getDrawable(drawable).mutate();
        image.setTint(color);
        action.setCompoundDrawablesWithIntrinsicBounds(image,null,null,null);
        action.setPadding(dp(13),0,dp(13),0);
        action.setTooltipText(description);
        return action;
    }
    private android.app.AlertDialog.Builder takeDialog(String title){
        return new android.app.AlertDialog.Builder(this,android.R.style.Theme_Material_Dialog_Alert).setTitle(title);
    }
    private void confirmTrash(String id,String name,String revision){
        takeDialog("Move “"+name+"” to Trash?")
            .setMessage("This removes the take from this song on both devices. You can restore it from Trash on Windows.")
            .setNegativeButton("Cancel",null)
            .setPositiveButton("Move to Trash",(d,w)->{
                if(service!=null)service.editTake("trashTake",id,revision,"",-1);
            }).show();
    }
    private boolean dragging;
    private ScrollView takeScroll;
    private void installDrag(View row,String id,String name,String revision,int index){
        class Drag implements View.OnTouchListener, View.OnLongClickListener,Runnable {
            float down,y;
            int target=index;
            boolean held,moved;
            public boolean onLongClick(View v){
                if(service==null||lastSnapshot==null||lastSnapshot.recording)return false;
                held=dragging=true;
                row.getParent().requestDisallowInterceptTouchEvent(true);
                row.setTranslationZ(dp(10));row.setAlpha(.9f);row.setPressed(false);
                row.postOnAnimation(this);
                return true;
            }
            public boolean onTouch(View v,android.view.MotionEvent event){
                int action=event.getActionMasked();
                y=event.getRawY();
                if(action==android.view.MotionEvent.ACTION_DOWN){down=y;moved=false;target=index;}
                if(!held)return false;
                if(Math.abs(y-down)>dp(7))moved=true;
                if(action==android.view.MotionEvent.ACTION_UP||action==android.view.MotionEvent.ACTION_CANCEL){
                    held=dragging=false;row.removeCallbacks(this);
                    row.getParent().requestDisallowInterceptTouchEvent(false);
                    row.setTranslationZ(0);row.setAlpha(1);row.setPressed(false);
                    for(int i=0;i<takeRows.getChildCount();i++)takeRows.getChildAt(i).animate().translationY(0).setDuration(100);
                    if(action==android.view.MotionEvent.ACTION_UP&&service!=null&&revision.equals(service.takeRevision)){
                        if(!moved)renameTake(id,name,revision);
                        else if(target!=index)service.editTake("moveTake",id,revision,"",target);
                    }
                    if(lastSnapshot!=null)renderTakes(lastSnapshot);
                }
                return true;
            }
            public void run(){
                if(!held||!row.isAttachedToWindow()){dragging=false;return;}
                if(moved){
                    int[] xy=new int[2];takeScroll.getLocationOnScreen(xy);
                    int step=dp(9);
                    if(y<xy[1]+dp(50))takeScroll.scrollBy(0,-step);
                    if(y>xy[1]+takeScroll.getHeight()-dp(50))takeScroll.scrollBy(0,step);
                    takeRows.getLocationOnScreen(xy);
                    int pitch=row.getHeight()+dp(7);
                    float shift=y-xy[1]-row.getTop()-row.getHeight()/2f;
                    row.setTranslationY(shift);
                    int to=Math.max(0,Math.min(takeRows.getChildCount()-1,index+Math.round(shift/pitch)));
                    if(to!=target){
                        target=to;
                        for(int i=0;i<takeRows.getChildCount();i++){
                            if(i==index)continue;
                            int amount=i>index&&i<=to?-pitch:i<index&&i>=to?pitch:0;
                            takeRows.getChildAt(i).animate().translationY(amount).setDuration(105);
                        }
                    }
                }
                row.postOnAnimation(this);
            }
        }
        Drag drag=new Drag();row.setOnTouchListener(drag);row.setOnLongClickListener(drag);
    }
    private void chooseWriting(String id,String revision){
        org.json.JSONArray pages=service.book;
        String[] names=new String[pages.length()];
        for(int i=0;i<names.length;i++)names[i]=pages.optJSONObject(i).optString("title");
        takeDialog("Assign lyrics").setItems(names,(d,i)->{
            if(service!=null)service.editTake("assignTake",id,revision,pages.optJSONObject(i).optString("id"),-1);
        }).setNegativeButton("Cancel",null).show();
    }
    private void renameTake(String id,String name,String revision){
        EditText input=new EditText(this);
                input.setSingleLine(true);input.setText(name);input.selectAll();
                input.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(80)});
                LinearLayout form=column();form.setPadding(dp(16),0,dp(16),0);
                form.addView(label("Rename take",13,muted));form.addView(input);
                Button voice=button("Save to Voice Stash…",raised);
                form.addView(voice,box(-1,dp(44),dp(8),0,0,0));
                android.app.AlertDialog edit=takeDialog("Take options").setView(form)
                    .setNeutralButton(service.book.length()>0?"Lyrics":null,(d,w)->chooseWriting(id,revision)).setNegativeButton("Cancel",null).setPositiveButton("Save",null).create();
                voice.setOnClickListener(v->{
                    if(service==null||!revision.equals(service.takeRevision)){edit.dismiss();return;}
                    for(int k=0;k<service.takes.length();k++){
                        org.json.JSONObject take=service.takes.optJSONObject(k);
                        if(take.optString("id").equals(id)){edit.dismiss();stashPanel.fromTake(take);return;}
                    }
                });
                edit.setOnShowListener(d->{
                    input.setHint("Take name");input.setContentDescription("Rename take");
                    input.requestFocus();
                    edit.getButton(android.app.AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
                        String value=input.getText().toString().trim();
                        if(value.isEmpty()){input.setError("Enter a name");return;}
                        if(service!=null&&!value.equals(name))service.editTake("renameTake",id,revision,value,-1);
                        edit.dismiss();
                    });
                });
                edit.getWindow().setSoftInputMode(android.view.WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN);
                edit.show();
    }
    private String rowsKey="";
    private View recordPage(){
        LinearLayout body=pageBody();
        takeCount=eyebrow("TAKES",mint);
        LinearLayout bar=row();bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.addView(takeCount,new LinearLayout.LayoutParams(0,-2,1));
        muteAll=button("Mute all",raised);
        muteAll.setOnClickListener(v->{if(service!=null)service.toggleMuteAll();});
        bar.addView(muteAll,new LinearLayout.LayoutParams(-2,dp(48)));
        body.addView(bar,box(-1,-2,0,0,dp(4),0));
        takeRows=column();body.addView(takeRows,box(-1,-2,dp(6),0,0,0));
        takeScroll=scrolling(body);return takeScroll;
    }
    private void renderTakes(StudioService.Snapshot snapshot){
        if(service==null)return;
        if(dragging)return;
        muteAll.setEnabled(snapshot.ready);
        String key=service.muteRevision+"|"+service.editingTake+"|"+service.currentSong()+"|"+service.takeRevision+"|"+service.loopId+"|"+service.loadingId+
            "|"+service.loopMuted()+"|"+snapshot.recording+"|"+snapshot.ready+"|"+snapshot.desktopOnline+"|"+service.studioConnected;
        if(key.equals(rowsKey))return;
        rowsKey=key;
        muteAll.setText(service.allMuted?"Unmute all":"Mute all");
        muteAll.setBackground(round(service.allMuted?mint:raised,12));
        muteAll.setTextColor(service.allMuted?Color.BLACK:text);
        takeRows.removeAllViews();
        org.json.JSONArray list=service.takes;
        takeCount.setText("TAKES   "+list.length());
        if(list.length()==0){
            if(!snapshot.ready||!snapshot.desktopOnline){
                Button connect=button(snapshot.ready?"Open Session":"Scan desktop QR",snapshot.ready?raised:mint);
                if(snapshot.ready)connect.setOnClickListener(v->showStudioTab(4));
                else {
                    connect.setTextColor(Color.BLACK);
                    connect.setOnClickListener(v->scanSession());
                }
                takeRows.addView(connect,box(-1,dp(48),dp(8),0,0,0));
                if(!snapshot.ready)takeRows.addView(importButton(),box(-1,dp(48),dp(8),0,0,0));
            }else takeRows.addView(label(service.studioConnected?"No takes yet":"Waiting for Windows Studio…",14,muted));
            return;
        }
        for(int i=0;i<list.length();i++){
            org.json.JSONObject item=list.optJSONObject(i);
            String id=item.optString("id"),name=item.optString("name"),writing=item.optString("writingId","");
            final int index=i;
            String revision=service.takeRevision,audioId=item.optString("audioId",id);
            boolean active=id.equals(service.loopId),silent=service.isMuted(audioId);
            boolean editable=(snapshot.desktopOnline||service.available())&&!snapshot.recording&&!service.editingTake&&service.loadingId.isEmpty();
            LinearLayout line=row();line.setGravity(Gravity.CENTER_VERTICAL);
            line.setBackground(round(active?Color.rgb(25,62,47):panel,13));
            line.setPadding(dp(8),dp(8),dp(8),dp(8));
            TextView mark=label(active?"■":id.equals(service.loadingId)?"…":"▶",16,active?mint:text);
            mark.setGravity(Gravity.CENTER);line.addView(mark,new LinearLayout.LayoutParams(dp(36),dp(46)));
            LinearLayout info=column();
            TextView title=label(name,15,text);title.setSingleLine();title.setEllipsize(TextUtils.TruncateAt.END);
            title.setTypeface(Typeface.DEFAULT_BOLD);info.addView(title);
            double start=item.optDouble("start",0),length=item.optDouble("duration",0);
            String range=clock((int)(start*1000))+"   ·   "+String.format(Locale.ROOT,"%.1fs",length);
            String tag=active?(service.loopMuted()?"Loop · beat only":"Looping"):item.optBoolean("pending")?"Saved locally":item.optBoolean("included")?"In song":"";
            info.addView(label(range+(tag.isEmpty()?"":"   ·   "+tag),12,active?mint:muted));
            line.addView(info,new LinearLayout.LayoutParams(0,-2,1));
            boolean enabled=!snapshot.recording&&service.loadingId.isEmpty()&&(active||snapshot.desktopOnline||service.available());
            line.setContentDescription((active?"Stop loop ":"Loop ")+name);
            line.setOnClickListener(v->{if(service!=null)service.playTake(id,writing);});
            line.setEnabled(enabled);
            if(editable)installDrag(line,id,name,revision,index);
            Button mute=takeAction(silent?R.drawable.ic_silent:R.drawable.ic_speaker,
                (silent?"Unmute ":"Mute ")+name,silent?Color.BLACK:text);
            if(silent)mute.setBackground(round(mint,12));
            mute.setOnClickListener(v->{if(service!=null)service.toggleTakeMute(audioId);});
            line.addView(mute,new LinearLayout.LayoutParams(dp(48),dp(48)));
            Button trash=takeAction(R.drawable.ic_trash,"Move "+name+" to Trash",Color.rgb(255,154,154));
            trash.setOnClickListener(v->confirmTrash(id,name,revision));
            trash.setEnabled(editable);trash.setAlpha(editable?1f:.4f);
            line.addView(trash,box(dp(48),dp(48),0,0,dp(6),0));
            line.setAlpha(enabled||active?1f:.55f);
            takeRows.addView(line,box(-1,-2,dp(7),0,0,0));
        }
    }
    private TextView storageStatus;
    private Button conflicts;
    private void manageLibrary(){
        if(service==null||service.library==null)return;
        PocketLibrary db=service.library;
        org.json.JSONArray songs=db.songs();
        String[] labels=new String[songs.length()];
        boolean[] saved=new boolean[labels.length];
        for(int i=0;i<labels.length;i++){
            org.json.JSONObject song=songs.optJSONObject(i);
            String id=song.optString("id");
            labels[i]=song.optString("name")+(db.ready(id)?" · Saved":"");
            saved[i]=db.pinned(id);
        }
        takeDialog("Keep offline").setMultiChoiceItems(labels,saved,(dialog,i,yes)->saved[i]=yes)
            .setPositiveButton("Save",(dialog,w)->{
                for(int i=0;i<saved.length;i++)db.pin(songs.optJSONObject(i).optString("id"),saved[i]);
                if(service!=null)service.syncNow();
            }).setNegativeButton("Cancel",null).show();
    }
    private void resolveConflict(){
        if(service==null||service.library==null)return;
        try{
            String pending=service.library.conflict();
            org.json.JSONObject op=new org.json.JSONObject(pending);
            String action=op.optString("action");
            String change=action.equals("trashTake")?"Move to Trash":action.equals("moveTake")?"Reorder":action.equals("assignTake")?"Assign lyrics":"Rename to "+op.optString("name");
            takeDialog("Changes on both devices").setMessage(change+" · "+op.optString("previous")+"\nKeep the Windows version or retry this phone edit?")
                .setPositiveButton("Use phone",(d,w)->{if(service!=null&&pending.equals(service.library.conflict()))service.resolveEdit(true);})
                .setNegativeButton("Keep Windows",(d,w)->{if(service!=null&&pending.equals(service.library.conflict()))service.resolveEdit(false);})
                .setNeutralButton("Later",null).show();
        }catch(Exception ignored){}
    }
    private View sessionPage(){
        LinearLayout body=pageBody();
        LinearLayout card=surface();card.addView(eyebrow("YOUR SESSION",mint));studioHint=label("Start with an instrumental on your desktop. Your phone keeps the beat and your recordings close.",15,text);studioHint.setLineSpacing(0,1.2f);card.addView(studioHint,box(-1,-2,dp(12),0,0,0));chooseBeat=button("Switch instrumental",mint);chooseBeat.setTextColor(Color.BLACK);
        chooseBeat.setOnClickListener(v->browseStudio(true));
        card.addView(chooseBeat,box(-1,dp(48),dp(16),0,0,0));
        card.addView(importButton(),box(-1,dp(48),dp(8),0,0,0));
        chooseTake=button("Browse takes",raised);
        chooseTake.setOnClickListener(v->browseStudio(false));
        card.addView(chooseTake,box(-1,dp(48),dp(8),0,0,0));
        retryVocals=button("Retry missing vocals",raised);
        retryVocals.setOnClickListener(v->{if(service!=null)service.retryVocals();});
        card.addView(retryVocals,box(-1,dp(48),dp(8),0,0,0));
        storageStatus=label("",13,muted);card.addView(storageStatus,box(-1,-2,dp(12),0,0,0));
        Button sync=button("Sync now",raised);sync.setOnClickListener(v->{if(service!=null)service.syncNow();});
        card.addView(sync,box(-1,dp(48),dp(8),0,0,0));
        Button originals=button("Full loop recordings",raised);
        originals.setOnClickListener(v->fullRecordings());
        card.addView(originals,box(-1,dp(48),dp(8),0,0,0));
        Button storage=button("Keep offline",raised);storage.setOnClickListener(v->manageLibrary());
        card.addView(storage,box(-1,dp(48),dp(8),0,0,0));
        conflicts=button("Review changes",raised);conflicts.setOnClickListener(v->resolveConflict());
        card.addView(conflicts,box(-1,dp(48),dp(8),0,0,0));
        disconnect=button("Disconnect and close",Color.TRANSPARENT);
        disconnect.setOnClickListener(v->{
            if(service==null||lastSnapshot==null||lastSnapshot.recording)return;
            service.disconnect();finishAndRemoveTask();
        });
        card.addView(disconnect,box(-1,dp(44),dp(6),0,0,0));
        pairStudio=button("Scan desktop QR",mint);
        pairStudio.setTextColor(Color.BLACK);
        pairStudio.setOnClickListener(v->scanSession());
        card.addView(pairStudio,box(-1,dp(48),dp(16),0,0,0));
        body.addView(card,box(-1,-2,dp(20),0,0,0));
        reviewCard=surface();reviewCard.addView(eyebrow("LATEST PHONE TAKE",mint));reviewLatest=button("Listen to your take",mint);reviewLatest.setTextColor(Color.BLACK);reviewLatest.setOnClickListener(v->{if(service!=null)service.reviewLatest();});reviewCard.addView(reviewLatest,box(-1,dp(48),dp(12),0,0,0));Button versions=button("Playback & take versions",raised);versions.setOnClickListener(v->openStudioTab(3));reviewCard.addView(versions,box(-1,dp(48),dp(8),0,0,0));reviewCard.setVisibility(View.GONE);body.addView(reviewCard,box(-1,-2,dp(12),0,0,0));
return scrolling(body);
    }
    private LinearLayout lyricRows;
    private StashPanel stashPanel;
    private TextView lyricName;
    private String renderedBook="",selectedId="",lastDefault="";
    private int pageIndex;
    private View lyricsPage(){
        LinearLayout body=column(),picker=row();picker.setGravity(Gravity.CENTER_VERTICAL);
        Button prev=button("‹",raised),next=button("›",raised);
        prev.setContentDescription("Previous writing");next.setContentDescription("Next writing");
        prev.setOnClickListener(v->moveWriting(-1));next.setOnClickListener(v->moveWriting(1));
        lyricName=label("Lyrics",16,text);lyricName.setGravity(Gravity.CENTER);
        picker.addView(prev,new LinearLayout.LayoutParams(dp(48),dp(46)));
        picker.addView(lyricName,new LinearLayout.LayoutParams(0,-2,1));
        picker.addView(next,new LinearLayout.LayoutParams(dp(48),dp(46)));
        body.addView(picker,box(-1,-2,dp(8),dp(8),0,0));
        stashPanel=new StashPanel(this);
        body.addView(stashPanel.bar,box(-1,dp(44),0,dp(5),0,0));
        lyricRows=column();body.addView(scrolling(lyricRows),new LinearLayout.LayoutParams(-1,0,1));
        body.addView(stashPanel.drawer,new LinearLayout.LayoutParams(-1,0,1));
        return body;
    }
    private void moveWriting(int step){
        if(service==null||lastSnapshot==null||service.book.length()<2)return;
        pageIndex=Math.floorMod(pageIndex+step,service.book.length());
        selectedId=service.book.optJSONObject(pageIndex).optString("id");
        renderedBook="";renderLyrics(lastSnapshot);
    }
    static String lyricHeading(String title,double originalBpm,int page,int total){
        String tempo="";
        if(Double.isFinite(originalBpm)&&originalBpm>0){
            String value=String.format(Locale.ROOT,"%.1f",originalBpm);
            tempo="  ·  "+(value.endsWith(".0")?value.substring(0,value.length()-2):value)+" BPM";
        }
        return title+tempo+"  ·  "+page+" / "+total;
    }
    private void renderLyrics(StudioService.Snapshot snapshot){
        if(service==null)return;
        if(!service.requestedWriting.isEmpty()){
            selectedId=service.requestedWriting;lastDefault=service.activePage;
            service.requestedWriting="";renderedBook="";
        }
        stashPanel.refresh(service,snapshot);
        String key=service.bookRevision;
        if(key.equals(renderedBook)&&lyricRows.getChildCount()>0)return;
        renderedBook=key;
        org.json.JSONArray book=service.book;
        if(!lastDefault.equals(service.activePage)){selectedId=lastDefault=service.activePage;}
        pageIndex=0;
        for(int i=0;i<book.length();i++)if(book.optJSONObject(i).optString("id").equals(selectedId))pageIndex=i;
        org.json.JSONObject entry=book.optJSONObject(pageIndex);
        service.selectedWriting=entry==null?"":entry.optString("id");
        boolean samePage=stashPanel.page(entry);
        ScrollView scroll=(ScrollView)lyricRows.getParent();
        int scrollY=samePage?scroll.getScrollY():0;
        lyricRows.removeAllViews();
        scroll.scrollTo(0,scrollY);
        String words=entry==null?snapshot.lyrics:entry.optString("text");
        lyricName.setText(entry==null?"Lyrics":lyricHeading(entry.optString("title"),entry.optDouble("originalBpm",0),pageIndex+1,book.length()));
        if(entry==null&&words.isBlank()){lyricRows.addView(label("Link lyrics to this song or a take in Windows Studio.",15,muted));return;}
        org.json.JSONArray lines=entry==null?null:entry.optJSONArray("lines");
        String[] rows=words.split("\n",-1);
        for(int i=0;i<rows.length;i++){
            org.json.JSONObject meta=lines==null?null:lines.optJSONObject(i);
            int count=meta==null?0:meta.optInt("syllables");
            org.json.JSONArray alts=meta==null?null:meta.optJSONArray("alternatives");
            LinearLayout lineRow=row();
            lineRow.addView(label(count>0?String.valueOf(count):"",14,mint),new LinearLayout.LayoutParams(dp(30),-2));
            lineRow.addView(label(rows[i].isEmpty()&&words.isBlank()?"Empty writing":rows[i],18,words.isBlank()?muted:text),new LinearLayout.LayoutParams(0,-2,1));
            lyricRows.addView(lineRow,box(-1,-2,0,0,0,0));
            stashPanel.bindLine(lineRow,i);
            if(alts==null||alts.length()==0)continue;
            TextView toggle=label("ALT "+alts.length()+"  ▾",12,mint);
            lineRow.addView(toggle,box(-2,-2,0,0,dp(6),0));
            LinearLayout options=surface();options.setVisibility(View.GONE);
            for(int j=0;j<alts.length();j++)options.addView(label(alts.optString(j),16,text),box(-1,-2,dp(3),dp(3),0,0));
            lyricRows.addView(options,box(-1,-2,0,dp(6),dp(30),0));
            View.OnClickListener expand=v->{boolean open=options.getVisibility()!=View.VISIBLE;options.setVisibility(open?View.VISIBLE:View.GONE);toggle.setText("ALT "+alts.length()+(open?"  ▴":"  ▾"));};
            toggle.setOnClickListener(expand);
            int at=i;
            lineRow.setOnClickListener(v->{if(stashPanel.choosing())stashPanel.choose(at);else expand.onClick(v);});
        }
        if(samePage)scroll.post(()->scroll.scrollTo(0,scrollY));
    }
    private TextView timingInfo;
    private Button measureTiming;
    private View settingsPage(){
        LinearLayout body=pageBody();body.addView(heading("Settings","Set up once. Get back to the song."));
        LinearLayout identity=surface();identity.addView(eyebrow("NAME ON YOUR TAKES",mint));performer=new EditText(this);performer.setHint("Performer name");performer.setSingleLine();performer.setTextColor(text);performer.setHintTextColor(muted);performer.setBackground(round(raised,12));performer.setPadding(dp(12),0,dp(12),0);performer.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_DONE);performer.setFilters(new android.text.InputFilter[]{new android.text.InputFilter.LengthFilter(60)});performer.setOnFocusChangeListener((v,focus)->{editingName=focus;if(!focus)savePerformer();});performer.setOnEditorActionListener((v,action,event)->{savePerformer();performer.clearFocus();((InputMethodManager)getSystemService(INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(performer.getWindowToken(),0);return true;});identity.addView(performer,box(-1,dp(48),dp(12),0,0,0));body.addView(identity,box(-1,-2,dp(18),0,0,0));
        LinearLayout mic=surface();mic.addView(eyebrow("RECORDING SETUP",amber));mic.addView(label("What are you listening through?",16,text),box(-1,-2,dp(8),0,0,0));
        String[] captureLabels={"Headphones","Speaker · reduce beat spill","Raw microphone"},captureValues={"headphones","speaker_clean","raw"};for(int i=0;i<3;i++){final String value=captureValues[i];recordModeButtons[i]=button(captureLabels[i],raised);recordModeButtons[i].setTextSize(13);recordModeButtons[i].setGravity(Gravity.CENTER_VERTICAL|Gravity.LEFT);recordModeButtons[i].setOnClickListener(v->{if(service!=null)service.setRecordingMode(value);});mic.addView(recordModeButtons[i],box(-1,dp(48),dp(8),0,0,0));}
        modeHint=label("Headphones gives the clearest vocal. Speaker mode keeps an original and makes a separate copy with less beat spill on the desktop. Raw requests unprocessed input where supported.",12,muted);modeHint.setLineSpacing(0,1.2f);mic.addView(modeHint,box(-1,-2,dp(12),0,0,0));echoStatus=label("",11,muted);mic.addView(echoStatus,box(-1,-2,dp(8),0,0,0));body.addView(mic,box(-1,-2,dp(12),0,0,0));
        LinearLayout timing=surface();
        timing.addView(eyebrow("RECORDING TIMING",mint));
        timingInfo=label("",13,text);
        timing.addView(timingInfo,box(-1,-2,dp(10),0,0,0));
        timing.addView(label("Play a section with clear drums. Hold one earbud by the phone mic, or use the speaker. Keep quiet for five seconds. The test stays on this phone and is discarded.",12,muted),box(-1,-2,dp(8),0,0,0));
        measureTiming=button("Calibrate with this beat",mint);
        measureTiming.setTextColor(Color.BLACK);
        measureTiming.setOnClickListener(v->{
            if(!hasMic()){requestPermissionsIfNeeded();return;}
            if(service!=null)service.calibrate();
        });
        timing.addView(measureTiming,box(-1,dp(48),dp(10),0,0,0));
        timing.addView(label("If new vocals sound late, move them earlier. Bluetooth delay can change between connections.",12,muted),box(-1,-2,dp(10),0,0,0));
        LinearLayout adjust=row();
        for(int delta:new int[]{5,0,-5}){
            Button b=button(delta==0?"Reset":delta>0?"5 ms earlier":"5 ms later",raised);
            b.setTextSize(12);
            b.setOnClickListener(v->{if(service!=null)service.adjustTiming(delta);});
            adjust.addView(b,new LinearLayout.LayoutParams(0,dp(48),1));
        }
        timing.addView(adjust,box(-1,-2,dp(8),0,0,0));body.addView(timing,box(-1,-2,dp(12),0,0,0));
        pairPanel=surface();pairPanel.addView(eyebrow("DESKTOP CONNECTION",mint));Button scan=button("Scan desktop QR",mint);scan.setTextColor(Color.BLACK);scan.setOnClickListener(v->scanSession());pairPanel.addView(scan,box(-1,dp(48),dp(12),0,0,0));session=new EditText(this);session.setHint("Paste private session link");session.setSingleLine();session.setInputType(android.text.InputType.TYPE_CLASS_TEXT|android.text.InputType.TYPE_TEXT_VARIATION_URI);session.setTextColor(text);session.setHintTextColor(muted);session.setBackground(round(raised,12));session.setPadding(dp(12),0,dp(12),0);pairPanel.addView(session,box(-1,dp(48),dp(8),0,0,0));Button paste=button("Connect with link",raised);paste.setOnClickListener(v->{pairExpanded=false;acceptSession(session.getText().toString());});pairPanel.addView(paste,box(-1,dp(48),dp(8),0,0,0));body.addView(pairPanel,box(-1,-2,dp(12),0,0,0));
        Button reconnect=button("Pair with another PC",panel);reconnect.setOnClickListener(v->{pairExpanded=!pairExpanded;pairPanel.setVisibility(pairExpanded?View.VISIBLE:View.GONE);});body.addView(reconnect,box(-1,dp(48),dp(12),0,0,0));update=button("Check for updates",mint);update.setTextColor(Color.BLACK);update.setVisibility(View.VISIBLE);update.setOnClickListener(v->{if(pendingUpdate!=null)installUpdate(pendingUpdate);else if(service!=null){if(lastSnapshot!=null&&lastSnapshot.updateAvailable&&lastSnapshot.desktopOnline)service.downloadUpdate();else service.checkUpdateNow();}});body.addView(update,box(-1,dp(48),dp(8),0,0,0));Button diagnostics=button("Copy connection report",panel);diagnostics.setOnClickListener(v->copyDiagnostics());body.addView(diagnostics,box(-1,dp(48),dp(8),0,0,0));body.addView(label("First Draft Pocket "+BuildConfig.VERSION_NAME,11,muted),box(-1,-2,dp(16),0,dp(4),0));return scrolling(body);
    }
    private View mixerPage(){
        LinearLayout body=pageBody();body.addView(heading("Mixer","Choose what you hear. Recording always uses the instrumental."));LinearLayout modes=row();String[] names={"Beat only","Latest take","In song"};for(int i=0;i<3;i++){final int mode=i;modeButtons[i]=button(names[i],panel);modeButtons[i].setTextSize(11);modeButtons[i].setOnClickListener(v->{if(service!=null){if(mode==1)service.reviewLatest();else service.setTakeMode(mode);}});LinearLayout.LayoutParams lp=new LinearLayout.LayoutParams(0,dp(48),1);if(i<2)lp.rightMargin=dp(6);modes.addView(modeButtons[i],lp);}body.addView(modes,box(-1,-2,dp(18),0,0,0));mixerHint=label("Beat only plays the instrumental. In song adds the vocals selected on the desktop.",12,muted);body.addView(mixerHint,box(-1,-2,dp(10),0,0,0));
        versions=surface();versions.addView(eyebrow("LATEST TAKE · LISTENING VERSION",amber));originalVersion=button("Original recording",raised);originalVersion.setOnClickListener(v->{if(service!=null)service.setLatestVersion(false);});versions.addView(originalVersion,box(-1,dp(48),dp(12),0,0,0));processedVersion=button("Reduced beat spill",raised);processedVersion.setOnClickListener(v->{if(service!=null)service.setLatestVersion(true);});versions.addView(processedVersion,box(-1,dp(48),dp(8),0,0,0));cleanScore=label("Versions become available after recording. Your original is always kept.",12,muted);versions.addView(cleanScore,box(-1,-2,dp(12),0,0,0));body.addView(versions,box(-1,-2,dp(18),0,0,0));mixerList=column();body.addView(mixerList,box(-1,-2,dp(16),0,0,0));return scrolling(body);
    }
    private LinearLayout pageBody(){LinearLayout body=column();body.setPadding(0,dp(16),0,dp(20));return body;}
    private LinearLayout surface(){LinearLayout card=column();card.setPadding(dp(16),dp(16),dp(16),dp(16));card.setBackground(round(panel,18));return card;}
    private ScrollView scrolling(View child){ScrollView scroll=new ScrollView(this);scroll.setFillViewport(true);scroll.setClipToPadding(false);scroll.addView(child);return scroll;}
    private void savePerformer(){if(service!=null&&performer!=null)service.setPerformer(performer.getText().toString());}
    private void openStudioTab(int index){showStudioTab(index);}
    private void showStudioTab(int index){if(index==4&&service!=null&&service.library!=null)storageStatus.setText(service.library.summary());if(index==2&&service!=null)timingInfo.setText(service.timingLabel());studioTab=index;for(int i=0;i<studioTabs.length;i++){if(studioViews[i]!=null)studioViews[i].setVisibility(i==index?View.VISIBLE:View.GONE);if(studioTabs[i]==null)continue;studioTabs[i].setSelected(i==index);studioTabs[i].setTextColor(i==index?mint:muted);studioTabs[i].setBackground(round(i==index?raised:Color.TRANSPARENT,12));}if(recordDock!=null)renderRecordButton();}
    private View playerCard(){
        LinearLayout card=column();card.setPadding(dp(10),dp(10),dp(10),dp(8));card.setBackground(round(panel,18));LinearLayout top=row();top.setGravity(Gravity.CENTER_VERTICAL);cover=new ImageView(this);cover.setScaleType(ImageView.ScaleType.CENTER_CROP);cover.setImageResource(R.drawable.ic_brand);cover.setPadding(dp(8),dp(8),dp(8),dp(8));cover.setBackground(round(raised,10));top.addView(cover,new LinearLayout.LayoutParams(dp(44),dp(44)));
        LinearLayout info=column();info.setPadding(dp(10),0,dp(6),0);title=label("Your song lives here",14,text);title.setTypeface(Typeface.DEFAULT_BOLD);title.setSingleLine();title.setEllipsize(TextUtils.TruncateAt.END);info.addView(title);LinearLayout meta=row();time=label("0:00 / 0:00",11,muted);meta.addView(time);bpmView=label("",11,mint);meta.addView(bpmView);info.addView(meta);takeIndicator=label("Beat only",10,muted);info.addView(takeIndicator);top.addView(info,new LinearLayout.LayoutParams(0,-2,1));Button restart=icon("↶","Restart song");restart.setOnClickListener(v->{if(service!=null)service.restart();});top.addView(restart,new LinearLayout.LayoutParams(dp(48),dp(48)));play=icon("▶","Play song");play.setBackground(round(mint,24));play.setTextColor(Color.BLACK);play.setOnClickListener(v->{if(service!=null)service.togglePlay();});top.addView(play,box(dp(48),dp(48),0,0,dp(4),0));card.addView(top);timeline=new TakeTimelineView(this);timeline.setBackground(round(Color.rgb(15,20,18),8));timeline.setSeekListener(ms->{if(service!=null)service.seekTo(ms);});card.addView(timeline,box(-1,dp(44),dp(6),0,0,0));return card;
    }
    private View dock(){
        LinearLayout dock=row();dock.setBackground(round(panel,18));dock.setPadding(dp(4),dp(4),dp(4),dp(4));
        String[] names={"Studio","Lyrics","Session"};
        for(int i=0;i<names.length;i++){
            final int index=i==2?4:i;
            studioTabs[index]=button(names[i],panel);
            studioTabs[index].setOnClickListener(v->showStudioTab(index));
            dock.addView(studioTabs[index],new LinearLayout.LayoutParams(0,-1,1));
        }
        return dock;
    }
    private void loopOptions(){
        if(service==null||lastSnapshot==null||lastSnapshot.recording)return;
        boolean bars=lastSnapshot.bpm>0;
        String[] choices=bars?new String[]{"Whole instrumental","4 bars from here","8 bars from here","16 bars from here","Turn loop off"}:
            new String[]{"Whole instrumental","Turn loop off"};
        takeDialog("Loop beat · record a take per pass").setItems(choices,(d,i)->{
            if(service!=null)service.setBeatLoop(i==0?0:i==choices.length-1?-1:1<<(i+1));
        }).show();
    }
    private void renderRecordButton(){
        if(record==null)return;
        boolean recording=lastSnapshot!=null&&lastSnapshot.recording;
        boolean ready=lastSnapshot!=null&&lastSnapshot.ready;
        boolean repeat=service!=null&&service.isLooping();
        recordDock.setVisibility(recording||studioTab<2?View.VISIBLE:View.GONE);
        loopButton.setVisibility(recording?View.GONE:View.VISIBLE);
        loopMenu.setVisibility(recording?View.GONE:View.VISIBLE);
        loopMenu.setEnabled(ready);loopButton.setEnabled(ready);
        loopButton.setText(repeat?"↻  "+service.loopName():"↻  Loop beat");
        loopButton.setContentDescription(repeat?"Turn loop off":"Loop instrumental only");
        loopButton.setBackground(round(repeat?mint:raised,12));loopButton.setTextColor(repeat?Color.BLACK:text);
        record.setText(recording?"■  STOP & SAVE   "+service.recordingLabel():service!=null&&service.saving?"Saving…":repeat?"●  LOOP TAKES":"●  TAP TO RECORD");
        record.setTextSize(recording?14:13);
        record.setBackground(round(recording?Color.rgb(139,31,39):red,16));
        record.setContentDescription(recording?"Stop recording and save takes":repeat?"Record each loop as a separate take":"Start recording");
    }
    private String exportId="";
    private final ActivityResultLauncher<String> saveWav=registerForActivityResult(
        new ActivityResultContracts.CreateDocument("audio/wav"),uri->{
            if(uri==null||exportId.isEmpty())return;
            File original=new RecordingJournal(getFilesDir()).wav(exportId);
            new Thread(()->{
                try(java.io.OutputStream out=getContentResolver().openOutputStream(uri,"wt")){
                    java.nio.file.Files.copy(original.toPath(),out);
                    runOnUiThread(()->toast("Full recording saved"));
                }catch(Exception e){runOnUiThread(()->toast("Couldn’t export. Original kept on phone."));}
            },"SaveRecording").start();
        });
    private void toast(String message){android.widget.Toast.makeText(this,message,android.widget.Toast.LENGTH_LONG).show();}
    private void fullRecordings(){
        if(service==null)return;
        RecordingJournal journal=service.recordings;
        List<String> names=new ArrayList<>(),ids=new ArrayList<>();
        for(File file:journal.entries(false))try{
            org.json.JSONObject info=PocketLibrary.read(file);
            String when=java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.SHORT,java.text.DateFormat.SHORT)
                .format(new java.util.Date(info.optLong("created")));
            names.add(info.optString("songName")+" · "+clock((int)(1000*info.optDouble("duration")))+"\n"+when+" · "+info.optInt("takes")+" takes");
            ids.add(info.getString("id"));
        }catch(Exception ignored){}
        if(names.isEmpty()){toast("Loop a beat and record to keep the full vocal here.");return;}
        takeDialog("Full loop recordings").setItems(names.toArray(new String[0]),(d,i)->{
            String id=ids.get(i);
            takeDialog(names.get(i)).setMessage("The complete mic recording, including the words between passes.")
                .setPositiveButton("Save WAV",(x,y)->{exportId=id;saveWav.launch("First Draft "+id.substring(0,8)+".wav");})
                .setNegativeButton("Close",null)
                .setNeutralButton("Remove",(x,y)->takeDialog("Remove full recording?").setMessage("Your separate takes stay in Studio.")
                    .setPositiveButton("Remove",(v,k)->{try{journal.remove(id);}catch(Exception e){toast(e.getMessage());}})
                    .setNegativeButton("Cancel",null).show()).show();
        }).show();
    }
    @Override public void changed(StudioService.Snapshot snapshot){runOnUiThread(()->renderSnapshot(snapshot));}
    private void renderSnapshot(StudioService.Snapshot s){
        if(service!=null&&studioTab==2){
            timingInfo.setText(service.timingLabel());measureTiming.setEnabled(s.ready&&!s.recording);
        }
        lastSnapshot=s;boolean showUpdate=s.updateAvailable&&s.desktopOnline&&!s.recording&&!s.updateVersion.equals(getSharedPreferences("updates",MODE_PRIVATE).getString("dismissedVersion",""));if(showUpdate&&foreground&&!s.playing&&pendingUpdate==null&&service!=null&&!autoVersion.equals(s.updateVersion)){
            autoVersion=s.updateVersion;
            service.downloadUpdate();
        }
        updateNotice.setVisibility(showUpdate?View.VISIBLE:View.GONE);String updateMessage="First Draft Pocket "+s.updateVersion+" is available. Android will ask before installing.";if(!updateNoticeText.getText().toString().equals(updateMessage))updateNoticeText.setText(updateMessage);updateNoticeInstall.setEnabled(!s.status.startsWith("Downloading First Draft Pocket"));boolean online=s.ready&&s.desktopOnline&&service!=null&&service.studioConnected;
        boolean normal=s.status.startsWith("Desktop reconnected")||s.status.startsWith("Ready ·")||s.status.startsWith("Ready to")||s.status.equals("Studio mix ready");
        String sync=service==null?"":service.syncStatus();
        boolean library=service!=null&&service.library!=null;
        if(library&&studioTab==4&&!s.playing&&!s.recording)storageStatus.setText(service.library.summary());
        conflicts.setVisibility(library&&!service.library.conflict().isEmpty()?View.VISIBLE:View.GONE);
        state.setText(library&&!s.recording&&(normal||s.status.equals("Connected")||s.status.startsWith("Desktop reconnecting"))&&!sync.isEmpty()?sync:online&&normal?"Connected":s.status);
        title.setText(s.title);connection.setTextColor(!s.ready?muted:online?mint:amber);
        renderTakes(s);pairPanel.setVisibility(pairExpanded||!s.ready?View.VISIBLE:View.GONE);
        performer.setEnabled(!s.recording);if(!editingName&&!performer.getText().toString().equals(s.performer))performer.setText(s.performer);renderLyrics(s);
        progress.setIndeterminate(s.progress<0&&s.status.contains("…"));progress.setVisibility(s.progress>=0&&s.progress<100||s.progress<0&&s.status.contains("…")?View.VISIBLE:View.GONE);if(s.progress>=0)progress.setProgress(s.progress);pending.setVisibility(s.pending==0?View.GONE:View.VISIBLE);pending.setText(s.pending+" take"+(s.pending==1?"":"s")+" pending · view queue ›");
        play.setText(s.playing?"❚❚":"▶");play.setContentDescription(s.playing?"Pause song":"Play song");renderRecordButton();time.setText(clock(s.positionMs)+" / "+clock(s.durationMs));bpmView.setText(s.bpm>0?" · "+String.format(Locale.ROOT,"%.1f",s.bpm)+" BPM":"");timeline.setData(s.durationMs/1000.0,s.positionMs/1000.0,s.takeStarts,s.takeDurations);takeIndicator.setText(s.recording&&service!=null?service.recordingLabel():service!=null&&service.beatLoop()?"Loop · beat only":service!=null&&service.allMuted?"Beat only · takes muted":s.takeMode==3?(service!=null&&service.loopMuted()?"Loop · beat only":"Take loop"):s.takeMode==2?(s.mixerLabels.length>1?"Beat + vocals":"Beat only"):s.takeMode==1?"Latest take review":"Beat only");takeIndicator.setTextColor(s.recording?red:s.takeMode>0?mint:muted);
        disconnect.setEnabled(!s.recording);
        retryVocals.setVisibility(service!=null&&service.hasMissingVocals()?View.VISIBLE:View.GONE);
        retryVocals.setEnabled(!s.recording&&s.desktopOnline);
        pairStudio.setVisibility(s.ready&&service!=null&&service.library!=null&&!service.library.standalone?View.GONE:View.VISIBLE);
        for(Button option:new Button[]{chooseBeat,chooseTake}){
            option.setVisibility(s.ready&&(s.desktopOnline||service.available())?View.VISIBLE:View.GONE);
            option.setEnabled(!s.recording);
        }
        studioHint.setText(!s.ready?"Import a beat here or scan the QR in Studio.":s.recording?"You’re recording. Keep going — your take is saving locally.":service!=null&&service.library!=null&&service.library.standalone?"Pair to send your imported beats and recordings to your PC.":s.desktopOnline?"Play the Windows mix or preview a take. Hold a take to drag. Release without moving to rename or link lyrics.":"Your saved songs work offline. Changes sync when Windows reconnects.");
        versions.setVisibility(s.latestAvailable?View.VISIBLE:View.GONE);reviewCard.setVisibility(s.latestAvailable?View.VISIBLE:View.GONE);reviewLatest.setEnabled(!s.recording);echoStatus.setText(s.aecStatus);
        String[] captureValues={"headphones","speaker_clean","raw"};for(int i=0;i<3;i++){boolean selected=s.recordingMode.equals(captureValues[i]);recordModeButtons[i].setSelected(selected);recordModeButtons[i].setBackground(round(selected?Color.rgb(28,58,43):raised,12));recordModeButtons[i].setTextColor(selected?mint:text);recordModeButtons[i].setEnabled(!s.recording);}
        originalVersion.setEnabled(s.latestAvailable&&!s.recording);processedVersion.setEnabled(s.latestCleanAvailable&&!s.recording);originalVersion.setSelected(!s.latestUseClean);processedVersion.setSelected(s.latestUseClean);originalVersion.setTextColor(!s.latestUseClean?mint:text);processedVersion.setTextColor(s.latestUseClean?mint:text);processedVersion.setText(s.latestEffectAvailable?"Voice effect":"Reduced beat spill");cleanScore.setText(s.latestEffectAvailable?"Your chosen voice effect is ready. Switch back to the original whenever you like.":s.latestCleanAvailable?"Beat-spill reduction: "+String.format(Locale.ROOT,"%.1f dB",s.cleanReductionDb)+". This is a separate copy of your latest take.":"No processed copy yet. Speaker cleanup arrives after desktop sync.");
        record.setEnabled(s.ready&&service!=null&&!service.saving);record.setAlpha(s.ready?1:.4f);play.setAlpha(s.ready?1:.4f);play.setEnabled(s.ready&&!s.recording);timeline.setEnabled(s.ready&&!s.recording);update.setVisibility(View.VISIBLE);update.setText(pendingUpdate!=null?"Install downloaded update":s.updateAvailable&&s.desktopOnline?"Update to "+s.updateVersion:"Check for updates");update.setEnabled(!s.recording&&!s.status.startsWith("Downloading First Draft Pocket")&&!s.status.startsWith("Checking for updates"));for(int i=0;i<3;i++){modeButtons[i].setSelected(i==s.takeMode);modeButtons[i].setBackground(round(i==s.takeMode?mint:panel,12));modeButtons[i].setTextColor(i==s.takeMode?Color.BLACK:muted);modeButtons[i].setEnabled(s.ready&&!s.recording&&(i!=1||s.latestAvailable));}
        mixerHint.setText(s.recording?"Saved vocals are muted while recording.":s.takeMode==3?"Looping one take. Choose In song to return to the Windows mix.":s.takeMode==0?"Playing the instrumental only.":s.takeMode==1?"Listen to the latest phrase once, with its beat.":"Playing the takes selected in your desktop session.");String mk=String.join("|",s.mixerLabels);if(!mk.equals(mixerKey)){mixerKey=mk;rebuildMixer(s.mixerLabels);}for(int i=0;i<muteButtons.size()&&i<s.mixerMuted.length;i++){muteButtons.get(i).setSelected(s.mixerMuted[i]);soloButtons.get(i).setSelected(s.mixerSolo[i]);muteButtons.get(i).setBackground(round(s.mixerMuted[i]?red:raised,8));soloButtons.get(i).setBackground(round(s.mixerSolo[i]?amber:raised,8));soloButtons.get(i).setTextColor(s.mixerSolo[i]?Color.BLACK:text);muteButtons.get(i).setEnabled(!s.recording);soloButtons.get(i).setEnabled(!s.recording);}
        if(!s.coverPath.equals(lastCover)){lastCover=s.coverPath;if(s.coverPath.isEmpty()){cover.setImageResource(R.drawable.ic_brand);cover.setPadding(dp(8),dp(8),dp(8),dp(8));}else{cover.setPadding(0,0,0,0);cover.setImageBitmap(BitmapFactory.decodeFile(s.coverPath));}}
    }
    private void rebuildMixer(String[] labels){mixerList.removeAllViews();muteButtons.clear();soloButtons.clear();for(int i=0;i<labels.length;i++){final int channel=i;LinearLayout item=row();item.setGravity(Gravity.CENTER_VERTICAL);item.setPadding(dp(12),0,dp(8),0);TextView name=label(labels[i],13,text);name.setGravity(Gravity.CENTER_VERTICAL);name.setMaxLines(2);name.setEllipsize(TextUtils.TruncateAt.END);item.addView(name,new LinearLayout.LayoutParams(0,dp(52),1));Button mute=button("M",raised),solo=button("S",raised);mute.setContentDescription("Mute "+labels[i]);solo.setContentDescription("Solo "+labels[i]);mute.setOnClickListener(v->{if(service!=null)service.toggleMixerMute(channel);});solo.setOnClickListener(v->{if(service!=null)service.toggleMixerSolo(channel);});muteButtons.add(mute);soloButtons.add(solo);item.addView(mute,new LinearLayout.LayoutParams(dp(48),dp(48)));item.addView(solo,box(dp(48),dp(48),0,0,dp(4),0));item.setBackground(round(panel,12));mixerList.addView(item,box(-1,dp(56),0,dp(4),0,0));}}
    private void copyDiagnostics(){if(service==null)return;((ClipboardManager)getSystemService(CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("First Draft Pocket diagnostics",service.diagnosticReport()));state.setText("Connection report copied · paste it into Codex if anything feels wrong.");}
    @Override public void updateReady(File apk){runOnUiThread(()->{
        pendingUpdate=apk;
        if(foreground&&lastSnapshot!=null&&!lastSnapshot.playing&&!lastSnapshot.recording&&
           !lastSnapshot.updateVersion.equals(getSharedPreferences("updates",MODE_PRIVATE).getString("dismissedVersion","")))installUpdate(apk);
    });}
    private void installUpdate(File apk){pendingUpdate=apk;if(lastSnapshot!=null&&lastSnapshot.recording){state.setText("Update downloaded · stop recording, then tap Update in Settings.");return;}if(!getPackageManager().canRequestPackageInstalls()){state.setText("Allow First Draft Pocket to install this update, then return here.");startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,Uri.parse("package:"+getPackageName())));return;}try{Uri uri=FileProvider.getUriForFile(this,getPackageName()+".files",apk);startActivity(new Intent(Intent.ACTION_INSTALL_PACKAGE).setDataAndType(uri,"application/vnd.android.package-archive").addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_ACTIVITY_NEW_TASK));pendingUpdate=null;}catch(Exception error){state.setText("Could not open updater: "+error.getMessage());}}
    private View heading(String value,String copy){LinearLayout block=column();TextView head=label(value,24,text);head.setTypeface(Typeface.create("sans-serif",Typeface.BOLD));block.addView(head);TextView body=label(copy,12,muted);body.setLineSpacing(0,1.2f);block.addView(body,box(-1,-2,dp(4),0,0,0));return block;}
    private TextView eyebrow(String value,int colour){TextView view=label(value,10,colour);view.setTypeface(Typeface.DEFAULT_BOLD);view.setLetterSpacing(.14f);return view;}
    private Button icon(String value,String description){Button button=button(value,raised);button.setTextSize(16);button.setPadding(0,0,0,0);button.setContentDescription(description);return button;}
    private LinearLayout row(){LinearLayout value=new LinearLayout(this);value.setOrientation(LinearLayout.HORIZONTAL);return value;}private LinearLayout column(){LinearLayout value=new LinearLayout(this);value.setOrientation(LinearLayout.VERTICAL);return value;}private TextView label(String value,int size,int colour){TextView view=new TextView(this);view.setText(value);view.setTextSize(size);view.setTextColor(colour);view.setFontFeatureSettings("kern");return view;}private Button button(String value,int colour){Button view=new Button(this);view.setText(value);view.setTextColor(text);view.setTextSize(11);view.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));view.setBackground(round(colour,12));view.setAllCaps(false);view.setMinWidth(0);view.setMinimumWidth(0);view.setMinHeight(dp(48));view.setMinimumHeight(0);view.setStateListAnimator(null);view.setPadding(dp(8),0,dp(8),0);return view;}private GradientDrawable round(int colour,int radius){GradientDrawable shape=new GradientDrawable();shape.setColor(colour);shape.setCornerRadius(dp(radius));if(colour!=Color.TRANSPARENT)shape.setStroke(dp(1),line);return shape;}private GradientDrawable gradient(int top,int bottom,int radius,int stroke,int strokeWidth){GradientDrawable shape=new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,new int[]{top,bottom});shape.setCornerRadius(dp(radius));shape.setStroke(dp(strokeWidth),stroke);return shape;}private LinearLayout.LayoutParams box(int width,int height,int top,int bottom,int left,int right){LinearLayout.LayoutParams value=new LinearLayout.LayoutParams(width,height);value.topMargin=top;value.bottomMargin=bottom;value.leftMargin=left;value.rightMargin=right;return value;}private int dp(int value){return Math.round(value*getResources().getDisplayMetrics().density);}private static String clock(int ms){int sec=Math.max(0,ms/1000);return sec/60+":"+String.format(Locale.ROOT,"%02d",sec%60);}
}
