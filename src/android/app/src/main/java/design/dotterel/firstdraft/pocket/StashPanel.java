package design.dotterel.firstdraft.pocket;

import android.app.AlertDialog;
import android.content.Context;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.Editable;
import android.text.InputFilter;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.InputMethodManager;
import android.widget.*;
import org.json.*;
import java.util.*;
import java.util.regex.*;

// Lives inside Lyrics: the instrumental, transport and chosen writing stay
// visible when the bottom half is showing passages from the whole library.
final class StashPanel {
    private static final int INK=0xfff5f6f2,MUTED=0xffb0bcb6,GREEN=0xff68ea40,
        SURFACE=0xff151d19,RAISED=0xff222b27,SELECTED=0xff244326;
    private final Context context;
    final LinearLayout bar,drawer;
    private final LinearLayout entries;
    private final ScrollView scroller;
    private final Button toggle,idea,save,voice,cancel,undo,near,review;
    private final TextView info;
    private final EditText search;
    private final List<View> rows=new ArrayList<>();
    private StudioService service;
    private StudioService.Snapshot snapshot;
    private PocketStash stash;
    private JSONObject writing;
    private static final int PAGE=24;
    private int limit=PAGE;
    private JSONArray cached;
    private long cachedSerial=-1;
    private int first=-1,last=-1;
    private boolean nearby,selecting,insertUndo;
    private String undoId="",song="";
    private long serial=-1;
    private double tempo;
    private final Runnable expire=()->{undoId="";header();};

    StashPanel(Context context){
        this.context=context;
        bar=layout(false);drawer=layout(true);drawer.setVisibility(View.GONE);
        toggle=button("Stash","Open Stash");toggle.setOnClickListener(v->open(!opened()));
        save=button("Stash line","Save selected lyrics");save.setOnClickListener(v->saveLines(false));
        voice=button("+ Voice","Stash selected words with a vocal clip");voice.setOnClickListener(v->saveLines(true));
        cancel=button("×","Clear line selection");cancel.setOnClickListener(v->reset());
        idea=button("＋ Idea","New idea in Stash");idea.setOnClickListener(v->compose());
        info=label("",12,MUTED);info.setGravity(Gravity.CENTER);
        undo=button("Undo","Undo last Stash change");undo.setOnClickListener(v->undo());
        bar.addView(toggle,box(-2,-1));bar.addView(info,new LinearLayout.LayoutParams(0,-1,1));
        bar.addView(save,box(-2,-1));bar.addView(voice,box(-2,-1));bar.addView(cancel,box(dp(44),-1));bar.addView(undo,box(-2,-1));bar.addView(idea,box(-2,-1));
        LinearLayout tools=layout(false);drawer.setBackgroundColor(SURFACE);
        search=new EditText(context);search.setSingleLine(true);search.setTextSize(14);search.setTextColor(INK);
        search.setHintTextColor(MUTED);search.setHint("Search lines or BPM");search.setPadding(dp(8),0,0,0);
        search.setBackground(shape(RAISED));
        search.addTextChangedListener(new TextWatcher(){
            public void beforeTextChanged(CharSequence s,int start,int count,int after){}
            public void onTextChanged(CharSequence s,int start,int before,int count){}
            public void afterTextChanged(Editable s){render(true);}
        });
        near=button("≈ BPM","Within 5 BPM of this beat");
        near.setOnClickListener(v->{nearby=!nearby;render(true);});
        Button close=button("×","Close Stash");close.setOnClickListener(v->open(false));
        tools.addView(search,new LinearLayout.LayoutParams(0,-1,1));tools.addView(near,box(-2,-1));tools.addView(close,box(dp(44),-1));
        drawer.addView(tools,box(-1,dp(44)));
        review=button("Line changed · choose a new spot","Review unplaced lyrics");
        review.setOnClickListener(v->review());
        drawer.addView(review,box(-1,dp(44)));
        scroller=new ScrollView(context);entries=layout(true);scroller.addView(entries);
        drawer.addView(scroller,new LinearLayout.LayoutParams(-1,0,1));
        header();
    }
    private int dp(int n){return Math.round(context.getResources().getDisplayMetrics().density*n);}
    private LinearLayout.LayoutParams box(int w,int h){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(w,h);p.setMargins(0,dp(1),dp(3),dp(1));return p;
    }
    private LinearLayout layout(boolean vertical){
        LinearLayout row=new LinearLayout(context);row.setOrientation(vertical?LinearLayout.VERTICAL:LinearLayout.HORIZONTAL);
        if(!vertical)row.setGravity(Gravity.CENTER_VERTICAL);
        return row;
    }
    private GradientDrawable shape(int color){GradientDrawable d=new GradientDrawable();d.setColor(color);d.setCornerRadius(dp(9));return d;}
    private TextView label(String s,int size,int color){
        TextView v=new TextView(context);v.setText(s);v.setTextSize(size);v.setTextColor(color);return v;
    }
    private Button button(String title,String description){
        Button b=new Button(context);b.setText(title);b.setAllCaps(false);b.setTextColor(INK);b.setTextSize(13);
        b.setContentDescription(description);b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setMinHeight(0);b.setMinimumHeight(0);b.setMinWidth(0);b.setMinimumWidth(0);b.setPadding(dp(8),0,dp(8),0);
        b.setBackground(shape(RAISED));return b;
    }
    private AlertDialog.Builder dialog(String title){
        return new AlertDialog.Builder(context,android.R.style.Theme_Material_Dialog_Alert).setTitle(title);
    }
    private void message(String text){Toast.makeText(context,text,Toast.LENGTH_SHORT).show();}
    private static String bpm(double tempo){return String.format(Locale.ROOT,"%.1f",tempo).replaceFirst("\\.0$","")+" BPM";}
    private boolean opened(){return drawer.getVisibility()==View.VISIBLE;}
    private void open(boolean value){
        drawer.setVisibility(value?View.VISIBLE:View.GONE);
        if(!value){hideKeyboard();if(service!=null)service.stopVoice();}
        header();render(false);
    }
    private void hideKeyboard(){
        if(search.hasFocus()){
            search.clearFocus();
            context.getSystemService(InputMethodManager.class).hideSoftInputFromWindow(search.getWindowToken(),0);
        }
    }
    void refresh(StudioService current,StudioService.Snapshot now){
        service=current;snapshot=now;
        PocketStash db=current.library==null?null:current.library.stash;
        boolean switched=db!=stash||!song.equals(current.currentSong());
        if(switched){
            if(stash!=db){clearUndo();search.setText("");nearby=false;cached=null;limit=PAGE;}
            stash=db;song=current.currentSong();serial=-1;first=last=-1;selecting=false;
        }
        long version=db==null?-1:db.serial();
        if(!switched&&version==serial&&tempo==now.bpm)return;
        serial=version;tempo=now.bpm;header();render(false);
    }
    boolean page(JSONObject page){
        boolean same=page!=null&&writing!=null&&page.optString("id").equals(writing.optString("id"));
        if(!same||!page.optString("text").equals(writing.optString("text"))){
            first=last=-1;selecting=false;
        }
        rows.clear();writing=page;header();render(false);return same;
    }
    void bindLine(View row,int index){
        rows.add(row);row.setMinimumHeight(dp(40));row.setPadding(dp(5),dp(7),dp(5),dp(7));
        if(writing==null)return;
        row.setOnClickListener(v->choose(index));
        row.setOnLongClickListener(v->{clearUndo();first=last=index;selecting=true;header();return true;});
        mark(row,index);
    }
    boolean choosing(){return selecting||opened();}
    void choose(int index){
        clearUndo();
        if(selecting)last=index;
        else{first=last=index;selecting=!opened();}
        header();
    }
    private void clearUndo(){bar.removeCallbacks(expire);undoId="";}
    private void reset(){first=last=-1;selecting=false;header();}
    private void mark(View row,int i){
        boolean on=i>=Math.min(first,last)&&i<=Math.max(first,last);
        row.setSelected(on);row.setBackgroundColor(on?SELECTED:Color.TRANSPARENT);
    }
    private void header(){
        boolean enabled=stash!=null,chosen=first>=0&&last>=0&&writing!=null;
        boolean undoing=enabled&&!undoId.isEmpty();
        toggle.setEnabled(enabled);idea.setEnabled(enabled);
        toggle.setText("Stash"+(enabled&&stash.count()>0?"  "+stash.count():""));
        toggle.setTextColor(GREEN);toggle.setBackground(shape(opened()?SELECTED:RAISED));
        toggle.setContentDescription(opened()?"Hide Stash":"Open Stash");
        save.setVisibility(chosen&&selecting&&!undoing?View.VISIBLE:View.GONE);
        voice.setVisibility(chosen&&selecting&&!undoing&&service!=null&&service.takes.length()>0?View.VISIBLE:View.GONE);
        save.setText(first==last?"Stash line":"Stash "+(Math.abs(first-last)+1)+" lines");save.setTextColor(GREEN);
        cancel.setVisibility(chosen&&!undoing?View.VISIBLE:View.GONE);
        idea.setVisibility(!chosen?View.VISIBLE:View.GONE);
        undo.setVisibility(undoing?View.VISIBLE:View.GONE);
        if(!undoing)info.setText(enabled&&stash.needsReview()?"Review Stash":chosen&&!selecting?"Insert at line "+(last+1):
            enabled&&stash.pending()>0?"Saved on phone":"");
        for(int i=0;i<rows.size();i++)mark(rows.get(i),i);
    }
    private void perform(JSONObject op,String message)throws Exception{
        if(stash==null||service.library==null||service.library.stash!=stash)throw new IllegalStateException();
        stash.enqueue(op);
        undoId=op.getString("id");insertUndo="insert".equals(op.optString("action"));
        info.setText(message);bar.removeCallbacks(expire);bar.postDelayed(expire,PocketStash.UNDO_MS);
        if("save".equals(op.optString("action"))){nearby=false;search.setText("");}
        reset();render(true);service.stashEdited(insertUndo);
    }
    private void undo(){
        try{
            boolean restored=stash.undo(undoId);
            bar.removeCallbacks(expire);expire.run();
            if(restored){render(false);service.stashEdited(insertUndo);}else message("Already synced");
        }catch(Exception e){message("Could not undo. Your change is still saved.");}
    }
    void fromTake(JSONObject row){
        if(service==null||snapshot==null)return;
        String id=row.optString("writingId"),title="",words=row.optString("words");
        for(int i=0;i<service.book.length();i++){
            JSONObject page=service.book.optJSONObject(i);
            if(!page.optString("id").equals(id))continue;
            title=page.optString("title");
            if(words.isBlank())words=page.optString("text");
            break;
        }
        try{
            editVoice(PocketStash.passage(words.isBlank()?row.optString("name"):words,new JSONArray(),title,id,
                snapshot.title,song,tempo),row);
        }catch(Exception e){message("Open the song again to stash this take.");}
    }
    private void chooseVoice(JSONObject op){
        if(service==null)return;
        List<JSONObject> list=new ArrayList<>();
        for(int i=0;i<service.takes.length();i++){
            JSONObject row=service.takes.optJSONObject(i);
            if(service.voiceSource(row)==null)continue;
            list.add(row);
        }
        if(list.isEmpty()){message("Wait for your takes to finish downloading.");return;}
        list.sort(Comparator.comparingInt(row->service.loopId.equals(row.optString("id"))?0:
            op.optString("writingId").equals(row.optString("writingId"))?1:2));
        if(list.size()==1){editVoice(op,list.get(0));return;}
        String[] names=new String[list.size()];
        for(int i=0;i<names.length;i++){
            JSONObject t=list.get(i);
            names[i]=t.optString("name")+(service.loopId.equals(t.optString("id"))?" · looping":
                op.optString("writingId").equals(t.optString("writingId"))?" · linked":"");
        }
        dialog("Choose the delivery").setItems(names,(d,i)->editVoice(op,list.get(i))).show();
    }
    private void editVoice(JSONObject op,JSONObject row){
        StudioService current=service;
        LocalAudio audio=current.voiceSource(row);
        if(audio==null||!song.equals(op.optString("targetId"))){message("Wait for your take to finish downloading.");return;}
        double base=current.voiceStart(row);
        double end=Math.min(audio.frames/(double)audio.rate,base+row.optDouble("duration",0));
        int ticks=(int)Math.floor((end-base)*100);
        if(ticks<5){message("Choose a longer take.");return;}
        LinearLayout body=layout(true);body.setPadding(dp(19),dp(6),dp(19),0);
        EditText text=new EditText(context);
        text.setText(op.optString("text"));text.setHint("Words or idea name");text.setMaxLines(4);text.setTextSize(16);
        text.setFilters(new InputFilter[]{new InputFilter.LengthFilter(500000)});
        body.addView(text,box(-1,-2));
        TextView detail=label("",14,INK);body.addView(detail,box(-1,-2));
        SeekBar from=new SeekBar(context),length=new SeekBar(context);
        from.setContentDescription("Clip start");length.setContentDescription("Clip length");
        from.setMax(ticks-5);length.setMin(5);length.setMax(Math.min(2000,ticks));length.setProgress(length.getMax());
        if(ticks>2000&&snapshot.playing&&row.optString("id").equals(current.loopId)){
            int near=(int)Math.round((snapshot.positionMs/1000.0-row.optDouble("start",0)-2)*100);
            from.setProgress(Math.max(0,Math.min(near,ticks-200)));
        }
        body.addView(label("Start",13,MUTED));body.addView(from,box(-1,dp(44)));
        body.addView(label("Length · up to 20 seconds",13,MUTED));body.addView(length,box(-1,dp(44)));
        Button hear=button("▶  Preview","Preview voice clip");body.addView(hear,box(-1,dp(44)));
        Runnable update=()->{
            current.stopVoice();
            boolean full=length.getProgress()==length.getMax();
            length.setMax(Math.min(2000,ticks-from.getProgress()));
            if(full)length.setProgress(length.getMax());
            detail.setText(String.format(Locale.ROOT,"%s  ·  %.2fs – %.2fs",row.optString("name"),
                from.getProgress()/100.0,(from.getProgress()+length.getProgress())/100.0));
        };
        SeekBar.OnSeekBarChangeListener listener=new SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(SeekBar s,int n,boolean user){if(user)update.run();}
            public void onStartTrackingTouch(SeekBar s){}
            public void onStopTrackingTouch(SeekBar s){}
        };
        from.setOnSeekBarChangeListener(listener);length.setOnSeekBarChangeListener(listener);update.run();
        hear.setOnClickListener(v->{
            if(hear.isSelected()){current.stopVoice();return;}
            hear.setSelected(true);hear.setText("■  Stop");
            current.previewVoice(audio,base+from.getProgress()/100.0,length.getProgress()/100.0,
                ()->{hear.setSelected(false);hear.setText("▶  Preview");});
        });
        ScrollView scroll=new ScrollView(context);scroll.addView(body);
        AlertDialog box=dialog("Voice Stash").setView(scroll).setPositiveButton("Stash with voice",null)
            .setNegativeButton("Cancel",null).create();
        PocketStash target=stash;
        box.setOnDismissListener(d->current.stopVoice());
        box.setOnShowListener(d->{
            Button save=box.getButton(AlertDialog.BUTTON_POSITIVE);
            save.setOnClickListener(v->{
                String phrase=text.getText().toString();
                if(phrase.isBlank()){text.setError("Name this idea or add the words.");return;}
                if(target!=stash||!current.currentSong().equals(op.optString("targetId"))){box.dismiss();return;}
                try{
                    if(!phrase.equals(op.optString("text")))op.put("syllables",new JSONArray());
                    op.put("text",phrase);
                    double speed=row.optDouble("recordedBpm",0);
                    op.put("bpm",speed>0?speed:tempo>0?tempo:op.optDouble("bpm",0));
                }catch(Exception e){message("Check the words and try again.");return;}
                save.setEnabled(false);
                current.saveVoice(op,audio,row,base+from.getProgress()/100.0,length.getProgress()/100.0,error->{
                    if(!box.isShowing())return;
                    if(!error.isEmpty()){save.setEnabled(true);message(error);return;}
                    box.dismiss();reset();render(true);message("Saved to Voice Stash");
                });
            });
        });
        box.show();
    }
    private void saveLines(boolean withVoice){
        if(writing==null||first<0||last<0)return;
        String[] text=writing.optString("text").split("\n",-1);
        JSONArray meta=writing.optJSONArray("lines"),counts=new JSONArray();
        int a=Math.min(first,last),b=Math.max(first,last);
        if(b>=text.length)return;
        String body=String.join("\n",Arrays.copyOfRange(text,a,b+1));
        if(body.isBlank()){message("Choose a line with words");return;}
        for(int i=a;i<=b;i++){
            JSONObject line=meta==null?null:meta.optJSONObject(i);
            counts.put(line==null?JSONObject.NULL:line.opt("syllables"));
        }
        try{
            double bpm=writing.optDouble("originalBpm",0);
            JSONObject op=PocketStash.passage(body,counts,writing.optString("title"),writing.optString("id"),
                snapshot.title,song,bpm>0?bpm:tempo);
            if(withVoice)chooseVoice(op);
            else perform(op,a==b?"Line stashed":(b-a+1)+" lines stashed");
        }catch(Exception e){message("Could not save these lines on your phone");}
    }
    private void compose(){
        EditText input=new EditText(context);input.setHint("Write a line or two…");input.setMinLines(3);
        input.setGravity(Gravity.TOP);input.setTextColor(INK);input.setHintTextColor(MUTED);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(500000)});
        PocketStash target=stash;String title=snapshot.title,id=song;double bpm=tempo;
        AlertDialog box=dialog("New idea").setView(input).setNegativeButton("Cancel",null).setPositiveButton("Stash",null).create();
        box.setOnShowListener(ignore->box.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            String body=input.getText().toString();if(body.isBlank()){input.setError("Write a line first");return;}
            if(stash!=target){input.setError("The paired library has changed");return;}
            try{perform(PocketStash.passage(body,new JSONArray(),"","",title,id,bpm),"Idea stashed");box.dismiss();}
            catch(Exception e){input.setError("Could not save. Keep this idea open and retry.");}
        }));
        box.show();input.requestFocus();
    }
    private void review(){
        dialog("Choose a new line").setMessage("Your writing changed on Windows. The passage is still in Stash. Tap a line in the writing, then tap + beside the passage to place it again.")
            .setPositiveButton("Got it",(d,w)->{try{stash.dismissReview();header();render(false);}catch(Exception e){message("Could not dismiss");}}).show();
    }
    private void insert(JSONObject entry){
        if(writing==null){message("Open a linked writing in Lyrics first");return;}
        if(snapshot.recording){message("Finish this take before inserting lyrics");return;}
        hideKeyboard();
        int target=last<0?writing.optString("text").split("\n",-1).length-1:Math.max(first,last);
        try{perform(PocketStash.placement(entry,writing,song,target),"Inserted");}
        catch(Exception e){message("Choose a line and try again");}
    }
    private void options(JSONObject item){
        boolean pinned=item.optBoolean("pinned");
        String id=item.optString("id");PocketStash target=stash;
        dialog("Stash").setItems(new String[]{pinned?"Unpin":"Pin to top","Remove from Stash"},(d,i)->{
            if(target!=stash)return;
            try{perform(PocketStash.operation(i==0?"pin":"remove").put("entryId",id).put("pinned",!pinned),
                i==0?(pinned?"Unpinned":"Pinned"):"Removed");}catch(Exception e){message("Change was not saved");}
        }).show();
    }
    private static final Pattern WORD=Pattern.compile("[a-z]+(?:['’][a-z]+)*"),VOWELS=Pattern.compile("[aeiouy]+");
    static int estimate(String line){
        Matcher words=WORD.matcher(line.toLowerCase(Locale.ROOT));int total=0;
        while(words.find()){
            String word=words.group().replace("'","").replace("’","");
            if(word.length()>3&&!word.matches(".*[^aeiouy]le$"))word=word.replaceFirst("e$","");
            if(!word.matches(".*[td]ed$"))word=word.replaceFirst("([^aeiouy])ed$","$1");
            Matcher groups=VOWELS.matcher(word);int count=0;while(groups.find())count++;
            total+=Math.max(1,count);
        }
        return total;
    }
    private void render(boolean top){
        if(top)limit=PAGE;
        if(!opened())return;
        near.setVisibility(tempo>0?View.VISIBLE:View.GONE);
        near.setText("≈ "+bpm(tempo));near.setTextColor(nearby?GREEN:INK);
        review.setVisibility(stash!=null&&stash.needsReview()?View.VISIBLE:View.GONE);
        entries.removeAllViews();
        if(stash==null)return;
        String query=search.getText().toString().trim().toLowerCase(Locale.ROOT);
        try{
            long current=stash.serial();
            if(cached==null||cachedSerial!=current){
                cached=stash.entries();cachedSerial=current;
            }
            JSONArray data=cached;
            String[] terms=query.split("\\s+");
            for(int i=0;i<data.length();i++){
                JSONObject item=data.getJSONObject(i);
                double bpm=item.optDouble("bpm",0);
                JSONArray voices=item.optJSONArray("voices");
                StringBuilder voiceInfo=new StringBuilder();
                boolean matches=bpm>0&&Math.abs(tempo-bpm)<=5;
                for(int k=0;voices!=null&&k<voices.length();k++){
                    JSONObject clip=voices.getJSONObject(k);double speed=clip.optDouble("bpm",0);
                    if(speed>0&&Math.abs(tempo-speed)<=5)matches=true;
                    voiceInfo.append(' ').append(clip.optString("label")).append(' ').append(speed>0?bpm(speed):"");
                }
                if(nearby&&tempo>0&&!matches)continue;
                String origin=item.optString("title"),song=item.optString("song");
                if(!song.isBlank())origin+=(origin.isBlank()?"":" · ")+song;
                String value=item.getString("text");
                String haystack=(value+" "+origin+" "+(bpm>0?bpm(bpm):"")+voiceInfo).toLowerCase(Locale.ROOT);
                boolean found=true;for(String term:terms)if(!haystack.contains(term)){found=false;break;}
                if(!found)continue;
                if(entries.getChildCount()==limit){
                    Button more=button("Show more","Show more saved passages");
                    more.setOnClickListener(v->{limit+=PAGE;render(false);});
                    entries.addView(more,box(-1,dp(44)));break;
                }
                LinearLayout row=layout(false),words=layout(true);
                row.setPadding(dp(6),dp(8),0,dp(8));row.addView(words,new LinearLayout.LayoutParams(0,-2,1));
                String[] lines=value.split("\n",-1);JSONArray counts=item.optJSONArray("syllables");
                for(int j=0;j<lines.length;j++){
                    int n=counts==null?0:counts.optInt(j);if(n==0)n=estimate(lines[j]);
                    LinearLayout part=layout(false);part.setGravity(Gravity.TOP);
                    part.addView(label(n==0?"":String.valueOf(n),13,mint()),box(dp(21),-2));
                    part.addView(label(lines[j],15,INK),new LinearLayout.LayoutParams(0,-2,1));words.addView(part);
                }
                TextView from=label((bpm>0?bpm(bpm)+" · ":"")+(origin.isBlank()?"Quick idea":origin),12,MUTED);
                from.setMaxLines(2);from.setEllipsize(android.text.TextUtils.TruncateAt.END);
                from.setPadding(dp(24),dp(3),0,0);words.addView(from);
                for(int k=0;voices!=null&&k<voices.length();k++){
                    JSONObject clip=voices.getJSONObject(k);
                    double speed=clip.optDouble("bpm",0);
                    String caption="▶  "+clip.optString("label","Voice")+" · "+String.format(Locale.ROOT,"%.1fs",clip.optDouble("duration"))+
                        (speed>0?" · "+bpm(speed):"");
                    Button play=button(caption,"Listen to "+caption);
                    play.setTextColor(GREEN);play.setSingleLine(true);play.setEllipsize(android.text.TextUtils.TruncateAt.END);
                    play.setOnClickListener(v->{
                        if(play.isSelected()){service.stopVoice();return;}
                        play.setSelected(true);play.setText("■  Stop");
                        service.hearVoice(clip.optString("id"),()->{play.setSelected(false);play.setText(caption);});
                    });
                    LinearLayout.LayoutParams size=box(-1,dp(40));size.topMargin=dp(5);words.addView(play,size);
                }
                Button pin=button(item.optBoolean("pinned")?"★":"•••","Passage options");
                if(item.optBoolean("pinned"))pin.setTextColor(GREEN);
                pin.setOnClickListener(v->options(item));
                Button add=button("＋","Insert saved passage");add.setTextColor(GREEN);add.setTextSize(18);
                add.setOnClickListener(v->insert(item));
                row.addView(pin,box(dp(44),dp(44)));row.addView(add,box(dp(44),dp(44)));
                entries.addView(row);
            }
            if(entries.getChildCount()==0)entries.addView(label(data.length()==0?"Hold a lyric line or tap ＋ Idea to save words here.":"No matching lines",14,MUTED));
            if(top)scroller.scrollTo(0,0);
        }catch(Exception e){entries.addView(label("Could not open Stash. Try again.",14,MUTED));}
    }
    private int mint(){return 0xff80daab;}
}
