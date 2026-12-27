namespace MusicLab;

public sealed record RecentSnapshot(float[] Samples,int Rate,double SongStart,bool TimingWarning,long Epoch);

// Caller serialises access. Storage is allocated at arm time, never in Add.
public sealed class RecentAudio
{
    float[] ring=[];int rate,head,count;double end;long stopped,epoch;bool warning;
    public bool Armed { get; private set; }
    public void Arm(bool armed,int sampleRate,int seconds=10){Armed=armed;rate=sampleRate;ring=armed?new float[checked(sampleRate*Math.Clamp(seconds,5,15))]:[];Clear();}
    public void Clear(){head=count=0;end=0;stopped=0;warning=false;epoch++;}
    public void Stop(long now){if(stopped==0)stopped=now;}
    public void Add(float[] samples,int first,int length,double songStart,bool timingWarning)
    {
        if(!Armed||length<=0)return;
        if(count>0&&Math.Abs(songStart-end)>1.5/rate)Clear();
        stopped=0;warning|=timingWarning;
        for(int i=first;i<first+length;i++){ring[head]=samples[i];head=(head+1)%ring.Length;count=Math.Min(count+1,ring.Length);}
        end=songStart+length/(double)rate;
    }
    public RecentSnapshot Take(long now)
    {
        if(stopped!=0&&now-stopped>100_000_000)Clear();
        if(!Armed||count==0)throw new InvalidOperationException("No recent phrase is available. Arm Remember, then play the instrumental and sing.");
        var data=new float[count];int first=(head-count+ring.Length)%ring.Length;
        for(int i=0;i<count;i++)data[i]=ring[(first+i)%ring.Length];
        return new RecentSnapshot(data,rate,end-count/(double)rate,warning,epoch);
    }
    // Consume only frames made durable. New microphone packets may have arrived during the save.
    public void Commit(RecentSnapshot saved)
    {
        if(saved.Epoch!=epoch)return;
        double savedEnd=saved.SongStart+saved.Samples.Length/(double)saved.Rate;
        int keep=Math.Clamp((int)Math.Round((end-savedEnd)*rate),0,count);
        count=keep;if(count==0)Clear();
    }
}
