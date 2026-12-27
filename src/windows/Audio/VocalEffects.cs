using NAudio.Dsp;

namespace MusicLab;

// Render a trimmed take once, then read immutable samples for playback, seeks and export.
// No DSP state is shared with the microphone, another take, or another loop iteration.
public static class VocalEffects
{
    public static bool Valid(VocalSettings? s)=>s!=null&&(s.Preset is "dry" or "clean" or "punchy" or "spacey"||VoiceProcessing.IsPreset(s.Preset))&&VoiceProcessing.ValidTuning(s)&&double.IsFinite(s.Amount)&&s.Amount>=0&&s.Amount<=1;
    public static bool Active(VocalSettings s)=>s.Preset!="dry"&&!s.Bypassed&&s.Amount>0;
    public static double Delay(double bpm)=>Math.Clamp(30/(bpm>=40&&double.IsFinite(bpm)?bpm:90),.075,.6);
    public static double Tail(VocalSettings s,double bpm)=>!Active(s)?0:s.Preset=="spacey"?Delay(bpm)*4+.35:s.Preset=="slap"?.3:s.Preset=="disco"?.04:0;
    public static Voice Dry(Take t,AudioData audio)=>new(audio,t.Start,t.TrimStart,t.TrimEnd,t.Gain);
    public static Voice Render(Take t,AudioData source,double bpm,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if(!Valid(t.Effects))throw new InvalidDataException("Invalid vocal preset settings.");
        if(!Active(t.Effects)||t.TrimEnd<=t.TrimStart)return Dry(t,source);
        int rate=source.Rate,channels=source.Channels;
        int length=(int)Math.Ceiling((t.TrimEnd-t.TrimStart)*rate-1e-7);
        int tail=(int)Math.Ceiling(Tail(t.Effects,bpm)*rate);
        if((long)(length+tail)*channels>128_000_000)throw new InvalidDataException("This take is too long to process. Trim it first.");
        var output=new float[(length+tail)*channels];
        double rawEnergy=0;long rawCount=0;
        for(int i=0;i<length;i++)for(int ch=0;ch<channels;ch++)
        {double x=source.At(t.TrimStart+i/(double)rate,ch);if(Math.Abs(x)>1e-5){rawEnergy+=x*x;rawCount++;}}
        double rawRms=Math.Sqrt(rawEnergy/Math.Max(1,rawCount));
        double inputGain=Math.Clamp(.12/Math.Max(rawRms,1e-8),.25,8);
        bool punch=t.Effects.Preset=="punchy",space=t.Effects.Preset=="spacey";
        for(int ch=0;ch<channels;ch++)
        {
            float F(double hz)=>(float)Math.Min(hz,rate*.4);
            var rumble=BiQuadFilter.HighPassFilter(rate,F(punch?95:75),.707f);
            var mud=BiQuadFilter.PeakingEQ(rate,F(260),.9f,-2.5f);
            var presence=BiQuadFilter.PeakingEQ(rate,F(3200),.8f,punch?2.5f:1.2f);
            var sibilance=BiQuadFilter.HighPassFilter(rate,F(4800),.707f);
            var echoFilter=BiQuadFilter.LowPassFilter(rate,F(3800),.707f);
            int delayFrames=Math.Max(1,(int)Math.Round(Delay(bpm)*rate));
            var delay=new float[delayFrames];
            var roomA=new float[Math.Max(1,(int)(rate*.071))];var roomB=new float[Math.Max(1,(int)(rate*.113))];
            double envelope=0,ess=0,attack=Math.Exp(-1d/(rate*.004)),release=Math.Exp(-1d/(rate*.09));
            for(int i=0;i<length+tail;i++)
            {
                if(i%8192==0)cancellationToken.ThrowIfCancellationRequested();
                double x=i<length?source.At(t.TrimStart+i/(double)rate,ch)*inputGain:0;
                // A short edge ramp avoids a new discontinuity feeding resonant filters at the trim.
                if(i<length)x*=Math.Min(1,Math.Min(i+1,length-i)/(rate*.003));
                float eq=presence.Transform(mud.Transform(rumble.Transform((float)Math.Clamp(x,-8,8))));
                double magnitude=Math.Abs(eq),coefficient=magnitude>envelope?attack:release;
                envelope=coefficient*envelope+(1-coefficient)*magnitude;
                double threshold=punch?.085:.13,ratio=punch?4:2.5;
                double compression=envelope>threshold?Math.Pow(envelope/threshold,1/ratio-1):1;
                double vocal=punch?eq*(.7*compression+.3):eq*compression;
                float high=sibilance.Transform((float)vocal);ess=.98*ess+.02*Math.Abs(high);
                vocal-=high*(1-1/(1+Math.Max(0,ess/.035-1)*1.8));
                if(punch)vocal=Math.Tanh(vocal*1.7)/1.7;
                if(space)
                {
                    int d=i%delayFrames,a=i%roomA.Length,b=i%roomB.Length;
                    float echo=echoFilter.Transform(delay[d]);delay[d]=(float)(vocal+echo*.28);
                    double room=roomA[a]+roomB[b];roomA[a]=(float)(vocal+roomA[a]*.32);roomB[b]=(float)(vocal+roomB[b]*.27);
                    vocal+=echo*.32+room*.085;
                }
                output[i*channels+ch]=(float)(vocal/inputGain);
            }
        }
        if(VoiceProcessing.IsPreset(t.Effects.Preset))VoiceProcessing.Process(output,rate,channels,t.Effects,cancellationToken);
        double wetEnergy=0;long wetCount=0;
        for(int i=0;i<length*channels;i++)if(Math.Abs(output[i])>1e-5){wetEnergy+=(double)output[i]*output[i];wetCount++;}
        double wetRms=Math.Sqrt(wetEnergy/Math.Max(1,wetCount));
        double match=wetRms>1e-9?Math.Clamp(rawRms/wetRms,.25,4):1;
        double peak=output.Select(x=>Math.Abs((double)x)).DefaultIfEmpty().Max();
        if(peak*match>.98)match=.98/peak;
        double amount=t.Effects.Amount;
        for(int i=0;i<length+tail;i++)for(int ch=0;ch<channels;ch++)
        {
            double dry=i<length?source.At(t.TrimStart+i/(double)rate,ch):0;
            double wet=output[i*channels+ch]*match;
            if(tail>0&&i>=length)wet*=Math.Min(1,(length+tail-i)/(rate*.025));
            output[i*channels+ch]=(float)(dry*(1-amount)+wet*amount);
        }
        var audio=new AudioData(output,rate,channels);
        return new Voice(audio,t.Start+t.TrimStart,0,audio.Duration,t.Gain);
    }
    // Active-sample RMS avoids long silent gaps dominating a take comparison.
    public static double Level(Voice voice,double start,double end)
    {
        double from=Math.Max(voice.TrimStart,start-voice.Start),to=Math.Min(voice.TrimEnd,end-voice.Start);
        double energy=0;long count=0;
        for(long i=(long)Math.Ceiling(from*voice.Audio.Rate);i<(long)Math.Floor(to*voice.Audio.Rate);i++)
            for(int ch=0;ch<voice.Audio.Channels;ch++)
            {double x=voice.Audio.At(i/(double)voice.Audio.Rate,ch)*voice.Gain;if(Math.Abs(x)>1e-5){energy+=x*x;count++;}}
        return Math.Sqrt(energy/Math.Max(1,count));
    }
}

public sealed class VocalRenderCache
{
    readonly Dictionary<string,Voice> entries=[];
    long samples;
    public void Clear(){entries.Clear();samples=0;}
    public Voice Get(Project p,Take t,AudioData audio)
    {
        if(!VocalEffects.Active(t.Effects))return VocalEffects.Dry(t,audio);
        string key=Json.Encode(new{t.File,t.CleanFile,t.UseClean,t.Start,t.TrimStart,t.TrimEnd,t.Effects,p.Bpm,audio.Rate,audio.Channels});
        if(entries.TryGetValue(key,out var existing))return existing with{Gain=t.Gain};
        var voice=VocalEffects.Render(t,audio,p.Bpm);
        if(samples+voice.Audio.Samples.Length>32_000_000)Clear();
        if(voice.Audio.Samples.Length<=32_000_000){entries[key]=voice;samples+=voice.Audio.Samples.Length;}
        return voice;
    }
}
