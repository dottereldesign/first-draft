package design.dotterel.firstdraft.pocket;

import java.util.ArrayList;
import java.util.Arrays;

// Input and media playback can use different hardware clocks (especially
// Bluetooth). Watch the continuous playback position, before it wraps, against
// the number of microphone samples actually written. Keep the source WAV intact.
final class LoopClock {
    private static final int WINDOW=9;
    private final long[] offsets=new long[WINDOW];
    private final ArrayList<Long> played=new ArrayList<>(),captured=new ArrayList<>();
    private long firstOffset,windowMiddle;
    private int n;
    long micOrigin,outputOrigin;

    void sample(long micFrames,long outputFrames,long mic,long output){
        if(micFrames<PassPlan.RATE/3)return; // let the streams settle
        if(micOrigin==0&&mic!=0&&output!=0){
            micOrigin=mic;outputOrigin=output;
        }
        if(n==WINDOW/2)windowMiddle=micFrames;
        offsets[n++]=outputFrames-micFrames;
        if(n<WINDOW)return;
        n=0;
        Arrays.sort(offsets);
        long offset=offsets[WINDOW/2];
        if(played.isEmpty())firstOffset=offset;
        long musical=windowMiddle+offset-firstOffset;
        if(!played.isEmpty()&&musical<=played.get(played.size()-1))return;
        played.add(musical);captured.add(windowMiddle);
    }

    // Convert a downbeat on the output clock to its location in the recording.
    // Ignore small timestamp jitter. The first sample already includes route
    // calibration, so only changes in the relative clock rate matter here.
    long boundary(long nominal){
        if(played.size()<2||nominal<played.get(0))return nominal;
        int lo=0,hi=played.size()-1;
        while(hi-lo>1){
            int middle=(lo+hi)/2;
            if(played.get(middle)<=nominal)lo=middle;else hi=middle;
        }
        long time=played.get(hi);
        long delta=captured.get(hi)-time;
        if(nominal<time){
            double fraction=(nominal-played.get(lo))/(double)(time-played.get(lo));
            long before=captured.get(lo)-played.get(lo);
            delta=before+Math.round((delta-before)*fraction);
        }
        return Math.abs(delta)<PassPlan.RATE/40?nominal:nominal+delta;
    }
}
