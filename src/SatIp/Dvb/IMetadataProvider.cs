using Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;
using MediaBrowser.Model.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;

public interface IMetadataProvider
{
    IAsyncEnumerable<ProgramInfo> GetProgramInfoAsync(string channelId, Uri streamUri, DateTime startDateUtc, DateTime endDateUtc, CancellationToken cancellationToken);
    Task<ChannelKey> GetChannelKey(Uri streamUri, CancellationToken cancellationToken = default);
    Task<string> GetChannelServiceProvider(Uri streamUri, CancellationToken cancellationToken = default);
    Task<ChannelType> GetChannelType(Uri streamUri, CancellationToken cancellationToken = default);
    Task<bool> GetChannelIsHD(Uri streamUri, CancellationToken cancellationToken = default);
}

public record ChannelKey(ushort ServiceId, ushort TransportStreamId, ushort OriginalNetworkId);