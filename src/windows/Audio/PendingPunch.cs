namespace MusicLab;

// GetBuffer returns audio in the shared mix format. The endpoint's position
// counter can run at a different rate. Only packet lengths advance the WAV.
// Use timestamps at the two cut points and to size an explicit discontinuity.
internal struct CaptureTimeline
{
    long nextQpc;
    public long FirstQpc { get; private set; }
    public bool Warning { get; private set; }

    public (int From,int Count,int Gap) Slice(int rate,long start,long end,long qpc,int frames,bool discontinuity,bool badTimestamp)
    {
        int from=FirstQpc!=0?0:(int)Math.Clamp(Math.Ceiling((start-qpc)*rate/1e7),0,frames);
        int to=end==long.MaxValue?frames:(int)Math.Clamp(Math.Ceiling((end-qpc)*rate/1e7),0,frames);
        if(to<=from)return default;
        long first=qpc+(long)Math.Round(from*1e7/rate);
        int gap=0;
        // Never throw away delivered samples to compensate for a timestamp or
        // counter moving backwards. A flagged gap can only add bounded silence.
        if(discontinuity&&!badTimestamp&&nextQpc!=0&&first-nextQpc>20_000)
            gap=(int)Math.Clamp(Math.Round((first-nextQpc)*rate/1e7),0,rate*2);
        Warning|=badTimestamp||discontinuity&&FirstQpc!=0;
        if(FirstQpc==0)FirstQpc=first;
        nextQpc=badTimestamp?0:qpc+(long)Math.Round(to*1e7/rate);
        return (from,to-from,gap);
    }
}

// The decision between play/stop and a live punch comes after key-down.
// Only retain samples from that press, for at most a second, only in RAM.
// The audio engine serialises access. A tap never opens a take or a file.
internal sealed class PendingPunch(int rate)
{
    public long Token { get; private set; }
    public long Pressed { get; private set; }
    public long FirstQpc=>Timeline.FirstQpc;
    public int Frames { get; private set; }
    public int Silence { get; private set; }
    public bool Warning=>Timeline.Warning;
    public CaptureTimeline Timeline;
    public float[] Samples { get; }=new float[rate];
    public void Start(long token,long time)
    {
        Clear();Token=token;Pressed=time;
    }
    public void Clear()
    {
        Array.Clear(Samples,0,Frames);
        Token=Pressed=0;Frames=Silence=0;Timeline=default;
    }
    public bool Matches(long token,long time)=>token>0&&token==Token&&time>=Pressed&&time-Pressed<10_000_000;
    public void Add(float[] packet,int count,long qpc,bool discontinuity,bool badTimestamp=false)
    {
        if(Token==0)return;
        if(qpc-Pressed>=10_000_000){Clear();return;}
        var (from,length,gap)=Timeline.Slice(rate,Pressed,long.MaxValue,qpc,count,discontinuity,badTimestamp);
        if(length==0)return;
        if(Frames+gap+length>Samples.Length){Clear();return;}
        if(gap>0){Array.Clear(Samples,Frames,gap);Silence+=gap;Frames+=gap;}
        Array.Copy(packet,from,Samples,Frames,length);
        Frames+=length;
    }
}
