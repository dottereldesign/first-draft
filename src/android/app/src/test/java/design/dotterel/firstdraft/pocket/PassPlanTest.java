package design.dotterel.firstdraft.pocket;

import org.junit.Test;
import static org.junit.Assert.*;

public class PassPlanTest {
    private static final long RATE=PassPlan.RATE;

    @Test public void halfHourDriveKeepsEveryFrame(){
        var passes=PassPlan.split(31*60*RATE,0,0,150*RATE);
        assertEquals(13,passes.size());
        long cursor=0;
        for(int i=0;i<passes.size();i++){
            var part=passes.get(i);
            assertEquals(i+1,part.pass);
            assertEquals(0,part.start);
            assertEquals(cursor,part.offset);
            cursor+=part.frames;
        }
        assertEquals(31*60*RATE,cursor);
        assertEquals(60*RATE,passes.get(12).frames);
    }

    @Test public void punchIntoRehearsalAndKeepPartialLastLoop(){
        var passes=PassPlan.split(11*RATE,13*RATE,10*RATE,15*RATE);
        assertEquals(3,passes.size());
        assertEquals(2*RATE,passes.get(0).frames);
        assertEquals(13*RATE,passes.get(0).start);
        assertEquals(10*RATE,passes.get(1).start);
        assertEquals(5*RATE,passes.get(1).frames);
        assertEquals(4*RATE,passes.get(2).frames);
    }

    @Test public void veryLongSongTransfersAsContiguousParts(){
        for(long loop:new long[]{0,40*60*RATE}){
            var parts=PassPlan.split(34*60*RATE,2*RATE,0,loop);
            assertEquals(5,parts.size());
            long frames=0;
            for(var part:parts){
                assertEquals(frames,part.offset);
                assertEquals(2*RATE+frames,part.start);
                assertEquals(1,part.pass);
                assertTrue(part.frames<600*RATE);
                frames+=part.frames;
            }
            assertEquals(34*60*RATE,frames);
        }
    }

    @Test public void firstDownbeatPickupAndExactBoundary(){
        var passes=PassPlan.split(10*RATE+2400,-2400,0,5*RATE);
        assertEquals(2,passes.size());
        assertEquals(-2400,passes.get(0).start);
        assertEquals(5*RATE+2400,passes.get(0).frames);
        assertEquals(5*RATE,passes.get(1).frames);
        assertEquals(0,PassPlan.split(12000,5*RATE,0,5*RATE).get(0).start);
    }

    @Test public void hardwareClockAlignsAfterManyRepeats(){
        long origin=1_000_000_000L;
        long mic=origin+1_000_000_000L*(90*7+17)+12_000_000;
        long cycle=PassPlan.origin(mic,origin,17.1,10*RATE,100*RATE);
        assertEquals(17.012,TakeTiming.placement(mic,cycle,17.1,0),.000001);
        assertEquals(16.862,TakeTiming.placement(mic,cycle,17.1,150),.000001);
        assertEquals(origin,PassPlan.origin(0,origin,1,0,12*RATE));
    }

    @Test(expected=IllegalArgumentException.class) public void rejectEmptyLoop(){
        PassPlan.split(40000,0,123,123);
    }

    @Test public void driftFollowsPlaybackWithoutLosingSamples(){
        LoopClock clock=new LoopClock();
        // A slow output clock presents 120 fewer frames every second.
        for(int i=0;i<=2700;i++){
            long input=RATE+i*4800;
            clock.sample(input,17*RATE+input-i*12,11+i,40+i);
        }
        assertEquals(11,clock.micOrigin);
        assertEquals(40,clock.outputOrigin);
        long first=clock.boundary(120*RATE),second=clock.boundary(240*RATE);
        assertEquals((120+118.6/399)*RATE,first,5);
        assertEquals((240+238.6/399)*RATE,second,5);
        long frames=250*RATE;
        var parts=PassPlan.split(frames,0,0,120*RATE,new long[]{first,second,frames});
        assertEquals(3,parts.size());
        assertEquals(first,parts.get(1).offset);
        assertEquals(second,parts.get(2).offset);
        assertEquals(frames,parts.stream().mapToLong(part->part.frames).sum());
    }

    @Test public void ignoreSchedulingJitterAndSingleLateSamples(){
        LoopClock clock=new LoopClock();
        for(int i=0;i<600;i++){
            long frame=RATE+i*4800;
            clock.sample(frame,frame+9*RATE+(i%9==4?-10000:240*(i%3)),0,0);
        }
        assertEquals(50*RATE,clock.boundary(50*RATE));
    }
}
