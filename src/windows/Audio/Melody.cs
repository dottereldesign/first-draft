using System.Text;

namespace MusicLab;

public sealed class MelodyNote
{
    public double Start { get; set; }
    public double End { get; set; }
    public int Pitch { get; set; }
    public int Velocity { get; set; } = 90;
    public List<double> Bends { get; set; } = [];
}
public sealed class MelodyDocument
{
    public string Revision { get; set; } = "";
    public string Instrument { get; set; } = "pluck";
    public List<MelodyNote> Notes { get; set; } = [];
}
public static class Melody
{
    public static void Validate(MelodyDocument doc,double duration)
    {
        if(doc==null||doc.Instrument is not ("pluck" or "bass" or "lead")||doc.Notes==null||doc.Notes.Count>5000)throw new InvalidDataException("Invalid melody.");
        double end=0;
        foreach(var n in doc.Notes.OrderBy(n=>n.Start))
        {
            if(!double.IsFinite(n.Start)||!double.IsFinite(n.End)||n.Start<0||n.End<=n.Start||n.End>duration+.01||n.Pitch is <0 or >127||n.Velocity is <1 or >127||n.Bends==null||n.Bends.Count>100000||n.Bends.Any(b=>!double.IsFinite(b)||Math.Abs(b)>2)||n.Start<end-1e-6)throw new InvalidDataException("Notes must be finite, inside the phrase and not overlap.");
            end=n.End;
        }
    }
    public static AudioData Render(MelodyDocument doc,double duration)
    {
        Validate(doc,duration);if(duration is <=0 or >600)throw new InvalidDataException("Choose a phrase shorter than ten minutes.");
        const int rate=48000;var samples=new float[(int)Math.Ceiling(duration*rate)];
        foreach(var n in doc.Notes)
        {
            double phase=0,length=n.End-n.Start;
            int first=(int)Math.Round(n.Start*rate),last=Math.Min(samples.Length,(int)Math.Round(n.End*rate));
            for(int i=first;i<last;i++)
            {
                double local=(i-first)/(double)rate,bend=0;
                if(n.Bends.Count>0){double at=local/length*Math.Max(0,n.Bends.Count-1);int k=Math.Min((int)at,n.Bends.Count-1);bend=n.Bends[k]+(n.Bends[Math.Min(k+1,n.Bends.Count-1)]-n.Bends[k])*(at-k);}
                double hz=440*Math.Pow(2,(n.Pitch+bend-69)/12);phase+=2*Math.PI*hz/rate;
                double value=Math.Sin(phase),harmonic=doc.Instrument=="bass"?2:3;
                if(hz*harmonic<rate*.45)value+=.2*Math.Sin(phase*harmonic);
                double envelope=Math.Min(1,local/.005)*Math.Min(1,(length-local)/.015)*(doc.Instrument=="pluck"?Math.Exp(-4*local):1);
                samples[i]=(float)(value*envelope*n.Velocity/127*.25);
            }
        }
        return new(samples,rate,1);
    }
    public static void Export(Stream destination,MelodyDocument doc,double duration,double bpm,double songOffset=0)
    {
        Validate(doc,duration);if(!double.IsFinite(bpm)||bpm is <20 or >400||!double.IsFinite(songOffset))throw new InvalidDataException("Enter a tempo between 20 and 400 BPM for MIDI export.");
        const int ppq=960;long Tick(double seconds)=>(long)Math.Round(Math.Max(0,seconds)*bpm/60*ppq);
        var events=new List<(long Tick,int Order,byte[] Data)>();int tempo=(int)Math.Round(60_000_000/bpm);
        events.Add((0,-10,[0xff,0x51,3,(byte)(tempo>>16),(byte)(tempo>>8),(byte)tempo]));
        foreach(var cc in new[]{(101,0),(100,0),(6,2),(38,0),(101,127),(100,127)})events.Add((0,-9,[0xb0,(byte)cc.Item1,(byte)cc.Item2]));
        foreach(var n in doc.Notes)
        {
            if(n.End+songOffset<=0)continue;
            long on=Tick(n.Start+songOffset),off=Math.Max(on+1,Tick(n.End+songOffset));
            events.Add((on,1,[0x90,(byte)n.Pitch,(byte)n.Velocity]));events.Add((off,-2,[0x80,(byte)n.Pitch,0]));events.Add((off,-1,[0xe0,0,64]));
            for(int i=0;i<Math.Max(1,n.Bends.Count);i++)
            {
                double time=n.Start+(n.End-n.Start)*i/Math.Max(1,n.Bends.Count-1);if(time+songOffset<0)continue;
                int value=Math.Clamp(8192+(int)Math.Round((n.Bends.Count==0?0:n.Bends[i])*4096),0,16383);
                long at=Math.Min(off-1,Tick(time+songOffset));events.Add((at,0,[0xe0,(byte)(value&127),(byte)(value>>7)]));
            }
        }
        using var track=new MemoryStream();long previous=0;
        void Variable(long value){if(value>0x0fffffff)throw new InvalidDataException("MIDI interval too long.");var bytes=new List<byte>{(byte)(value&127)};while((value>>=7)>0)bytes.Insert(0,(byte)((value&127)|128));track.Write(bytes.ToArray());}
        foreach(var e in events.OrderBy(e=>e.Tick).ThenBy(e=>e.Order)){Variable(e.Tick-previous);track.Write(e.Data);previous=e.Tick;}
        track.Write([0,0xff,0x2f,0]);
        destination.Write(Encoding.ASCII.GetBytes("MThd"));destination.Write([0,0,0,6,0,0,0,1,3,192]);destination.Write(Encoding.ASCII.GetBytes("MTrk"));
        int size=(int)track.Length;destination.Write([(byte)(size>>24),(byte)(size>>16),(byte)(size>>8),(byte)size]);track.Position=0;track.CopyTo(destination);
    }
}
