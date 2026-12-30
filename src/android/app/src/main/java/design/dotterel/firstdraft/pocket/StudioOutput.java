package design.dotterel.firstdraft.pocket;

import android.os.Handler;
import android.os.Looper;
import java.nio.*;
import java.util.Arrays;
import java.util.function.Consumer;

final class StudioOutput {
    static { System.loadLibrary("studio"); }
    private static native long open();
    private static native int write(long stream,ByteBuffer pcm,int offset,int count);
    private static native long origin(long stream);
    private static native int device(long stream);
    private static native void close(long stream);

    static final class Clip {
        final LocalAudio audio;
        final long start,source,end;
        Clip(LocalAudio audio,double start,double source,double duration){
            this.audio=audio;
            this.start=Math.round(start*48000);
            this.source=Math.round(source*48000);
            this.end=this.start+Math.round(48000*(duration>0?duration:audio.frames/(double)audio.rate-source));
        }
        void add(float[] mix,int offset,int count,long song){
            long first=Math.max(song,start),last=Math.min(song+count,end);
            if(last>first)audio.mix(mix,offset+(int)(first-song),(int)(last-first),source+first-start);
        }
    }
    final LocalAudio beat;
    final long length;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final Consumer<String> completion;
    private volatile Clip[] tracks=new Clip[0];
    private volatile int generation;
    private volatile boolean playing,repeat;
    private volatile long position,loopFrom,loopTo;
    volatile long songOrigin,presented;
    volatile int deviceId;
    StudioOutput(LocalAudio beat,Consumer<String> completion){
        this.beat=beat;this.completion=completion;
        length=Math.round(beat.frames*48000.0/beat.rate);
    }
    void setVolume(float l,float r){beat.setVolume(l,r);}
    void tracks(Clip... clips){tracks=clips;}
    boolean isPlaying(){return playing;}
    int getDuration(){return beat.getDuration();}
    int getCurrentPosition(){return (int)(position/48);}
    long playhead(){return position;}
    long repeatFrom(){return loopTo>0?loopFrom:0;}
    long repeatTo(){return loopTo>0?loopTo:repeat?length:0;}
    boolean repeating(){return repeat;}
    // Change whole-song repeat without reopening the device or flushing the
    // Bluetooth buffer. A selected section takes precedence while previewing.
    void repeat(boolean enabled){repeat=enabled;}
    void release(){pause();}
    void pause(){generation++;playing=false;}
    void seekTo(int ms){
        boolean resume=playing;
        pause();position=Math.max(0,Math.min(length,ms*48L));
        if(resume)start();
    }
    void loop(int from,int to){
        loopFrames(from*48L,to*48L);
    }
    void loopFrames(long from,long to){
        long last=Math.min(length,to);
        if(from<0||last<=from)throw new IllegalArgumentException("Empty loop");
        pause();loopFrom=from;loopTo=last;position=loopFrom;
    }
    void clearLoop(){
        if(loopTo==0)return;
        boolean resume=playing;pause();loopTo=0;
        if(resume)start();
    }
    void start(){
        if(playing)return;
        playing=true;songOrigin=0;presented=position;
        int token=++generation;
        long first=position,from=loopFrom,to=loopTo;
        new Thread(()->render(token,first,from,to),"StudioAAudio").start();
    }
    private final Object streamLock=new Object();
    private void render(int token,long first,long from,long to){
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO);
        synchronized(streamLock){
            if(token!=generation)return;
            long stream=open();
            try{
                if(stream==0)throw new IllegalStateException("Could not start the audio output.");
                ByteBuffer buffer=ByteBuffer.allocateDirect(480*8).order(ByteOrder.nativeOrder());
                FloatBuffer floats=buffer.asFloatBuffer();
                float[] mix=new float[960];
                long frame=first,written=0,clock=0,wrapped=0;
                int stalls=0;
                while(token==generation){
                    Arrays.fill(mix,0);
                    Clip[] current=tracks;
                    for(int offset=0;offset<480;){
                        if(to>from&&frame>=to)frame=from;
                        else if(to==0&&frame>=length&&repeat){frame=0;wrapped+=length;}
                        int n=(int)Math.min(480-offset,(to>from?to:length)-frame);
                        if(n<=0)break;
                        beat.mix(mix,offset,n,frame);
                        for(Clip clip:current)clip.add(mix,offset,n,frame);
                        frame+=n;offset+=n;
                    }
                    floats.clear();floats.put(mix);
                    for(int done=0;done<480;){
                        if(token!=generation)return;
                        int count=write(stream,buffer,done,480-done);
                        if(count<0||count==0&&++stalls>8)throw new IllegalStateException("Audio output changed. Check your headphones and press Play.");
                        if(count>0)stalls=0;
                        done+=count;
                    }
                    written+=480;
                    long stamp=origin(stream);
                    if(token!=generation)return;
                    if(stamp!=0){
                        clock=stamp;
                        songOrigin=stamp-first*1000000000L/48000;
                    }
                    deviceId=device(stream);
                    long heard=first+(clock==0?written:Math.max(0,Math.round((System.nanoTime()-clock)*0.000048)));
                    presented=heard;
                    if(to>from&&heard>=to)heard=from+(heard-from)%(to-from);
                    else if(to==0&&heard>=length)heard-=Math.min(wrapped,heard/length*length);
                    position=Math.min(length,heard);
                    if(to==0&&!repeat&&heard>=length)break;
                }
                finish(token,"");
            }catch(Exception e){finish(token,e.getMessage());}
            finally{if(stream!=0)close(stream);}
        }
    }
    private void finish(int token,String message){
        main.post(()->{if(token==generation){playing=false;completion.accept(message);}});
    }
}
