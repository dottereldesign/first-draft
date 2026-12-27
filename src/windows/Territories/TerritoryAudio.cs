using NAudio.Wave;

namespace MusicLab;

public static class TerritoryAudio
{
    public sealed record Beat(string Id,string Name,double Bpm,int Key,string Scale,string File);
    public static readonly Beat[] Beats = [new("southside","Southside pocket",96,0,"minor","territories/beats/southside.wav"),new("coastline","Coastline bounce",112,7,"minor","territories/beats/coastline.wav"),new("afterdark","After dark",84,2,"minor","territories/beats/afterdark.wav")];
    public const double MaximumSeconds=30;
    public static Beat Get(string id)=>Beats.FirstOrDefault(b=>b.Id==id)??throw new InvalidDataException("Choose a showcase instrumental.");
    public static void Prepare(LibraryStore store)
    {
        Directory.CreateDirectory(store.PathFor("territories/beats"));Directory.CreateDirectory(store.PathFor("territories/recordings"));Directory.CreateDirectory(store.PathFor("territories/uploads"));Directory.CreateDirectory(store.PathFor("territories/avatars"));
        foreach(var beat in Beats)if(!File.Exists(store.PathFor(beat.File)))Write(store.PathFor(beat.File),Generate(beat));
    }
    // Original procedural instrumentals. No sampled songs or third-party recordings.
    public static AudioData Generate(Beat beat)
    {
        const int rate=24000;int count=(int)(MaximumSeconds*rate);var audio=new float[count];double step=60/beat.Bpm,noiseState=0;uint noise=0x91E10DA5;
        int[] rootSteps=[0,0,8,10];double root=65.406*Math.Pow(2,beat.Key/12d);
        for(int i=0;i<count;i++)
        {
            double t=i/(double)rate,quarter=t/step,phase=quarter-Math.Floor(quarter),hit=phase*step;
            noise^=noise<<13;noise^=noise>>17;noise^=noise<<5;double white=(noise/(double)uint.MaxValue*2-1);noiseState=.82*noiseState+.18*white;
            double kick=.34*Math.Sin(2*Math.PI*(48*hit+8*(1-Math.Exp(-30*hit))))*Math.Exp(-hit*18);
            double snare=((int)quarter%4 is 1 or 3)?.14*(white+Math.Sin(2*Math.PI*185*hit)*.35)*Math.Exp(-hit*24):0;
            double hatTime=(quarter*2-Math.Floor(quarter*2))*step/2,hat=.035*(white-noiseState)*Math.Exp(-hatTime*75);
            int chord=rootSteps[(int)(quarter/8)%rootSteps.Length];double frequency=root*Math.Pow(2,chord/12d),bass=.12*(Math.Sin(2*Math.PI*frequency*t)+.23*Math.Sin(4*Math.PI*frequency*t))*Math.Exp(-hit*4);
            double pluckPhase=(quarter/2-Math.Floor(quarter/2))*step*2,pluck=0;
            foreach(int note in new[]{0,3,7})pluck+=.025*Math.Sin(2*Math.PI*frequency*4*Math.Pow(2,note/12d)*t)*Math.Exp(-pluckPhase*(beat.Id=="afterdark"?2:5));
            double fade=Math.Min(1,Math.Min(t/.01,(MaximumSeconds-t)/.08));audio[i]=(float)((kick+snare+hat+bass+pluck)*fade);
        }
        return new(audio,rate,1);
    }
    public static void Write(string path,AudioData audio)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);string temporary=path+".tmp";
        using(var writer=new WaveFileWriter(temporary,new WaveFormat(audio.Rate,16,audio.Channels)))
        {
            byte[] block=new byte[8192];int used=0;
            foreach(float sample in audio.Samples){short value=(short)Math.Round(Math.Clamp(sample,-.98f,.98f)*32767);block[used++]=(byte)value;block[used++]=(byte)(value>>8);if(used==block.Length){writer.Write(block,0,used);used=0;}}
            if(used>0)writer.Write(block,0,used);
        }
        File.Move(temporary,path,true);
    }
    public static double Render(LibraryStore store,TerritoryUpload upload,string original,string destination,string? backingFile=null,CancellationToken cancellationToken=default)
    {
        var raw=AudioData.Load(original);
        if(raw.Duration is <3 or >32||raw.Rate is <16000 or >96000)throw new InvalidDataException("Showcase recordings must be 3–30 seconds of mono or stereo microphone audio.");
        double end=Math.Min(upload.TrimEnd,Math.Min(raw.Duration,MaximumSeconds-upload.Offset));if(end-upload.TrimStart<3)throw new InvalidDataException("Keep at least three seconds of your actual recording.");
        var take=new Take{Start=upload.Offset-upload.TrimStart,TrimStart=upload.TrimStart,TrimEnd=end,Duration=raw.Duration,Effects=upload.Voice};
        var beat=Get(upload.BeatId);var backing=AudioData.Load(backingFile??store.PathFor(beat.File));cancellationToken.ThrowIfCancellationRequested();var voice=VocalEffects.Render(take,raw,beat.Bpm,cancellationToken);cancellationToken.ThrowIfCancellationRequested();
        double duration=Math.Min(MaximumSeconds,upload.Offset+end-upload.TrimStart+VocalEffects.Tail(upload.Voice,beat.Bpm));const int rate=24000;var output=new float[(int)Math.Ceiling(duration*rate)];
        double energy=0;int active=0;foreach(float s in voice.Audio.Samples)if(Math.Abs(s)>.001){energy+=s*s;active++;}
        double gain=Math.Clamp(.13/Math.Max(.001,Math.Sqrt(energy/Math.Max(1,active))),.25,8);
        for(int i=0;i<output.Length;i++)
        {
            if(i%24000==0)cancellationToken.ThrowIfCancellationRequested();
            double t=i/(double)rate,sourceTime=t-voice.Start,v=0;
            if(sourceTime>=voice.TrimStart&&sourceTime<voice.TrimEnd)for(int ch=0;ch<voice.Audio.Channels;ch++)v+=voice.Audio.At(sourceTime,ch)/voice.Audio.Channels;
            output[i]=(float)(backing.At(t,0)*upload.BeatGain+v*gain*upload.VocalGain);
        }
        float peak=output.Max(Math.Abs);float normalise=peak>.95f?.95f/peak:1;for(int i=0;i<output.Length;i++)output[i]*=normalise*(float)Math.Min(1,(output.Length-i)/(rate*.02));
        Write(destination,new(output,rate,1));return duration;
    }
}
