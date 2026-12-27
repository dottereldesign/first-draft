using System.Net.Sockets;

namespace MusicLab;

// Deadlines cover whole protocol phases, so sending one byte periodically does
// not keep a request alive forever. Socket timeout properties do not cover async IO.
internal sealed class DeadlineStream : Stream
{
    readonly NetworkStream inner;
    readonly CancellationTokenSource reads,writes;
    readonly TimeSpan readTimeout,writeTimeout;
    bool writing;
    public DeadlineStream(NetworkStream inner,CancellationToken stop,TimeSpan readTimeout,TimeSpan writeTimeout)
    {
        this.inner=inner;this.readTimeout=readTimeout;this.writeTimeout=writeTimeout;
        reads=CancellationTokenSource.CreateLinkedTokenSource(stop);writes=CancellationTokenSource.CreateLinkedTokenSource(stop);BeginBody();
    }
    public void BeginBody(){reads.Token.ThrowIfCancellationRequested();reads.CancelAfter(readTimeout);}
    public void FinishReading(){reads.Token.ThrowIfCancellationRequested();reads.CancelAfter(Timeout.InfiniteTimeSpan);}
    public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)=>inner.ReadAsync(buffer,reads.Token);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default)
    {
        if(!writing){writing=true;writes.CancelAfter(writeTimeout);}return inner.WriteAsync(buffer,writes.Token);
    }
    public override Task WriteAsync(byte[] buffer,int offset,int count,CancellationToken cancellationToken)=>WriteAsync(buffer.AsMemory(offset,count),cancellationToken).AsTask();
    public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken cancellationToken)=>ReadAsync(buffer.AsMemory(offset,count),cancellationToken).AsTask();
    protected override void Dispose(bool disposing){if(disposing){reads.Dispose();writes.Dispose();inner.Dispose();}base.Dispose(disposing);}
    public override bool CanRead=>true;public override bool CanWrite=>true;public override bool CanSeek=>false;
    public override long Length=>throw new NotSupportedException();public override long Position{get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override void Flush()=>inner.Flush();public override int Read(byte[] b,int o,int c)=>throw new NotSupportedException();
    public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();public override long Seek(long o,SeekOrigin s)=>throw new NotSupportedException();public override void SetLength(long n)=>throw new NotSupportedException();
}
