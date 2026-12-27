using NAudio.Dsp;

namespace MusicLab;

// Offline effects only. Each render owns its filters and phase history; originals
// and the recording clock are never changed. Pitch shifting uses NAudio's SMB DSP.
public static class VoiceProcessing
{
    public static bool IsPreset(string preset)=>preset is "slap" or "disco" or "hard_tune" or "robot" or "helium";
    public static bool ValidTuning(VocalSettings s)=>s.Key is >=0 and <12&&s.Scale is "major" or "minor" or "chromatic";
    public static double NearestNote(double midi,int key,string scale)
    {
        int[] intervals=scale=="minor"?[0,2,3,5,7,8,10]:scale=="major"?[0,2,4,5,7,9,11]:[0,1,2,3,4,5,6,7,8,9,10,11];
        int center=(int)Math.Round(midi),best=center;double distance=double.MaxValue;
        for(int note=center-6;note<=center+6;note++)if(intervals.Contains(((note-key)%12+12)%12)&&Math.Abs(note-midi)<distance){best=note;distance=Math.Abs(note-midi);}
        return best;
    }

    // Cumulative mean normalized difference (YIN), with a voiced-confidence gate.
    // Average before downsampling so high vocal harmonics alias less into the detector.
    public static double DetectPitch(float[] samples,int rate,int channels,int center)
    {
        int stride=Math.Max(1,rate/12000),size=768,from=center-size*stride/2;
        var mono=new double[size];double energy=0;
        for(int i=0;i<size;i++){double x=0;for(int j=0;j<stride;j++)for(int ch=0;ch<channels;ch++){int at=(from+i*stride+j)*channels+ch;if(at>=0&&at<samples.Length)x+=samples[at];}mono[i]=x/(stride*channels);energy+=mono[i]*mono[i];}
        if(energy/size<1e-7)return 0;
        double hz=rate/(double)stride;int min=Math.Max(2,(int)(hz/800)),max=Math.Min(size/2,(int)(hz/65));
        var difference=new double[max+1];double sum=0;
        for(int lag=1;lag<=max;lag++){double d=0;for(int i=0;i<size-max;i++){double delta=mono[i]-mono[i+lag];d+=delta*delta;}sum+=d;difference[lag]=sum<=1e-16?1:d*lag/sum;}
        for(int lag=min;lag<max;lag++)if(difference[lag]<.16){while(lag+1<max&&difference[lag+1]<difference[lag])lag++;double a=difference[lag-1],b=difference[lag],c=difference[lag+1],denominator=2*(a-2*b+c);double correction=Math.Abs(denominator)>1e-12?Math.Clamp((a-c)/denominator,-.5,.5):0;return hz/(lag+correction);}
        return 0;
    }

    public static void Process(float[] audio,int rate,int channels,VocalSettings settings,CancellationToken cancellationToken=default)
    {
        int frames=audio.Length/channels;
        if(settings.Preset is "hard_tune" or "helium")Shift(audio,rate,channels,settings,cancellationToken);
        for(int ch=0;ch<channels;ch++)
        {
            var low=BiQuadFilter.LowPassFilter(rate,(float)Math.Min(4200,rate*.4),.707f);
            var delay=new float[Math.Max(2,(int)(rate*.13))];
            for(int i=0;i<frames;i++)
            {
                if(i%8192==0)cancellationToken.ThrowIfCancellationRequested();
                double voice=audio[i*channels+ch];
                switch(settings.Preset)
                {
                    case "slap":
                        int at=i%delay.Length;float echo=low.Transform(delay[at]);delay[at]=(float)(voice+echo*.08);voice=Math.Tanh(voice*1.4)/1.4+echo*.38;break;
                    case "disco":
                        double offset=rate*(.022+.004*Math.Sin(2*Math.PI*.8*i/rate));int near=(int)offset;double blend=offset-near;int a=(i-near+delay.Length)%delay.Length,b=(a-1+delay.Length)%delay.Length;
                        double doubled=delay[a]*(1-blend)+delay[b]*blend;delay[i%delay.Length]=(float)voice;voice+=doubled*.45;break;
                    case "robot":voice*=.2+.8*Math.Sin(2*Math.PI*85*i/rate);break;
                }
                audio[i*channels+ch]=(float)voice;
            }
        }
    }

    private static void Shift(float[] audio,int rate,int channels,VocalSettings settings,CancellationToken cancellationToken)
    {
        const int fft=2048,hop=256;
        int frames=audio.Length/channels;
        var ratios=new float[(frames+fft+hop-1)/hop];double previous=0;
        for(int block=0;block<ratios.Length;block++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double semitones=5;
            if(settings.Preset=="hard_tune")
            {
                double pitch=DetectPitch(audio,rate,channels,Math.Min(frames-1,block*hop));
                double desired=pitch>0?NearestNote(69+12*Math.Log2(pitch/440),settings.Key,settings.Scale)-(69+12*Math.Log2(pitch/440)):0;
                // Fast correction is the intended stylized effect. Unvoiced sections return to unity.
                double follow=1-Math.Exp(-hop/(rate*.008));previous+=follow*(desired-previous);semitones=previous;
            }
            ratios[block]=(float)Math.Pow(2,Math.Clamp(semitones,-12,12)/12);
        }
        for(int ch=0;ch<channels;ch++)
        {
            var shifter=new SmbPitchShifter();var processed=new float[ratios.Length*hop];var chunk=new float[hop];
            for(int block=0;block<ratios.Length;block++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for(int i=0;i<hop;i++){int frame=block*hop+i;chunk[i]=frame<frames?audio[frame*channels+ch]:0;}
                shifter.PitchShift(ratios[block],hop,fft,8,rate,chunk);Array.Copy(chunk,0,processed,block*hop,hop);
            }
            // Flush and remove the phase vocoder's window delay, keeping the take at its song position.
            for(int i=0;i<frames;i++)audio[i*channels+ch]=processed[i+fft-hop];
        }
    }
}
