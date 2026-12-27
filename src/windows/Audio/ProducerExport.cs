using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace MusicLab;

public static class ProducerExport
{
    public const int SampleRate=48000;
    public static string SafeName(string name)
    {
        string safe=new(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)||char.IsControl(c)?'_':c).ToArray());
        safe=safe.Trim().TrimEnd('.');return safe.Length==0?"Take":safe[..Math.Min(60,safe.Length)];
    }
    public static void WriteAligned(Stream output,AudioData source,Take take,double duration)
    {
        long frames=(long)Math.Ceiling(duration*SampleRate),bytes=frames*source.Channels*4;
        if(frames<=0||bytes>uint.MaxValue-36)throw new InvalidOperationException("This song is too long for a standard WAV export.");
        using var header=new BinaryWriter(output,Encoding.UTF8,true);
        header.Write(Encoding.ASCII.GetBytes("RIFF"));header.Write((uint)(bytes+36));header.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        header.Write(16);header.Write((ushort)3);header.Write((ushort)source.Channels);header.Write(SampleRate);
        header.Write(SampleRate*source.Channels*4);header.Write((ushort)(source.Channels*4));header.Write((ushort)32);
        header.Write(Encoding.ASCII.GetBytes("data"));header.Write((uint)bytes);header.Flush();
        const int blockFrames=8192;var block=new byte[blockFrames*source.Channels*4];
        long first=Math.Max(0,(long)Math.Ceiling((take.Start+take.TrimStart)*SampleRate));
        long last=Math.Min(frames,(long)Math.Ceiling((take.Start+take.TrimEnd)*SampleRate));
        for(long frame=0;frame<frames;frame+=blockFrames)
        {
            int count=(int)Math.Min(blockFrames,frames-frame);Array.Clear(block);
            for(long at=Math.Max(frame,first);at<Math.Min(frame+count,last);at++)for(int ch=0;ch<source.Channels;ch++)
                BinaryPrimitives.WriteSingleLittleEndian(block.AsSpan((int)((at-frame)*source.Channels+ch)*4,4),source.At(at/(double)SampleRate-take.Start,ch));
            output.Write(block,0,count*source.Channels*4);
        }
    }
    public static void Write(Project project,Func<string,AudioData> load,string path,Action<string>? demo=null)
    {
        var takes=project.Takes.Where(t=>t.Included&&!t.Deleted).ToList();
        if(takes.Count==0)throw new InvalidOperationException("Tick at least one recording before exporting vocals.");
        // Reject silent, completely out-of-song trims instead of handing the producer an empty take.
        foreach(var take in takes)if(Math.Min(project.Duration,take.Start+take.TrimEnd)<=Math.Max(0,take.Start+take.TrimStart))
            throw new InvalidOperationException(take.Name+" has no audio inside the song. Restore its trim or untick it.");
        string partial=path+"."+Guid.NewGuid().ToString("N")+".partial",reference=partial+".mp3";
        try
        {
            using(var zip=ZipFile.Open(partial,ZipArchiveMode.Create))
            {
                var manifest=new List<object>();int index=0;
                foreach(var take in takes)
                {
                    string file=$"{++index:D2} - {SafeName(take.Name)}.wav";
                    using(var stream=zip.CreateEntry(file,CompressionLevel.Fastest).Open())WriteAligned(stream,load(take.File),take,project.Duration);
                    manifest.Add(new{file,take.Name,sourceStart=take.Start,take.TrimStart,take.TrimEnd,gainInDemo=take.Gain,effectsInDemo=take.Effects});
                }
                void Text(string name,string value){using var writer=new StreamWriter(zip.CreateEntry(name).Open());writer.Write(value);}
                Text("timing.json",Json.Encode(new{song=project.Name,project.Duration,project.Bpm,project.GridOffset,analysis=project.Analysis,sampleRate=SampleRate,format="32-bit float WAV",startAllFilesAt=0,project.Markers,takes=manifest}));
                Text("READ ME.txt","Import every WAV at 0:00. All files have the same song length.\r\n48 kHz, 32-bit float. Trims are applied; effects, faders and normalisation are not.\r\nOriginal recordings remain unchanged. timing.json lists the sections and take timing.\r\n"+(demo!=null?"Reference.mp3 includes the beat and chosen processed takes, with safe overall level if needed.\r\n":"The instrumental is not included. Export a demo MP3 separately for reference.\r\n"));
                if(demo!=null){demo(reference);zip.CreateEntryFromFile(reference,"Reference.mp3",CompressionLevel.Fastest);}
            }
            File.Move(partial,path,true);
        }
        finally {if(File.Exists(partial))File.Delete(partial);if(File.Exists(reference))File.Delete(reference);}
    }
}
