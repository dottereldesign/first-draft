package design.dotterel.firstdraft.pocket;

import java.util.ArrayList;
import java.util.List;

/** Positions are 48 kHz frames, including a possible pickup before the downbeat.
 * A loop is a musical boundary. A transfer part is only a size boundary. */
final class PassPlan {
    static final long RATE=48_000, PART=8*60*RATE, MIN=RATE/20;
    static final class Part {
        final long offset,frames,start;
        final int pass,number;
        Part(long offset,long frames,long start,int pass,int number){
            this.offset=offset;this.frames=frames;this.start=start;this.pass=pass;this.number=number;
        }
    }
    static List<Part> split(long frames,long start,long from,long to) {
        return split(frames,start,from,to,new long[0]);
    }
    static List<Part> split(long frames,long start,long from,long to,long[] cuts) {
        if(frames<0||from<0||to<0||to!=0&&to-from<MIN)throw new IllegalArgumentException("Invalid recording range");
        List<Part> parts=new ArrayList<>();
        boolean loop=to>from;
        if(loop&&start>=to)start=from+(start-from)%(to-from);
        long pos=0,boundary=to-start;
        int pass=1;
        while(pos<frames){
            long end=loop?Math.min(frames,pass<=cuts.length?cuts[pass-1]:boundary):frames;
            if(end<=pos)throw new IllegalArgumentException("Invalid pass timing");
            long available=end-pos;
            int number=1;
            while(available>0){
                long count=Math.min(PART,available);
                if(available-count<MIN)count=available;
                parts.add(new Part(pos,count,start,pass,number++));
                pos+=count;available-=count;start+=count;
            }
            start=from;pass++;boundary+=to-from;
        }
        return parts;
    }

    // The output clock counts continuously even after many laps. Match it to
    // the lap on which Record was pressed, never the lap on which it stopped.
    static long origin(long mic,long output,double estimate,long from,long to){
        if(mic==0||output==0||to<=from)return output;
        double period=(to-from)/(double)RATE;
        long laps=Math.round(((mic-output)*1e-9-estimate)/period);
        return output+Math.round(laps*period*1e9);
    }
}
