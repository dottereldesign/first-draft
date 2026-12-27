namespace MusicLab;

public static class AnalysisTests
{
    public static void Run(Action<bool,string> check)
    {
        const int rate=22050,seconds=16;var samples=new float[rate*seconds*2];
        int[] chord=[0,4,7];
        for(int f=0;f<rate*seconds;f++)
        {
            double value=0;foreach(int semitone in chord)value+=.045*Math.Sin(2*Math.PI*261.625565*Math.Pow(2,semitone/12d)*f/rate);
            int beat=(int)Math.Round(f/(rate*.5));double within=f-beat*rate*.5;
            if(within>=0&&within<rate*.012)value+=(beat%4==0?.8:.42)*Math.Exp(-within/(rate*.0025));
            samples[f*2]=samples[f*2+1]=(float)value;
        }
        var analysis=InstrumentalAnalyzer.Analyze(new AudioData(samples,rate,2));
        check(Math.Abs(analysis.Bpm-120)<=.1,$"Instrumental analysis finds a synthetic 120 BPM pulse train (found {analysis.Bpm:0.0})");
        check(analysis.Beats.Count>=30&&analysis.Downbeats.Count>=7,"Instrumental analysis returns usable beat and downbeat positions");
        check(analysis.Key=="C"&&analysis.Scale=="major","Instrumental analysis identifies a sustained C major harmony");
        check(analysis.KeyRegions.Count>0&&analysis.KeyRegions.All(r=>r.End>r.Start),"Section-aware key analysis covers the instrumental with valid regions");
        check(double.IsFinite(analysis.IntegratedLufs)&&analysis.TruePeakDb<=1,"Loudness and true-peak analysis returns finite safe values");
        var syncopated=PulseGrid(138);
        check(syncopated.Bpm==138&&syncopated.AlternateBpm==69&&syncopated.TempoConfidence>=.62,
            $"Beat and bar repeats resolve a loud backbeat with fast subdivisions (found {syncopated.Bpm} BPM)");
        check(syncopated.Downbeats.Count>16&&Math.Abs(syncopated.Downbeats[16]-(.06+64*60d/138))<.04,
            "Fractional beat spacing keeps the bar grid aligned after 64 beats");
        var fractional=PulseGrid(92.1);
        check(fractional.Bpm==92.1&&fractional.AlternateBpm==184.2,"Fractional tempos are retained when supported by the rhythm");
        var silent=InstrumentalAnalyzer.Analyze(new AudioData(new float[rate*3],rate,1));
        check(silent.Bpm==0&&silent.TempoConfidence==0&&silent.Beats.Count==0,"Silence does not manufacture a beat grid");
        var quiet=new float[rate*2];for(int i=0;i<quiet.Length;i++)quiet[i]=(float)(.1*Math.Sin(2*Math.PI*1000*i/rate));
        var level=AudioMetrics.Measure(new AudioData(quiet,rate,1));
        check(Math.Abs(level.TruePeakDb+20)<1,"True-peak analysis measures a known -20 dBFS sine");
        var project=new Project{Duration=80,Bpm=120,GridOffset=.25,Anchor=17};var four=BeatGridSelection.At(project,4);var sixteen=BeatGridSelection.At(project,16);
        check(Math.Abs(four.Start-16.25)<1e-9&&Math.Abs(four.End-24.25)<1e-9,"Four-bar loop snaps to the corrected downbeat before the anchor");
        check(Math.Abs(sixteen.Start-16.25)<1e-9&&Math.Abs(sixteen.End-48.25)<1e-9,"Sixteen-bar loop uses the same corrected grid without drift");
    }

    static InstrumentalAnalysis PulseGrid(double bpm)
    {
        const int rate=11025;
        var samples=new float[rate*32];
        for(int i=0;;i++)
        {
            int start=(int)Math.Round((.06+i*30/bpm)*rate);
            if(start+70>=samples.Length)break;
            double gain=(i%8) switch { 0=>.55,4=>1,2 or 6=>.18,_=>.075 };
            for(int j=0;j<70;j++)samples[start+j]=(float)(gain*Math.Exp(-j/15d));
        }
        return InstrumentalAnalyzer.Analyze(new AudioData(samples,rate,1));
    }
}
