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
            result.putString("result","PASS, output timestamp available = "+(player.songOrigin!=0));
            finish(Activity.RESULT_OK,result);
        }catch(Throwable problem){
            result.putString("failure",android.util.Log.getStackTraceString(problem));
            finish(Activity.RESULT_CANCELED,result);
        }finally{if(player!=null)player.release();}
    }
}
