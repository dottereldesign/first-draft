package design.dotterel.firstdraft.pocket;

import android.app.*;
import android.os.Bundle;
import java.nio.ByteBuffer;
import java.util.concurrent.atomic.AtomicReference;

// Runs with no pairing or microphone permission. Exercise native loading,
// streaming, looping, seeking and stream replacement with silent buffers.
public final class OutputSmokeTest extends Instrumentation {
    @Override public void onCreate(Bundle args){super.onCreate(args);start();}
    @Override public void onStart(){
        StudioOutput player=null;
        Bundle result=new Bundle();
        AtomicReference<String> failure=new AtomicReference<>();
        try{
            PerformanceTest.check(getTargetContext());
            OfflineLibraryTest.check(getTargetContext());
            OfflineStashTest.check(getTargetContext());
            new RouteTiming(getTargetContext(),"headphones");
            LocalAudio audio=new LocalAudio(ByteBuffer.allocate(48000*8),48000,1,2);
            player=new StudioOutput(audio,failure::set);
            player.tracks(new StudioOutput.Clip(audio,.25,0,1));
            player.loop(200,400);player.start();
            Thread.sleep(1500);
            if(!player.isPlaying()||player.getCurrentPosition()<200||player.getCurrentPosition()>=400)
                throw new AssertionError("Loop failed "+failure.get());
            player.pause();player.clearLoop();player.seekTo(500);player.start();
            Thread.sleep(1200);
            if(player.getCurrentPosition()<=500||failure.get()!=null)
                throw new AssertionError("Seek failed "+failure.get());
            player.pause();player.seekTo(3750);player.repeat(true);player.start();
            Thread.sleep(900);
            if(!player.isPlaying()||player.getCurrentPosition()>=2000)throw new AssertionError("Whole instrumental did not repeat");
            long first=player.songOrigin;
            player.tracks();player.repeat(false);
            Thread.sleep(200);
            if(!player.isPlaying()||first!=0&&Math.abs(player.songOrigin-first)>150000000L)
                throw new AssertionError("Repeat toggle restarted the audio stream");
            result.putString("result","PASS, output timestamp available = "+(player.songOrigin!=0));
            finish(Activity.RESULT_OK,result);
        }catch(Throwable problem){
            result.putString("failure",android.util.Log.getStackTraceString(problem));
            finish(Activity.RESULT_CANCELED,result);
        }finally{if(player!=null)player.release();}
    }
}
