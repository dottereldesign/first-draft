namespace MusicLab;

public sealed partial class AudioEngine
{
    // Explicit device check only. The probe never creates a take, opens a writer,
    // arms recent capture or sends microphone samples to the interface.
    sealed class ProbeCapture(int rate,Playback signal)
    {
        readonly float[] samples=new float[rate*3];
        int count;
        long firstQpc;
        public bool Interrupted;
        public bool Complete=>signal.Qpc!=0&&firstQpc!=0&&
            (firstQpc-signal.Qpc)/1e7+count/(double)rate>=signal.End;
        public void Add(float[] packet,int length,long qpc,bool badTimestamp,bool discontinuity)
        {
            if(signal.Qpc==0||Complete||Interrupted)return;
            if(badTimestamp||(discontinuity&&count>0)||count+length>samples.Length)
            {Interrupted=true;return;}
            if(count==0)firstQpc=qpc;
            Array.Copy(packet,0,samples,count,length);
            count+=length;
        }
        public TimingProbe.Result Measure()=>TimingProbe.Measure(new AudioData(samples,rate,1),(firstQpc-signal.Qpc)/1e7);
        public void Clear()=>Array.Clear(samples);
    }

    ProbeCapture? timingCapture;
    internal async Task<TimingProbe.Result> MeasureTimingAsync(CancellationToken token)
    {
        var audio=TimingProbe.Signal();
        var signal=new Playback(new MixSnapshot(audio,1,[],1),0,audio.Duration,false);
        var probe=new ProbeCapture(inputRate,signal);
        double previous;
        lock(gate)
        {
            if(!InputReady||!OutputReady||OutputMuted)throw new InvalidOperationException("Connect your microphone and headphones to this PC first.");
            if(Monitor)throw new InvalidOperationException("Turn off live microphone monitoring before checking timing.");
            if(recording!=null||playback!=null||timingCapture!=null)throw new InvalidOperationException("Stop playback or recording before checking timing.");
            token.ThrowIfCancellationRequested();
            previous=lastPosition;
            timingCapture=probe;playback=signal;
        }
        try
        {
            try
            {
                long deadline=Environment.TickCount64+4500;
                while(true)
                {
                    await Task.Delay(20,token);
                    lock(gate)
                    {
                        if(probe.Interrupted||!InputReady||!OutputReady||Environment.TickCount64>=deadline)
                            throw new InvalidOperationException("Audio was interrupted. Try the timing check again.");
                        if(probe.Complete)break;
                    }
                }
            }
            finally
            {
                lock(gate)
                {
                    if(playback==signal)playback=null;
                    timingCapture=null;lastPosition=previous;
                }
            }
            return await Task.Run(probe.Measure,token);
        }
        finally{probe.Clear();}
    }
}
