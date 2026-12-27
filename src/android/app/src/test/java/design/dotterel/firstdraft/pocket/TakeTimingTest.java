package design.dotterel.firstdraft.pocket;
import org.junit.Test;
import static org.junit.Assert.*;
import java.nio.*;
import java.util.Random;

public class TakeTimingTest {
    @Test public void signedPlacement(){
        assertEquals(-.23,TakeTiming.placement(1000000000L,1080000000L,0,150),1e-9);
        assertEquals(14.9,TakeTiming.placement(16000000000L,1000000000L,15,100),1e-9);
        assertEquals(6.2,TakeTiming.placement(0,0,6.3,100),1e-9);
        assertEquals(6.2,TakeTiming.placement(1,2,6.3,100),1e-9);
    }
    @Test public void calibrationRejectsWeakAndInconsistentMatches(){
        float[] ref=new float[12000],mic=new float[9000];
        assertNull(TakeTiming.residual(ref,mic));
        Random random=new Random(14);
        for(int i=0;i<ref.length;i++)ref[i]=random.nextFloat()-.5f;
        for(int ms:new int[]{-62,0,185,370}){
            for(int i=0;i<mic.length;i++)mic[i]=ref[i+1200-ms*2]+.2f*random.nextFloat();
            assertEquals(Integer.valueOf(ms),TakeTiming.residual(ref,mic));
        }
        for(int i=0;i<mic.length;i++)mic[i]=ref[i+1200-i/1400*60];
        assertNull(TakeTiming.residual(ref,mic));
    }
    @Test public void signedSourceAndTrimOnOneTimeline() throws Exception {
        ByteBuffer data=ByteBuffer.allocate(20).order(ByteOrder.LITTLE_ENDIAN);
        for(int i=0;i<5;i++)data.putFloat(i);
        data.flip();
        LocalAudio audio=new LocalAudio(data,48000,1,4);
        float[] mix=new float[8];
        new StudioOutput.Clip(audio,-1./48000,1./48000,3./48000).add(mix,0,4,0);
        assertArrayEquals(new float[]{2,2,3,3,0,0,0,0},mix,0);
    }
}
