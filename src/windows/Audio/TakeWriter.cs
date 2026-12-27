using System.Buffers;
using System.Threading.Channels;
using NAudio.Wave;

namespace MusicLab;

// Only the capture thread enqueues audio. The reader owns the WAV and is the
// only code touching disk during a take. There is no disk I/O under the
// shared playback/capture lock. Backpressure is explicit, never a silent drop.
internal sealed class TakeWriter
{
    readonly Channel<(byte[] Data, int Length)> packets = Channel.CreateBounded<(byte[],int)>(
        new BoundedChannelOptions(512) { SingleReader=true, SingleWriter=false, AllowSynchronousContinuations=false });
    readonly Task draining;
    int queued, highWater;
    volatile bool failed;
    public bool Failed => failed;
    public int Queued => Volatile.Read(ref queued);
    public int HighWater => Volatile.Read(ref highWater);

    public TakeWriter(string path, int rate)
    {
        var stream=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read,16384,FileOptions.SequentialScan);
        try
        {
            var writer=new WaveFileWriter(stream,WaveFormat.CreateIeeeFloatWaveFormat(rate,1));
            writer.Flush(); // Keep a repairable header even before the first checkpoint.
            draining=Drain(stream,writer,rate);
        }
        catch { stream.Dispose(); File.Delete(path); throw; }
    }

    public bool Append(float[] samples,int offset,int frames,int silence=0)
    {
        if(failed)return false;
        int length=checked((frames+silence)*sizeof(float));
        var data=ArrayPool<byte>.Shared.Rent(length);
        if(silence>0)Array.Clear(data,0,silence*sizeof(float));
        Buffer.BlockCopy(samples,offset*sizeof(float),data,silence*sizeof(float),frames*sizeof(float));
        int depth=Interlocked.Increment(ref queued);
        if(depth>highWater)Volatile.Write(ref highWater,depth);
        if(packets.Writer.TryWrite((data,length)))return true;
        Interlocked.Decrement(ref queued);
        ArrayPool<byte>.Shared.Return(data,clearArray:true);
        failed=true;
        return false;
    }

    async Task Drain(FileStream stream,WaveFileWriter writer,int rate)
    {
        try
        {
            using(writer)
            {
                int bytesSinceCheckpoint=0;
                await foreach(var block in packets.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    try
                    {
                        writer.Write(block.Data,0,block.Length);
                        bytesSinceCheckpoint+=block.Length;
                        if(bytesSinceCheckpoint>=rate) // 250 ms of mono float audio
                        {
                            writer.Flush();stream.Flush(true);bytesSinceCheckpoint=0;
                        }
                    }
                    finally { Release(block.Data); }
                }
                writer.Flush();stream.Flush(true);
            }
        }
        catch(Exception error)
        {
            failed=true;packets.Writer.TryComplete(error);
            while(packets.Reader.TryRead(out var block))Release(block.Data);
            throw;
        }
    }

    void Release(byte[] data)
    {
        ArrayPool<byte>.Shared.Return(data,clearArray:true);
        Interlocked.Decrement(ref queued);
    }

    public Task CompleteAsync()
    {
        packets.Writer.TryComplete();
        return draining;
    }
}
