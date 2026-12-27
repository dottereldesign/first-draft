namespace MusicLab;

internal static class TimingProbeTests
{
    internal static void Run(Action<bool,string> check)
    {
        var signal=TimingProbe.Signal();
        check(signal.Duration==2.5&&signal.Samples.All(s=>Math.Abs(s)<.09),
            "Timing check uses a short, quiet reference");
        // Simulate independent capture clocks. No physical endpoints are used.
        TimingProbe.Result Simulate(int rate,double first,Func<double,double> delay,
            double gain=.12,double noise=0,double echo=0)
        {
            var random=new Random(145);
            var samples=new float[(int)(rate*2.5)];
            for(int i=0;i<samples.Length;i++)
            {
                double t=first+i/(double)rate;
                double sent=t-delay(t)/1000;
                samples[i]=(float)(gain*(signal.At(sent,0)+echo*signal.At(sent-.027,0))+
                    noise*(random.NextDouble()*2-1));
            }
            return TimingProbe.Measure(new AudioData(samples,rate,1),first);
        }
        var late=Simulate(44100,-.04835,_=>38.3,noise:.001,echo:.2);
        check(late.Reliable&&late.Matches==4&&Math.Abs(late.DelayMs-38.3)<.25&&late.SpreadMs<.5,
            "Timing check measures late audio across sample rates, pre-roll, noise and a weak echo");
        var early=Simulate(16000,.014,_=>-12.5,gain:-.08);
        check(early.Reliable&&Math.Abs(early.DelayMs+12.5)<.25,
            "Timing check preserves negative offsets with an inverted mic and a later capture start");
        var slow=Simulate(48000,-.025,_=>325);
        check(slow.Reliable&&Math.Abs(slow.DelayMs-325)<.25,
            "Timing check distinguishes high latency from the following pulse");
        var drift=Simulate(48000,0,t=>10+12*t);
        check(!drift.Reliable&&drift.Matches==4&&drift.SpreadMs>12,
            "A varying delay cannot become a fixed timing recommendation");
        var silent=Simulate(48000,0,_=>0,gain:0);
        var noisy=Simulate(48000,0,_=>0,gain:0,noise:.01);
        var ambiguous=Simulate(48000,0,_=>20,echo:1);
        check(!silent.Reliable&&!noisy.Reliable&&!ambiguous.Reliable,
            "Silence, unrelated noise and equally strong echoes cannot pass the timing check");
        var missing=TimingProbe.Measure(new AudioData(signal.Samples[..72000],signal.Rate,1),0);
        check(!missing.Reliable&&missing.Matches==3,"Missing final timing pulse prevents a recommendation");
    }
}
