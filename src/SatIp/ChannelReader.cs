using System.Collections.Concurrent;
using Kreisverkehr.Jellyfin.Plugin.SatIp.M3U;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public abstract class ChannelReader
{
    private static readonly ConcurrentDictionary<string, ChannelReader> _channelReaders = new(StringComparer.OrdinalIgnoreCase);

    public static ChannelReader CreateChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost)
        => _channelReaders.GetOrAdd(tunerHost.DeviceId, _ => CreateChannelReaderInstance(tunerHost, satIpHost));

    private static ChannelReader CreateChannelReaderInstance(TunerHostInfo tunerHost, SatIpHost satIpHost)
        => tunerHost.DeviceId.Split('/').Skip(1).First() switch
        {
            var type when type.Equals("M3U", StringComparison.OrdinalIgnoreCase)
                => new M3UChannelReader(tunerHost, satIpHost),
            _ => new EmptyChannelReader()
        };

    public abstract Task<IEnumerable<ChannelInfo>> GetChannels();

    public abstract Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel);

    private class EmptyChannelReader : ChannelReader
    {
        public override Task<IEnumerable<ChannelInfo>> GetChannels()
            => Task.FromResult(Enumerable.Empty<ChannelInfo>());

        public override Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel)
            => Task.FromResult(Enumerable.Empty<MediaSourceInfo>());
    }
}
