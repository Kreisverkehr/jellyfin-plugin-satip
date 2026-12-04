using System.Collections.Concurrent;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Media;

public interface IProbeStreamRegistry
{
    Guid Register(Stream stream);
    bool TryTake(Guid id, out Stream? stream);
    void Remove(Guid id);
}

public sealed class ProbeStreamRegistry : IProbeStreamRegistry
{
    private readonly ConcurrentDictionary<Guid, Stream> _streams = new();

    public Guid Register(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var id = Guid.NewGuid();
        if (!_streams.TryAdd(id, stream))
        {
            throw new InvalidOperationException("Could not register the probe stream.");
        }

        return id;
    }

    public bool TryTake(Guid id, out Stream? stream)
        => _streams.TryRemove(id, out stream);

    public void Remove(Guid id)
    {
        if (_streams.TryRemove(id, out var stream))
        {
            stream.Dispose();
        }
    }
}
