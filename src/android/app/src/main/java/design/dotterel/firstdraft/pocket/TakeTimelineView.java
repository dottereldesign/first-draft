package design.dotterel.firstdraft.pocket;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.view.MotionEvent;
import android.view.View;

final class TakeTimelineView extends View {
    interface SeekListener { void seek(int milliseconds); }
    private final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
    private double duration,position;private double[] starts=new double[0],lengths=new double[0];private SeekListener listener;

    TakeTimelineView(Context context){super(context);setContentDescription("Song timeline. Grey is the instrumental; coloured areas contain takes.");setFocusable(true);}
    void setSeekListener(SeekListener value){listener=value;}
    void setData(double duration,double position,double[] starts,double[] lengths){this.duration=Math.max(0,duration);this.position=Math.max(0,position);this.starts=starts==null?new double[0]:starts;this.lengths=lengths==null?new double[0]:lengths;invalidate();}

    @Override protected void onDraw(Canvas canvas){super.onDraw(canvas);float w=getWidth(),h=getHeight(),middle=h*.5f;paint.setStrokeWidth(dp(2));paint.setStrokeCap(Paint.Cap.ROUND);
        paint.setColor(Color.rgb(88,92,98));for(int x=2;x<w;x+=4){if(x%20==2)canvas.drawLine(x,middle-dp(3),x,middle+dp(3),paint);}
        if(duration>0){for(int i=0;i<starts.length&&i<lengths.length;i++){float left=(float)(Math.max(0,starts[i])/duration*w),right=(float)(Math.min(duration,starts[i]+Math.max(.08,lengths[i]))/duration*w);paint.setColor(Color.argb(135,i%2==0?80:112,i%2==0?210:184,i%2==0?151:240));canvas.drawRoundRect(left,dp(7),Math.max(left+dp(3),right),h-dp(7),dp(4),dp(4),paint);}}
        float head=duration<=0?0:(float)(position/duration*w);paint.setColor(Color.rgb(244,244,240));paint.setStrokeWidth(dp(2));canvas.drawLine(head,dp(3),head,h-dp(3),paint);
    }
    @Override public boolean onTouchEvent(MotionEvent event){
        if(!isEnabled()||duration<=0||getWidth()<=0)return false;
        switch(event.getActionMasked()){
            case MotionEvent.ACTION_DOWN:case MotionEvent.ACTION_MOVE:
                getParent().requestDisallowInterceptTouchEvent(true);position=Math.max(0,Math.min(1,event.getX()/getWidth()))*duration;invalidate();return true;
            case MotionEvent.ACTION_UP:
                position=Math.max(0,Math.min(1,event.getX()/getWidth()))*duration;getParent().requestDisallowInterceptTouchEvent(false);if(listener!=null)listener.seek((int)(position*1000));performClick();return true;
            case MotionEvent.ACTION_CANCEL:getParent().requestDisallowInterceptTouchEvent(false);return true;
            default:return super.onTouchEvent(event);
        }
    }
    @Override public boolean performClick(){super.performClick();return true;}
    @Override public boolean onKeyDown(int key,android.view.KeyEvent event){if(isEnabled()&&duration>0&&(key==android.view.KeyEvent.KEYCODE_DPAD_LEFT||key==android.view.KeyEvent.KEYCODE_DPAD_RIGHT)){position=Math.max(0,Math.min(duration,position+(key==android.view.KeyEvent.KEYCODE_DPAD_LEFT?-5:5)));if(listener!=null)listener.seek((int)(position*1000));invalidate();return true;}return super.onKeyDown(key,event);}
    private float dp(int value){return value*getResources().getDisplayMetrics().density;}
}
