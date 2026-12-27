package design.dotterel.firstdraft.pocket;

import org.junit.Test;
import static org.junit.Assert.assertEquals;

public class LyricHeadingTest {
    @Test public void savedWritingTempoDoesNotReplaceTitleOrPageNumber(){
        assertEquals("Hook  ·  69 BPM  ·  1 / 3",MainActivity.lyricHeading("Hook",69,1,3));
        assertEquals("Verse  ·  92.1 BPM  ·  2 / 3",MainActivity.lyricHeading("Verse",92.1,2,3));
    }
    @Test public void olderCachedPagesWithoutATempoStillWork(){
        assertEquals("Hook  ·  1 / 2",MainActivity.lyricHeading("Hook",0,1,2));
    }
}
