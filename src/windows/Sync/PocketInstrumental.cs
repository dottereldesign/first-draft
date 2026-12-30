using System.Buffers.Binary;

namespace MusicLab;

// Pocket supplies decoded PCM in a canonical WAV. The phone never chooses a
// destination path. A retry may only acknowledge the original, identical beat.
internal static class PocketInstrumental
{
    internal const long MaxSize=512_000_044;
    internal static void ValidateRequest(string projectId,string uploadId,long size,string hash)
    {
        if(!Guid.TryParseExact(projectId,"N",out var id)||projectId!=id.ToString("N")||
           uploadId!="beat-"+projectId||size is <46 or >MaxSize||
           hash.Length!=64||!hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("Invalid Pocket instrumental.");
    }

    internal static Project Prepare(string path,string id,string title)
    {
        ValidateWave(path);
        var project=LibraryStore.PrepareImport(path).Project;
        project.Id=id;
        project.Name=project.Metadata.Title=title;
        project.Metadata.Source="First Draft Pocket";
        project.BeatFile=$"projects/{id}/beat.wav";
        return project;
    }

    internal static void ValidateWave(string path)
    {
        using var stream=File.OpenRead(path);
        byte[] header=new byte[44];stream.ReadExactly(header);
        int I32(int at)=>BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(at));
        int I16(int at)=>BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(at));
        int channels=I16(22),rate=I32(24),width=I16(34)/8;
        if(stream.Length>MaxSize||I32(0)!=0x46464952||I32(4)!=stream.Length-8||
           I32(8)!=0x45564157||I32(12)!=0x20746d66||I32(16)!=16||
           (I16(20),I16(34)) is not ((1,16) or (3,32))||channels is <1 or >2||rate is <8000 or >192000||
           I32(28)!=rate*channels*width||I16(32)!=width*channels||I32(36)!=0x61746164||
           I32(40)!=stream.Length-44||I32(40)%I16(32)!=0||I32(40)<I32(28)||I32(40)/width>128_000_000)
            throw new InvalidDataException("Pocket sent an incomplete or unsupported waveform.");
    }
}
