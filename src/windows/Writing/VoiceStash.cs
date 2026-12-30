using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MusicLab;

public sealed record StashVoice(string Id,string AudioId,string TargetId,string Label,double Start,double Duration,double Bpm);

public sealed partial class LibraryStore
{
    internal static string VoicePath(string id)
    {
        CheckStashId(id);
        return $"stash/voices/{id}.wav";
    }
    internal StashVoice FindVoice(string id)=>
        Data.Stash.Entries.SelectMany(e=>e.Voices).FirstOrDefault(v=>v.Id==id)
            ??throw new InvalidDataException("That voice is no longer in Stash.");

    internal Take VoiceSource(string target,string audio)
    {
        var project=Data.Projects.Find(p=>p.Id==target);
        return project?.Takes.Find(t=>!t.Deleted&&(t.Id==audio||t.RemoteUploadId==audio&&audio.Length>0))
            ??throw new InvalidDataException("Choose a saved take for these words.");
    }

    // A stash entry keeps a short, independent copy so removing a take,
    // changing effects, or moving the song cannot erase the original delivery.
    internal StashVoice SaveVoice(StashAction op,bool phone)
    {
        var request=op.Voice!;
        if(!double.IsFinite(request.Start+request.Duration)||request.Start<0||request.Duration is <.05 or >20.001||
            request.AudioId is not {Length:<=128}||request.Label is not {Length:<=200}||
            request.TargetId!=op.TargetId||op.TargetId.Length>128)
            throw new InvalidDataException("Choose up to 20 seconds of a take.");
        string path=PathFor(VoicePath(op.Id));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+".pending";
        string label=request.Label;
        double bpm=op.Bpm;
        try
        {
            if(phone)
            {
                if(op.VoiceAudio.Length is <60 or >2_561_000)throw new InvalidDataException("Missing phone voice clip.");
                byte[] data=Convert.FromBase64String(op.VoiceAudio);
                // Pocket sends exactly one mono 48 kHz PCM16 clip. Never store
                // arbitrary attachments or resolve client-supplied file paths.
                int length=data.Length-44;
                if(length is <4800 or >1920000||length%2!=0||Math.Abs(length/96000d-request.Duration)>.001||
                    !data.AsSpan(0,4).SequenceEqual("RIFF"u8)||!data.AsSpan(8,8).SequenceEqual("WAVEfmt "u8)||
                    BitConverter.ToInt32(data,16)!=16||BitConverter.ToInt32(data,20)!=65537||
                    BitConverter.ToInt32(data,24)!=48000||BitConverter.ToInt32(data,28)!=96000||
                    BitConverter.ToInt32(data,32)!=1048578||!data.AsSpan(36,4).SequenceEqual("data"u8)||
                    BitConverter.ToInt32(data,40)!=length||BitConverter.ToInt32(data,4)!=length+36)
                    throw new InvalidDataException("Invalid Pocket voice clip.");
                File.WriteAllBytes(temp,data);
            }
            else
            {
                var take=VoiceSource(op.TargetId,request.AudioId);
                label=take.Name;
                if(take.RecordedBpm>0)bpm=take.RecordedBpm;
                using var source=new AudioFileReader(PathFor(take.File));
                double end=Math.Min(take.TrimEnd,source.TotalTime.TotalSeconds);
                if(request.Start<take.TrimStart-.001||request.Start+request.Duration>end+.002)
                    throw new InvalidDataException("The trim changed. Choose your phrase again.");
                source.CurrentTime=TimeSpan.FromSeconds(request.Start);
                ISampleProvider samples=source;
                if(samples.WaveFormat.Channels==2)samples=samples.ToMono();
                if(samples.WaveFormat.SampleRate!=48000)samples=new WdlResamplingSampleProvider(samples,48000);
                WaveFileWriter.CreateWaveFile16(temp,samples.Take(TimeSpan.FromSeconds(Math.Min(20,request.Duration))));
            }
            double duration;
            using(var check=new WaveFileReader(temp))duration=check.TotalTime.TotalSeconds;
            if(duration<.049||duration>20.001)throw new InvalidDataException("Select a longer phrase.");
            File.Move(temp,path,true);
            return new(op.Id,request.AudioId,op.TargetId,label,request.Start,duration,bpm is >0 and <=300?Math.Round(bpm,1):0);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
