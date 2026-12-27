namespace MusicLab;

// Compare what the microphone actually heard against the expected speaker
// times. The four different sweeps help distinguish echoes and nearby pulses.
internal static class TimingProbe
{
    internal readonly record struct Result(bool Reliable,double DelayMs,double SpreadMs,int Matches);
    const int ProbeRate=48000,AnalysisRate=8000;
    const double Length=.08;
    static readonly (double Time,int Low,int High)[] Pulses=[
        (.25,500,3050),(.77,2900,650),(1.30,900,2120),(1.84,2300,995)
    ];

    static float Chirp(double time,int startHz,int endHz,double phaseShift=0)
    {
        double envelope=Math.Sin(Math.PI*time/Length);
        double phase=time*(startHz+.5*(endHz-startHz)*time/Length);
        return (float)(.085*envelope*envelope*Math.Sin(2*Math.PI*phase+phaseShift));
    }

    internal static AudioData Signal()
    {
        var samples=new float[ProbeRate*5/2];
        foreach(var (time,start,end) in Pulses)
        {
            int offset=(int)Math.Round(time*ProbeRate);
            for(int i=0;i<Length*ProbeRate;i++)samples[offset+i]=Chirp(i/(double)ProbeRate,start,end);
        }
        return new AudioData(samples,ProbeRate,1);
    }

    // captureStartSeconds is signed (first capture QPC - first signal QPC),
    // expressed in seconds, without any previously saved device correction.
    internal static Result Measure(AudioData captured,double captureStartSeconds)
    {
        if(!double.IsFinite(captureStartSeconds)||Math.Abs(captureStartSeconds)>1||
           captured.Rate<8000||captured.Channels is <1 or >2)return default;
        // Work at a common rate independent of the input and playback devices.
        const int lead=AnalysisRate*15/100,tail=AnalysisRate*55/100;
        var reference=new float[(int)(Length*AnalysisRate)];
        var quadrature=new float[reference.Length];
        var mic=new float[lead+reference.Length+tail];
        var scores=new double[lead+tail+1];
        var delays=new List<double>(Pulses.Length);
        foreach(var (time,start,end) in Pulses)
        {
            double energy=0;
            for(int i=0;i<reference.Length;i++)
            {
                double x=reference[i]=Chirp(i/(double)AnalysisRate,start,end);
                quadrature[i]=Chirp(i/(double)AnalysisRate,start,end,Math.PI/2);
                energy+=x*x;
            }
            for(int i=0;i<mic.Length;i++)
            {
                double t=time-captureStartSeconds+(i-lead)/(double)AnalysisRate;
                float x=captured.At(t,0);
                if(captured.Channels==2)x=.5f*(x+captured.At(t,1));
                if(!float.IsFinite(x))return default;
                mic[i]=x;
            }

            // Match both phases to tolerate gain, polarity and speaker phase
            // changes. Reject silence and competing echoes at other delays.
            int best=0;
            for(int offset=0;offset<scores.Length;offset++)
            {
                double real=0,imaginary=0,power=0;
                for(int i=0;i<reference.Length;i++)
                {
                    double x=mic[offset+i];
                    real+=x*reference[i];imaginary+=x*quadrature[i];power+=x*x;
                }
                scores[offset]=power<reference.Length*1e-10?0:Math.Sqrt((real*real+imaginary*imaginary)/(power*energy));
                if(scores[offset]>scores[best])best=offset;
            }
            if(scores[best]<.30)continue;
            bool ambiguous=false;
            for(int i=0;i<scores.Length;i++)
                if(Math.Abs(i-best)>AnalysisRate*3/1000&&scores[i]>.8*scores[best]){ambiguous=true;break;}
            if(!ambiguous)delays.Add((best-lead)*1000d/AnalysisRate);
        }
        if(delays.Count==0)return default;
        delays.Sort();
        double median=(delays[(delays.Count-1)/2]+delays[delays.Count/2])/2;
        double spread=delays[^1]-delays[0];
        return new Result(delays.Count==Pulses.Length&&spread<=4,median,spread,delays.Count);
    }
}
