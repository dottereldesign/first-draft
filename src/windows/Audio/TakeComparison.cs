namespace MusicLab;

public sealed record ComparisonPlan(MixSnapshot A,MixSnapshot B,double Start,double End,double GainA,double GainB);
public static class TakeComparison
{
    public static ComparisonPlan Build(Project p,Take a,Take b,Func<string,AudioData> load,bool withBeat=true,bool match=true,Func<Take,Voice>? render=null)
    {
        if(a.Id==b.Id||a.Deleted||b.Deleted||!p.Takes.Contains(a)||!p.Takes.Contains(b))throw new InvalidOperationException("Choose two different takes from this instrumental, outside Trash.");
        var ra=PlaybackMix.Range(p,a);var rb=PlaybackMix.Range(p,b);
        double start=Math.Min(ra.Start,rb.Start),end=Math.Max(ra.End,rb.End);
        var va=render?.Invoke(a)??VocalEffects.Render(a,load(a.File),p.Bpm);
        var vb=render?.Invoke(b)??VocalEffects.Render(b,load(b.File),p.Bpm);
        double la=VocalEffects.Level(va,Math.Max(0,a.Start+a.TrimStart),Math.Min(p.Duration,a.Start+a.TrimEnd));
        double lb=VocalEffects.Level(vb,Math.Max(0,b.Start+b.TrimStart),Math.Min(p.Duration,b.Start+b.TrimEnd));
        double target=Math.Min(la,lb),ga=1,gb=1;
        if(match&&target>1e-6){ga=Math.Min(1,target/la);gb=Math.Min(1,target/lb);}
        var beat=load(p.BeatFile);
        return new(new(beat,withBeat?p.BeatGain:0,[va with{Gain=va.Gain*ga}],p.VocalGain),
            new(beat,withBeat?p.BeatGain:0,[vb with{Gain=vb.Gain*gb}],p.VocalGain),start,end,ga,gb);
    }
}
