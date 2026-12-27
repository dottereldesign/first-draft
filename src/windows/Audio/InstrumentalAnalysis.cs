using System.Numerics;

namespace MusicLab;

public sealed class InstrumentalAnalysis
{
    public int Version { get; set; } = 1;
    public double Bpm { get; set; }
    public double AlternateBpm { get; set; }
    public double TempoConfidence { get; set; }
    public List<double> Beats { get; set; } = [];
    public List<double> Downbeats { get; set; } = [];
    public string Key { get; set; } = "";
    public string Scale { get; set; } = "";
    public string AlternateKey { get; set; } = "";
    public string AlternateScale { get; set; } = "";
    public double KeyConfidence { get; set; }
    public List<KeyRegion> KeyRegions { get; set; } = [];
    public double IntegratedLufs { get; set; }
    public double TruePeakDb { get; set; }
    public DateTime AnalyzedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class KeyRegion
{
    public double Start { get; set; }
    public double End { get; set; }
    public string Key { get; set; } = "";
    public string Scale { get; set; } = "";
    public double Confidence { get; set; }
}

public readonly record struct LevelMetrics(double IntegratedLufs,double TruePeakDb);
public readonly record struct BarLoop(double Start,double End);

public static class BeatGridSelection
{
    public static BarLoop At(Project project,int bars)
    {
        if(project.Bpm<=0||!double.IsFinite(project.Bpm))throw new InvalidOperationException("Analyse or set the BPM first.");
        bars=Math.Clamp(bars,1,64);double bar=240/project.Bpm;
        double start=project.Anchor>=project.GridOffset?project.GridOffset+Math.Floor((project.Anchor-project.GridOffset+.05)/bar)*bar:project.GridOffset;
        start=Math.Clamp(start,0,project.Duration);return new(start,Math.Min(project.Duration,start+bars*bar));
    }
}

public static class InstrumentalAnalyzer
{
    const int AnalysisRate=11025,Frame=1024,Hop=256;
    static readonly string[] Notes=["C","C#","D","D#","E","F","F#","G","G#","A","A#","B"];
    static readonly double[] Major=[6.35,2.23,3.48,2.33,4.38,4.09,2.52,5.19,2.39,3.66,2.29,2.88];
    static readonly double[] Minor=[6.33,2.68,3.52,5.38,2.60,3.53,2.54,4.75,3.98,2.69,3.34,3.17];

    public static InstrumentalAnalysis Analyze(AudioData source)
    {
        var mono=Resample(source,AnalysisRate);
        var onset=OnsetEnvelope(mono);
        var tempo=Tempo(onset,source.Duration);
        var tonal=Keys(mono,source.Duration,tempo.Bpm);
        var level=AudioMetrics.Measure(source);
        return new InstrumentalAnalysis{
            Bpm=Math.Round(tempo.Bpm,1),AlternateBpm=Math.Round(tempo.Alternate,1),TempoConfidence=tempo.Confidence,
            Beats=tempo.Beats,Downbeats=tempo.Downbeats,Key=tonal.Best.Key,Scale=tonal.Best.Scale,
            AlternateKey=tonal.Second.Key,AlternateScale=tonal.Second.Scale,KeyConfidence=tonal.Best.Confidence,
            KeyRegions=tonal.Regions,IntegratedLufs=level.IntegratedLufs,TruePeakDb=level.TruePeakDb
        };
    }

    static float[] Resample(AudioData source,int rate)
    {
        int count=(int)Math.Min(int.MaxValue-1,Math.Ceiling(source.Duration*rate));var result=new float[count];
        for(int i=0;i<count;i++){double t=i/(double)rate;double sum=0;for(int c=0;c<source.Channels;c++)sum+=source.At(t,c);result[i]=(float)(sum/source.Channels);}
        return result;
    }

    static double[] OnsetEnvelope(float[] audio)
    {
        int frames=Math.Max(1,(audio.Length-Frame)/Hop+1),bins=Frame/2;var result=new double[frames];
        var previous=new double[bins];var buffer=new Complex[Frame];
        for(int at=0;at<frames;at++)
        {
            int start=at*Hop;for(int i=0;i<Frame;i++){double w=.5-.5*Math.Cos(2*Math.PI*i/(Frame-1));buffer[i]=new Complex((start+i<audio.Length?audio[start+i]:0)*w,0);}
            Fft(buffer);double flux=0;
            for(int k=4;k<bins;k++){double hz=k*(double)AnalysisRate/Frame;if(hz>5000)break;double magnitude=Math.Log(1+buffer[k].Magnitude);double rise=magnitude-previous[k];if(rise>0)flux+=rise;previous[k]=magnitude;}
            result[at]=flux;
        }
        // Local adaptive whitening keeps loud intros and quiet verses comparable.
        var smooth=new double[frames];for(int i=0;i<frames;i++){double mean=0;int from=Math.Max(0,i-21),to=Math.Min(frames,i+22);for(int j=from;j<to;j++)mean+=result[j];mean/=to-from;smooth[i]=Math.Max(0,result[i]-mean*.72);}
        double rms=Math.Sqrt(smooth.Select(x=>x*x).Average());if(rms>1e-9)for(int i=0;i<smooth.Length;i++)smooth[i]/=rms;
        return smooth;
    }

    sealed record TempoResult(double Bpm,double Alternate,double Confidence,List<double> Beats,List<double> Downbeats);
    // Check the pulse, backbeat, and repeated bars together. A single short lag can
    // mistake syncopation or a loud subdivision for the beat of the entire track.
    static TempoResult Tempo(double[] onset,double duration)
    {
        const double fps=AnalysisRate/(double)Hop;
        const int minBpm=55,maxBpm=200;
        var unknown=new TempoResult(0,0,0,[],[]);
        if(duration<2||onset.Count(x=>x>.8)<4)return unknown;
        double floor=Math.Pow(onset.Average(),2); // envelope has unit RMS
        var correlations=new Dictionary<int,double>();
        double CorrelationAt(int lag)
        {
            if(lag>onset.Length/2)return 0;
            if(correlations.TryGetValue(lag,out var value))return value;
            double dot=0,a=0,b=0;
            for(int i=lag;i<onset.Length;i++)
            {
                double x=onset[i],y=onset[i-lag];
                dot+=x*y;a+=x*x;b+=y*y;
            }
            return correlations[lag]=dot/Math.Sqrt(Math.Max(1e-12,a*b));
        }
        double Repeat(double lag)
        {
            int n=(int)lag;
            return CorrelationAt(n)*(1-(lag-n))+CorrelationAt(n+1)*(lag-n);
        }

        int[] weights=[2,2,1,3,1,1,1,3];
        double Score(double bpm)
        {
            double lag=60*fps/bpm,sum=0,total=0;
            for(int i=0;i<weights.Length;i++)
            {
                if(lag*(i+1)>onset.Length/2)break;
                sum+=Repeat(lag*(i+1))*weights[i];total+=weights[i];
            }
            return total>0?sum/total:0;
        }
        var candidates=Enumerable.Range(minBpm*10,(maxBpm-minBpm)*10+1)
            .Select(i=>(Bpm:i/10d,Score:Score(i/10d))).ToArray();
        var best=candidates.MaxBy(x=>x.Score);
        if(best.Score<=floor+.035)return unknown;
        // When both counts are supported, favour a practical grid for writing.
        double bpm=best.Bpm;
        if(bpm*3<=maxBpm&&Score(bpm*3)>=best.Score*.88&&Score(bpm*1.5)>=best.Score*.88)bpm*=1.5;
        else if(bpm<80&&Score(bpm*2)>=best.Score*.82)bpm*=2;
        else if(bpm>160&&Score(bpm/2)>=best.Score*.94)bpm/=2;

        // Fit the distance of repeated bars to a fractional beat interval. Near
        // each predicted bar, interpolate the actual correlation peak between
        // adjacent samples. Longer spans constrain the phase most strongly.
        double interval=60*fps/bpm,xy=0,xx=0;
        for(int span=4;span<=64&&span*interval<onset.Length*.45;span+=4)
        {
            int lag=(int)Math.Round(span*interval);
            int peak=lag;
            for(int j=lag-2;j<=lag+2;j++)
                if(CorrelationAt(j)>CorrelationAt(peak))peak=j;
            double left=CorrelationAt(peak-1),centre=CorrelationAt(peak),right=CorrelationAt(peak+1);
            double curvature=2*centre-left-right;
            if(centre<floor+.035||curvature<=0||centre<left||centre<right)continue;
            double distance=peak+.5*(right-left)/curvature;
            double weight=centre-floor;
            xy+=weight*span*distance;
            xx+=weight*span*span;
            interval=xy/xx;
        }
        bpm=Math.Clamp(Math.Round(60*fps/interval,1),minBpm,maxBpm);
        // Half and double time express the same pulse. Only unrelated grids
        // compete for confidence, and weak or very short evidence stays uncertain.
        double rival=candidates.Where(x=>Math.Abs(x.Bpm/bpm-1)>.025&&
            Math.Abs(x.Bpm/bpm-2)>.05&&Math.Abs(x.Bpm/bpm-.5)>.0125).Max(x=>x.Score);
        double strength=Math.Clamp((best.Score-floor)/.5,0,1);
        double separation=Math.Clamp((best.Score-rival)/.15,0,1);
        double confidence=strength*(.28+.72*separation)*Math.Min(1,duration*bpm/720);
        double alternate=bpm>=110?bpm/2:bpm*2;

        // Fold using the actual fractional period. Rounding it to whole hops
        // before aligning the grid shifts the phase over the course of a song.
        double period=60/bpm,framesPerBeat=period*fps;
        const int bins=96;
        // Flux rises on the leading side of the analysis window. Map frame
        // starts back to attacks using the window centre plus half a hop.
        const double attackOffset=Frame/(2d*Hop)+.5;
        var phase=new double[bins];
        for(int i=0;i<onset.Length;i++)
        {
            double pos=(i+attackOffset)/framesPerBeat*bins;
            int bin=(int)pos;
            phase[bin%bins]+=onset[i]*(1-(pos-bin));
            phase[(bin+1)%bins]+=onset[i]*(pos-bin);
        }
        double PhaseScore(int bin)
        {
            double sum=0;
            int radius=(int)Math.Ceiling(bins*1.5/framesPerBeat);
            for(int i=-radius;i<=radius;i++)sum+=phase[(bin+i+bins)%bins]*(1-Math.Abs(i)/(radius+1d));
            return sum;
        }
        double first=Enumerable.Range(0,bins).MaxBy(PhaseScore)*period/bins;
        if(period-first<.015)first=0;
        var beats=new List<double>();
        for(double t=first;t<duration;t+=period)beats.Add(Math.Round(t,6));
        var accents=new double[4];
        for(int i=0;i<beats.Count;i++)
        {
            int frame=(int)Math.Round(beats[i]*fps-attackOffset);
            for(int j=-1;j<=1;j++)
                if(frame+j>=0&&frame+j<onset.Length)accents[i%4]+=onset[frame+j]*(j==0?1:.5);
        }
        int downPhase=Array.IndexOf(accents,accents.Max());
        // On a beat-aligned intro the loudest hit may be the snare on beat 3.
        if(downPhase==2&&first<.12&&accents[0]>=accents[2]*.25)downPhase=0;
        var downbeats=beats.Skip(downPhase).Where((_,i)=>i%4==0).ToList();
        return new TempoResult(bpm,alternate,confidence,beats,downbeats);
    }

    readonly record struct KeyGuess(string Key,string Scale,double Confidence,double Score);
    sealed record TonalResult(KeyGuess Best,KeyGuess Second,List<KeyRegion> Regions);
    static TonalResult Keys(float[] audio,double duration,double bpm)
    {
        const int frame=4096,hop=2048;var global=new double[12];var windows=new List<(double Start,double End,double[] Chroma)>();
        double windowSeconds=bpm>0?Math.Clamp(60/bpm*32,10,24):16;int windowSamples=Math.Max(frame,(int)(windowSeconds*AnalysisRate));
        for(int start=0;start<audio.Length;start+=windowSamples)
        {
            int end=Math.Min(audio.Length,start+windowSamples);var chroma=new double[12];
            for(int at=start;at<end;at+=hop)
            {
                var fft=new Complex[frame];for(int i=0;i<frame;i++){double w=.5-.5*Math.Cos(2*Math.PI*i/(frame-1));fft[i]=new Complex((at+i<audio.Length?audio[at+i]:0)*w,0);}Fft(fft);
                for(int k=1;k<frame/2;k++)
                {
                    double hz=k*(double)AnalysisRate/frame;if(hz<55||hz>3500)continue;double midi=69+12*Math.Log2(hz/440);int pc=((int)Math.Round(midi)%12+12)%12;
                    double energy=Math.Log(1+fft[k].Magnitude);chroma[pc]+=energy*energy/Math.Sqrt(hz);
                }
            }
            Normalize(chroma);for(int i=0;i<12;i++)global[i]+=chroma[i]*(end-start);windows.Add((start/(double)AnalysisRate,end/(double)AnalysisRate,chroma));
        }
        Normalize(global);var guesses=Rank(global);var regions=new List<KeyRegion>();
        foreach(var window in windows)
        {
            var guess=Rank(window.Chroma)[0];var region=new KeyRegion{Start=window.Start,End=Math.Min(duration,window.End),Key=guess.Key,Scale=guess.Scale,Confidence=guess.Confidence};
            var last=regions.LastOrDefault();if(last!=null&&last.Key==region.Key&&last.Scale==region.Scale){last.End=region.End;last.Confidence=(last.Confidence+region.Confidence)/2;}else regions.Add(region);
        }
        return new TonalResult(guesses[0],guesses[1],regions);
    }

    static List<KeyGuess> Rank(double[] chroma)
    {
        var values=new List<KeyGuess>();for(int tonic=0;tonic<12;tonic++)foreach(var scale in new[]{"major","minor"})
        {
            var profile=scale=="major"?Major:Minor;double score=Correlation(chroma,profile,tonic);values.Add(new KeyGuess(Notes[tonic],scale,0,score));
        }
        values=values.OrderByDescending(x=>x.Score).ToList();double spread=Math.Max(.08,values[0].Score-values[^1].Score);double confidence=Math.Clamp((values[0].Score-values[1].Score)/spread*3.2,0,1);
        values[0]=values[0] with{Confidence=confidence};values[1]=values[1] with{Confidence=Math.Clamp(confidence*.72,0,1)};return values;
    }
    static double Correlation(double[] input,double[] profile,int tonic)
    {
        double ai=input.Average(),ap=profile.Average(),dot=0,a=0,b=0;for(int i=0;i<12;i++){double x=input[(i+tonic)%12]-ai,y=profile[i]-ap;dot+=x*y;a+=x*x;b+=y*y;}return dot/Math.Sqrt(Math.Max(1e-12,a*b));
    }
    static void Normalize(double[] values){double sum=values.Sum();if(sum>1e-12)for(int i=0;i<values.Length;i++)values[i]/=sum;}
    static void Fft(Complex[] values)
    {
        int n=values.Length;for(int i=1,j=0;i<n;i++){int bit=n>>1;for(;j>=bit;bit>>=1)j-=bit;j+=bit;if(i<j)(values[i],values[j])=(values[j],values[i]);}
        for(int len=2;len<=n;len<<=1){var root=Complex.FromPolarCoordinates(1,-2*Math.PI/len);for(int i=0;i<n;i+=len){var w=Complex.One;for(int j=0;j<len/2;j++){Complex u=values[i+j],v=values[i+j+len/2]*w;values[i+j]=u+v;values[i+j+len/2]=u-v;w*=root;}}}
    }
}

public static class AudioMetrics
{
    public static LevelMetrics Measure(AudioData audio)=>Measure(audio.Duration,audio.Channels,(t,c)=>audio.At(t,c));
    public static LevelMetrics Measure(MixSnapshot mix)=>Measure(mix.Duration,2,(t,c)=>mix.Sample(t,c));
    static LevelMetrics Measure(double duration,int channels,Func<double,int,float> sample)
    {
        const int rate=48000;int block=(int)(.4*rate),step=(int)(.1*rate),frames=(int)Math.Ceiling(duration*rate);var energies=new List<double>();double truePeak=0;
        var weighted=Enumerable.Range(0,channels).Select(_=>new KWeight(rate)).ToArray();var ring=Enumerable.Range(0,channels).Select(_=>new double[block]).ToArray();var sums=new double[channels];
        var previous=new double[channels];
        for(int f=0;f<frames;f++)
        {
            int slot=f%block;for(int c=0;c<channels;c++)
            {
                double raw=sample(f/(double)rate,c);truePeak=Math.Max(truePeak,Math.Abs(raw));
                if(f+1<frames)
                {
                    double p0=f>0?previous[c]:raw,p1=raw,p2=sample((f+1)/(double)rate,c),p3=f+2<frames?sample((f+2)/(double)rate,c):p2;
                    for(int q=1;q<4;q++){double t=q/4d,t2=t*t,t3=t2*t;double v=.5*((2*p1)+(-p0+p2)*t+(2*p0-5*p1+4*p2-p3)*t2+(-p0+3*p1-3*p2+p3)*t3);truePeak=Math.Max(truePeak,Math.Abs(v));}
                }
                previous[c]=raw;
                double value=weighted[c].Process(raw),square=value*value;sums[c]+=square-ring[c][slot];ring[c][slot]=square;
            }
            if(f+1>=block&&(f+1-block)%step==0)energies.Add(sums.Sum()/block);
        }
        double L(double e)=>-0.691+10*Math.Log10(Math.Max(1e-15,e));var absolute=energies.Where(e=>L(e)>-70).ToList();double preliminary=absolute.Count>0?L(absolute.Average()):-120;var gated=absolute.Where(e=>L(e)>preliminary-10).ToList();double integrated=gated.Count>0?L(gated.Average()):-120;
        return new LevelMetrics(Math.Round(integrated,1),Math.Round(20*Math.Log10(Math.Max(1e-9,truePeak)),1));
    }
    sealed class KWeight
    {
        readonly Biquad shelf,highpass;public KWeight(int rate){shelf=Biquad.HighShelf(rate,1681.974,4,.7072);highpass=Biquad.HighPass(rate,38.135,.5003);}public double Process(double x)=>highpass.Process(shelf.Process(x));
    }
    sealed class Biquad
    {
        readonly double b0,b1,b2,a1,a2;double x1,x2,y1,y2;Biquad(double b0,double b1,double b2,double a0,double a1,double a2){this.b0=b0/a0;this.b1=b1/a0;this.b2=b2/a0;this.a1=a1/a0;this.a2=a2/a0;}
        public double Process(double x){double y=b0*x+b1*x1+b2*x2-a1*y1-a2*y2;x2=x1;x1=x;y2=y1;y1=y;return y;}
        public static Biquad HighPass(double rate,double f,double q){double w=2*Math.PI*f/rate,c=Math.Cos(w),s=Math.Sin(w),a=s/(2*q);return new((1+c)/2,-(1+c),(1+c)/2,1+a,-2*c,1-a);}
        public static Biquad HighShelf(double rate,double f,double gain,double q){double A=Math.Pow(10,gain/40),w=2*Math.PI*f/rate,c=Math.Cos(w),s=Math.Sin(w),alpha=s/(2*q),r=2*Math.Sqrt(A)*alpha;return new(A*((A+1)+(A-1)*c+r),-2*A*((A-1)+(A+1)*c),A*((A+1)+(A-1)*c-r),(A+1)-(A-1)*c+r,2*((A-1)-(A+1)*c),(A+1)-(A-1)*c-r);}
    }
}
