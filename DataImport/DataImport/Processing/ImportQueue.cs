using System.Threading.Channels;

namespace DataImport.Processing;

/// <summary>In-process job queue. Jobs are also persisted as Pending rows, so a restart re-queues them.</summary>
public sealed class ImportQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>();

    public void Enqueue(Guid jobId) => _channel.Writer.TryWrite(jobId);

    public ChannelReader<Guid> Reader => _channel.Reader;
}