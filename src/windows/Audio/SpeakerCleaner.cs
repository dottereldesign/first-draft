using NAudio.Wave;

namespace MusicLab;

public sealed record SpeakerCleanResult(AudioData Audio,double DelayMs,double ReductionDb,int Quality,double Correlation);

/// <summary>
/// Removes a known loudspeaker reference from a phone microphone capture. This is
/// intentionally conservative: a sparse adaptive room filter learns only while a
/// strong reference is present, and the original recording is always retained.
/// </summary>
public static class SpeakerCleaner
{
    // Direct sound plus a sparse 24 ms room tail. Sparse taps make long phone takes
    // practical without pretending the speaker-to-microphone path is one gain value.
    static readonly int[] Taps=[0,1,2,3,4,6,8,12,16,24,32,48,64,96,128,192,256,384,512,768,1024,1152];

    public static SpeakerCleanResult Process(AudioData microphone,AudioData instrumental,double timelineStart)
    {
        if(microphone.Duration<.05)throw new InvalidDataException("The phone recording is empty.");
        int rate=microphone.Rate,frames=microphone.Samples.Length/microphone.Channels;
        var mic=new float[frames];
        for(int i=0;i<frames;i++){double sum=0;for(int c=0;c<microphone.Channels;c++)sum+=microphone.Samples[i*microphone.Channels+c];mic[i]=(float)(sum/microphone.Channels);}
        int delay=EstimateDelay(mic,rate,instrumental,timelineStart,out double correlation);
        var output=new float[frames];var weights=new double[Taps.Length];double before=0,after=0,echoEnergy=0;
        // A small initial direct-path estimate speeds convergence on short takes.
        weights[0]=Math.Clamp(correlation,-.85,.85);
        int warm=Math.Min(frames,rate*2);double strength=.92;
        for(int i=0;i<frames;i++)
        {
            double predicted=0,power=1e-7;
            for(int k=0;k<Taps.Length;k++)
            {
                double reference=Reference(instrumental,timelineStart+(i-delay-Taps[k])/(double)rate);
                predicted+=weights[k]*reference;power+=reference*reference;
            }
            double residual=mic[i]-strength*predicted;
            // Freeze most adaptation during probable near-end speech (double talk).
            double referenceLevel=Math.Sqrt(power/Taps.Length),adapt=referenceLevel>.008&&Math.Abs(mic[i])<Math.Max(.08,Math.Abs(predicted)*3.2)?.065:0;
            if(i<warm)adapt*=1.6;
            if(adapt>0)
            {
                double error=mic[i]-predicted,normal=adapt/(power+1e-5);
                for(int k=0;k<Taps.Length;k++)
                {
                    double reference=Reference(instrumental,timelineStart+(i-delay-Taps[k])/(double)rate);
                    weights[k]=Math.Clamp(weights[k]+normal*error*reference,-2,2);
                }
            }
            // Soft-limit only impossible excursions introduced by a bad reference fit.
            if(Math.Abs(residual)>1)residual=Math.Tanh(residual);
            output[i]=(float)residual;before+=mic[i]*mic[i];after+=residual*residual;echoEnergy+=predicted*predicted;
        }
        double reduction=10*Math.Log10((before+1e-12)/(after+1e-12));
        // A quality score communicates confidence, not a claim that every vocal is isolated.
        int quality=(int)Math.Clamp(Math.Round(Math.Abs(correlation)*65+Math.Clamp(reduction,0,12)*2.5),0,100);
        return new(new AudioData(output,rate,1),delay*1000d/rate,Math.Round(reduction,1),quality,correlation);
    }

    static int EstimateDelay(float[] mic,int rate,AudioData beat,double start,out double bestCorrelation)
    {
        int step=Math.Max(1,rate/4000),from=-rate/10,to=rate*3/4,best=0;double bestAbs=0,bestSigned=0;
        // Cap the analysis at 20 seconds; long enough to reject vocals, short enough to finish immediately.
        int end=Math.Min(mic.Length,rate*20);
        for(int delay=from;delay<=to;delay+=Math.Max(1,rate/500))
        {
            double xy=0,xx=0,yy=0;int count=0;
            for(int i=0;i<end;i+=step)
            {
                double x=Reference(beat,start+(i-delay)/(double)rate),y=mic[i];
                if(Math.Abs(x)<.006)continue;xy+=x*y;xx+=x*x;yy+=y*y;count++;
            }
            double value=count<100?0:xy/Math.Sqrt(xx*yy+1e-12),abs=Math.Abs(value);
            if(abs>bestAbs){bestAbs=abs;bestSigned=value;best=delay;}
        }
        // Refine around the coarse 2 ms candidate at quarter-millisecond resolution.
        int radius=Math.Max(1,rate/400),fine=Math.Max(1,rate/4000),coarse=best;
        for(int delay=coarse-radius;delay<=coarse+radius;delay+=fine)
        {
            double xy=0,xx=0,yy=0;int count=0;
            for(int i=0;i<end;i+=step){double x=Reference(beat,start+(i-delay)/(double)rate),y=mic[i];if(Math.Abs(x)<.006)continue;xy+=x*y;xx+=x*x;yy+=y*y;count++;}
            double value=count<100?0:xy/Math.Sqrt(xx*yy+1e-12),abs=Math.Abs(value);if(abs>bestAbs){bestAbs=abs;bestSigned=value;best=delay;}
        }
        bestCorrelation=bestSigned;return best;
    }

    static double Reference(AudioData source,double seconds)
    {
        if(seconds<0||seconds>=source.Duration)return 0;
        double sum=0;for(int c=0;c<source.Channels;c++)sum+=source.At(seconds,c);return sum/source.Channels;
    }

    public static void Write(AudioData audio,string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer=new WaveFileWriter(path,WaveFormat.CreateIeeeFloatWaveFormat(audio.Rate,audio.Channels));
        writer.WriteSamples(audio.Samples,0,audio.Samples.Length);
    }
}
