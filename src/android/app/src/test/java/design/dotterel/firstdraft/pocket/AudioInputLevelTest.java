package design.dotterel.firstdraft.pocket;
import org.junit.Test;
import static org.junit.Assert.*;
public class AudioInputLevelTest {
 @Test public void signedFullScaleAndSilence(){double[] p=AudioInputLevel.measure(new byte[]{0,0,0,(byte)128},4);assertEquals(1,p[0],0.00001);assertEquals(Math.sqrt(.5),p[1],0.00001);assertEquals(0,AudioInputLevel.measure(new byte[8],8)[1],0);}
 @Test public void halfScaleAndPartialByte(){double[] p=AudioInputLevel.measure(new byte[]{0,64,99},3);assertEquals(.5,p[0],0.00001);assertEquals(.5,p[1],0.00001);}
 @Test(expected=IllegalArgumentException.class) public void invalidCountRejected(){AudioInputLevel.measure(new byte[2],4);}
}
