using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MusicLab;

public sealed class AudioData(float[] samples, int rate, int channels)
{
    public float[] Samples { get; } = samples;
    public int Rate { get; } = rate;
    public int Channels { get; } = channels;
    public double Duration => (double)Samples.Length / Rate / Channels;
    public static AudioData Load(string path)=>Load(path,CancellationToken.None);
    public static AudioData Load(string path,CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        using var reader = new AudioFileReader(path);
        if(reader.WaveFormat.Channels is <1 or >2)throw new InvalidDataException("Choose mono or stereo audio. Surround audio must be converted to stereo first.");
        const int maxSamples=128_000_000;
        if(reader.Length/4>maxSamples)throw new InvalidDataException("This audio exceeds the 512 MB decoded-audio limit. Use a shorter or lower sample-rate file.");
        // Exact-length PCM (including our own takes) needs one allocation.
        // Compressed readers can report estimates, so grow/shrink as needed.
        var samples=GC.AllocateUninitializedArray<float>((int)Math.Min(reader.Length/4,50_000_000));
        var buffer=new float[16384];int used=0,n;
        while((n=reader.Read(buffer,0,buffer.Length))>0)
        {
            cancel.ThrowIfCancellationRequested();
            if(used>maxSamples-n)throw new InvalidDataException("This audio exceeds the 512 MB decoded-audio limit.");
            for(int i=0;i<n;i++)if(!float.IsFinite(buffer[i]))throw new InvalidDataException("This audio contains invalid samples. Convert it to a fresh WAV and try again.");
            if(used+n>samples.Length)Array.Resize(ref samples,Math.Min(maxSamples,Math.Max(used+n,samples.Length*2)));
            buffer.AsSpan(0,n).CopyTo(samples.AsSpan(used));used+=n;
        }
        if(used!=samples.Length)Array.Resize(ref samples,used);
        return new AudioData(samples,reader.WaveFormat.SampleRate,reader.WaveFormat.Channels);
    }
    public float At(double seconds, int channel)
    {
        var frame = seconds * Rate;
        if (!double.IsFinite(frame) || frame < 0 || frame >= Samples.Length / Channels) return 0;
        var index = (long)frame;
        int ch = Math.Clamp(channel,0,Channels-1), offset = (int)index * Channels + ch;
        var a = Samples[offset]; var b = offset + Channels < Samples.Length ? Samples[offset+Channels] : a;
        return (float)(a + ((double)b-a)*(frame-index));
    }
    public float[] Peaks(int count = 1600)
    {
        count = Math.Min(count, Math.Max(1, Samples.Length / Channels));
        var peaks = new float[count];
        for(int i=0;i<Samples.Length;i++) peaks[Math.Min(count-1, (int)((long)i*count/Samples.Length))] = Math.Max(peaks[Math.Min(count-1,(int)((long)i*count/Samples.Length))], Math.Abs(Samples[i]));
        return peaks;
    }
    public float[] PeaksRange(double start,double end,int count)
    {
        start=Math.Clamp(start,0,Duration);end=Math.Clamp(end,start,Duration);
        count=Math.Clamp(count,1,4096);var peaks=new float[count];
        for(int i=0;i<count;i++)
        {
            int from=(int)Math.Floor((start+(end-start)*i/count)*Rate);
            int to=Math.Min(Samples.Length/Channels,(int)Math.Ceiling((start+(end-start)*(i+1)/count)*Rate));
            for(int f=from;f<to;f++)for(int ch=0;ch<Channels;ch++)peaks[i]=Math.Max(peaks[i],Math.Abs(Samples[f*Channels+ch]));
        }
        return peaks;
    }
    public WaveformData Waveform(int count=1600)=>WaveformRange(0,Duration,count);
    public WaveformData WaveformRange(double start,double end,int count,CancellationToken cancel=default,bool beatDisplay=false)
    {
        cancel.ThrowIfCancellationRequested();
        start=Math.Clamp(start,0,Duration);end=Math.Clamp(end,start,Duration);
        int totalFrames=Samples.Length/Channels,from=Math.Clamp((int)Math.Floor(start*Rate),0,totalFrames),to=Math.Clamp((int)Math.Ceiling(end*Rate),from,totalFrames);
        count=Math.Clamp(Math.Min(count,Math.Max(1,to-from)),1,beatDisplay?32768:4096);
        var energy=beatDisplay?new double[count]:null;
        var peaks=new float[count];var lowEnergy=new double[count];var midEnergy=new double[count];var highEnergy=new double[count];var frames=new int[count];
        // Cascaded one-pole filters give a stable three-band overview without running a large FFT for every pixel.
        double lowState=0,upperState=0,lowAlpha=1-Math.Exp(-2*Math.PI*180/Rate),upperAlpha=1-Math.Exp(-2*Math.PI*2600/Rate);
        int warmFrom=Math.Max(0,from-Rate/20);
        for(int frame=warmFrom;frame<to;frame++)
        {
            if((frame&16383)==0)cancel.ThrowIfCancellationRequested();
            double mono=0,power=0;float peak=0;
            for(int channel=0;channel<Channels;channel++){float sample=Samples[frame*Channels+channel];mono+=sample;if(beatDisplay)power+=(double)sample*sample;peak=Math.Max(peak,Math.Abs(sample));}
            mono/=Channels;lowState+=lowAlpha*(mono-lowState);upperState+=upperAlpha*(mono-upperState);
            if(frame<from)continue;
            int bucket=Math.Min(count-1,(int)((long)(frame-from)*count/Math.Max(1,to-from)));
            // Average channel powers, so opposite-polarity stereo stays visible.
            if(energy!=null)energy[bucket]+=power/Channels;
            double low=lowState,mid=upperState-lowState,high=mono-upperState;
            peaks[bucket]=Math.Max(peaks[bucket],peak);lowEnergy[bucket]+=low*low;midEnergy[bucket]+=mid*mid;highEnergy[bucket]+=high*high;frames[bucket]++;
        }
        var colours=new byte[count*3];
        var rms=beatDisplay?new byte[count]:null;
        for(int i=0;i<count;i++)
        {
            double divisor=Math.Max(1,frames[i]);
            if(rms!=null)rms[i]=(byte)Math.Clamp(Math.Round(Math.Sqrt(energy![i]/divisor)*255),0,255);
            // This weighting counters music's natural energy tilt so hats remain visible beside bass.
            double low=Math.Sqrt(lowEnergy[i]/divisor),mid=Math.Sqrt(midEnergy[i]/divisor)*1.12,high=Math.Sqrt(highEnergy[i]/divisor)*1.7,max=Math.Max(low,Math.Max(mid,high));
            if(max<1e-8)continue;
            // Increase separation between dominant and supporting bands so the overview stays vivid instead of muddy.
            colours[i*3]=(byte)Math.Clamp(Math.Round(Math.Pow(low/max,1.35)*255),0,255);
            colours[i*3+1]=(byte)Math.Clamp(Math.Round(Math.Pow(mid/max,1.35)*255),0,255);
            colours[i*3+2]=(byte)Math.Clamp(Math.Round(Math.Pow(high/max,1.35)*255),0,255);
        }
        return new(peaks,Convert.ToBase64String(colours),rms);
    }
    public double EstimateBpm()
    {
        const int hz = 100;
        var env = new double[(int)Math.Min(Duration,180)*hz];
        for(int i=0;i<env.Length;i++)
        {
            double e=0; int from=i*Rate/hz, end=(i+1)*Rate/hz;
            for(int f=from;f<end;f++) { double s=Samples[f*Channels]; e+=s*s; }
            env[i]=Math.Sqrt(e/Math.Max(1,end-from));
        }
        for(int i=env.Length-1;i>0;i--) env[i]=Math.Max(0,env[i]-env[i-1]);
        double best=0; int bestLag=0;
        for(int lag=hz*60/180;lag<=hz*60/65;lag++)
        {
            double score=0;
            for(int i=lag;i<env.Length;i++) score+=env[i]*env[i-lag];
            score/=Math.Max(1,env.Length-lag);
            if(score>best) { best=score; bestLag=lag; }
        }
        return bestLag==0 ? 0 : Math.Round(60d*hz/bestLag,1);
    }
}
public readonly record struct WaveformData(float[] Peaks,string Spectrum,byte[]? Rms=null);
public static class WaveformSpectrum
{
    public static bool Valid(string? value,int maxBins=4096)
    {
        if(value==null||value.Length>maxBins*4+8)return false;
        if(value.Length==0)return true;
        var bytes=new byte[value.Length];return Convert.TryFromBase64String(value,bytes,out int written)&&written%3==0&&written/3<=maxBins;
    }
}
public record Voice(AudioData Audio,double Start,double TrimStart,double TrimEnd,double Gain) { public bool Instrument { get; init; } }
public sealed class MixSnapshot(AudioData beat, double beatGain, List<Voice> voices, double vocalGain)
{
    readonly Voice[] all=voices.ToArray();
    readonly Voice[][]? seconds=IndexVoices(beat.Duration,voices);
    // Build once, off the audio callback. Keep mix order and the exact trim
    // test, but skip distant takes instead of scanning the whole song for
    // every sample of every channel. Cap both time and reference count.
    static Voice[][]? IndexVoices(double duration,List<Voice> list)
    {
        if(list.Count<8||duration<2||duration>14400)return null;
        int count=(int)Math.Ceiling(duration),references=0;
        var groups=new List<Voice>?[count];
        foreach(var voice in list)
        {
            int first=Math.Clamp((int)Math.Floor(voice.Start+voice.TrimStart-1e-7),0,count-1);
            int last=Math.Clamp((int)Math.Floor(voice.Start+voice.TrimEnd+1e-7),0,count-1);
            references+=Math.Max(0,last-first+1);
            if(references>200_000)return null;
            for(int i=first;i<=last;i++)(groups[i]??=[]).Add(voice);
        }
        return groups.Select(group=>group?.ToArray()??Array.Empty<Voice>()).ToArray();
    }
    public double Duration => beat.Duration;
    public float OutputSample(double time,int channel,int channels)=>channels==1?(Sample(time,0)+Sample(time,1))*.5f:channel<2?Sample(time,channel):0;
    Voice[] Candidates(double time)=>seconds!=null&&time>=0&&time<seconds.Length?seconds[(int)time]:all;
    // Live output and exports share the same pass. Most takes are mono,
    // so interpolate them once and apply that sample to both channels.
    public void Stereo(double time,out float left,out float right)
    {
        double l=beat.At(time,0)*beatGain;
        double r=beat.Channels==1?l:beat.At(time,1)*beatGain;
        foreach(var voice in Candidates(time))
        {
            double local=time-voice.Start;
            if(local<voice.TrimStart||local>=voice.TrimEnd)continue;
            double level=voice.Instrument?1:vocalGain;
            double sample=voice.Audio.At(local,0)*voice.Gain*level;
            l+=sample;
            r+=voice.Audio.Channels==1?sample:voice.Audio.At(local,1)*voice.Gain*level;
        }
        left=(float)l;right=(float)r;
    }
    public float Sample(double time,int channel)
    {
        double v=beat.At(time,channel)*beatGain;
        foreach(var voice in Candidates(time))
        {
            var local=time-voice.Start;
            if(local>=voice.TrimStart && local<voice.TrimEnd) v+=voice.Audio.At(local,channel)*voice.Gain*(voice.Instrument?1:vocalGain);
        }
        return (float)v;
    }
}
public sealed class MixProvider(MixSnapshot mix,double scale=1) : ISampleProvider
{
    long frame;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
    public int Read(float[] buffer,int offset,int count)
    {
        int frames=(int)Math.Min(count/2, Math.Max(0,(long)Math.Ceiling(mix.Duration*48000)-frame));
        for(int i=0;i<frames;i++,frame++)
        {
            mix.Stereo(frame/48000d,out float left,out float right);
            buffer[offset+i*2]=(float)(left*scale);
            buffer[offset+i*2+1]=(float)(right*scale);
        }
        return frames*2;
    }
}
