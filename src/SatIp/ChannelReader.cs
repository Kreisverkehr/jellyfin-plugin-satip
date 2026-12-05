using System.Collections.Concurrent;
using Kreisverkehr.Jellyfin.Plugin.SatIp.M3U;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public interface IChannelReader
{
    Task<IEnumerable<ChannelInfo>> GetChannels();

    Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel);
}

public interface IChannelReaderFactory
{
    IChannelReader CreateChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost);
}

public class ChannelReaderFactory : IChannelReaderFactory
{
    private readonly ConcurrentDictionary<string, IChannelReader> _channelReaders = new(StringComparer.OrdinalIgnoreCase);
    private readonly IServiceProvider _serviceProvider;

    public ChannelReaderFactory(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public IChannelReader CreateChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost)
        => _channelReaders.GetOrAdd(tunerHost.DeviceId, _ => CreateChannelReaderInstance(tunerHost, satIpHost));

    private IChannelReader CreateChannelReaderInstance(TunerHostInfo tunerHost, SatIpHost satIpHost)
        => tunerHost.DeviceId.Split('/').Skip(1).First() switch
        {
            var type when type.Equals("M3U", StringComparison.OrdinalIgnoreCase)
                => new M3UChannelReader(tunerHost, satIpHost, _serviceProvider),
            _ => new EmptyChannelReader()
        };

    private class EmptyChannelReader : IChannelReader
    {
        public Task<IEnumerable<ChannelInfo>> GetChannels()
            => Task.FromResult(Enumerable.Empty<ChannelInfo>());

        public Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel)
            => Task.FromResult(Enumerable.Empty<MediaSourceInfo>());
    }
}
