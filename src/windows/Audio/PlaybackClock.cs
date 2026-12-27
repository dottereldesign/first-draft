namespace MusicLab;

// The device may freeze at the last submitted frame when its queue runs dry.
// Check the presentation time of each packet against the sample timeline, not
// the interval between UI ticks or callbacks. A single late callback is harmless
// when Windows still had queued samples.
internal struct PlaybackClock
{
    long origin,submitted,candidate;
    int confirmations;

    // Returns a confirmed shift in 100 ns ticks. Count all queued mix frames
    // across loop wraps, independently of the playhead within the song.
    public long Observe(long packetQpc,int frames,int rate)
    {
        if(submitted==0)origin=packetQpc;
        long delta=packetQpc-origin-(long)Math.Round(submitted*1e7/rate);
        submitted+=frames;
        if(Math.Abs(delta)<40_000){confirmations=0;return 0;}
        if(confirmations==0||Math.Abs(delta-candidate)>20_000)
        {
            candidate=delta;confirmations=1;return 0;
        }
        if(++confirmations<3)return 0;
        confirmations=0;
        origin+=delta;
        return delta;
    }
}
