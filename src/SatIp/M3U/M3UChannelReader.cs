using Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Picons;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Rtsp;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.DependencyInjection;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.M3U;

public class M3UChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost, IServiceProvider serviceProvider) : IChannelReader
{
    private readonly Dictionary<string, M3uEntry> _entriesByChannelId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Uri, (AsyncServiceScope scope, IMetadataProvider provider)> _providers = [];

    public async Task<IEnumerable<ChannelInfo>> GetChannels()
    {
        var configuration = Plugin.GetConfiguration();
        var channels = new Dictionary<string, ChannelInfo>(StringComparer.OrdinalIgnoreCase);
        _entriesByChannelId.Clear();

        foreach (var playlistLocation in configuration.AdditionalPlaylistUris)
        {
            foreach (var entry in await ReadPlaylist(playlistLocation, satIpHost.Host, configuration.ReplacePlaylistHostWithTunerHost))
            {
                var channel = await CreateChannelInfo(entry);
                channels[channel.Id] = channel;
                _entriesByChannelId[channel.Id] = entry;
            }
        }

        if (!string.IsNullOrWhiteSpace(satIpHost.Device.SatIpM3U) && !configuration.IgnoreServerPlaylist)
        {
            foreach (var entry in await ReadPlaylist(satIpHost.Device.SatIpM3U))
            {
                var channel = await CreateChannelInfo(entry);
                channels[channel.Id] = channel;
                _entriesByChannelId[channel.Id] = entry;
            }
        }

        return channels.Values;
    }

    public async Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel)
    {
        if (!_entriesByChannelId.TryGetValue(channel.Id, out var entry))
        {
            await GetChannels();
        }

        return _entriesByChannelId.TryGetValue(channel.Id, out entry)
            ? [await CreateMediaSourceInfo(entry)]
            : [];
    }

    private async Task<IEnumerable<M3uEntry>> ReadPlaylist(string playlistLocation, string? replacementHost = null, bool replaceHost = false)
    {
        using var parser = await M3uParser.CreateAsync(new Uri(playlistLocation));
        var playlist = parser.Parse();

        foreach (var entry in playlist.Entries)
        {
            if (replaceHost && !string.IsNullOrWhiteSpace(replacementHost))
            {
                entry.MediaUri = new UriBuilder(entry.MediaUri.ToString())
                {
                    Host = replacementHost
                }.Uri;
            }
        }

        return playlist.Entries;
    }

    private async Task<ChannelInfo> CreateChannelInfo(M3uEntry entry, CancellationToken cancellationToken = default) => new()
    {
        Id = $"{tunerHost.DeviceId}/{FormatChannelKey(await GetProvider(entry.MediaUri).GetChannelKey(entry.MediaUri, cancellationToken))}",
        Name = entry.Title,
        Number = entry.TvgChno >= 0 ? entry.TvgChno.ToString() : string.Empty,
        ImageUrl = serviceProvider.GetRequiredService<ISrpIndex>().GetPiconUri(await GetProvider(entry.MediaUri).GetChannelKey(entry.MediaUri, cancellationToken), entry.MediaUri)?.ToString(),
        HasImage = serviceProvider.GetRequiredService<ISrpIndex>().GetPiconUri(await GetProvider(entry.MediaUri).GetChannelKey(entry.MediaUri, cancellationToken), entry.MediaUri) != null,
        TunerHostId = tunerHost.DeviceId,
        ChannelGroup = await GetProvider(entry.MediaUri).GetChannelServiceProvider(entry.MediaUri, cancellationToken),
        ChannelType = await GetProvider(entry.MediaUri).GetChannelType(entry.MediaUri, cancellationToken),
        IsHD = await GetProvider(entry.MediaUri).GetChannelIsHD(entry.MediaUri, cancellationToken),
    };

    private async Task<MediaSourceInfo> CreateMediaSourceInfo(M3uEntry entry, CancellationToken cancellationToken = default) => new()
    {
        Id = $"{tunerHost.DeviceId}/{await GetProvider(entry.MediaUri).GetChannelKey(entry.MediaUri, cancellationToken)}".ToMd5Guid().ToString(),
        Path = entry.MediaUri.ToString(),
        Protocol = entry.MediaUri.MediaProtocol,
        Container = "ts",
        IgnoreDts = false,
        RequiresOpening = true,
        RequiresClosing = true,
        IsInfiniteStream = true,
        AnalyzeDurationMs = 3000,
        SupportsProbing = false,
        SupportsDirectStream = true,
        SupportsDirectPlay = true,
        SupportsTranscoding = true,
    };

    private string FormatChannelKey(ChannelKey key)
        => $"{key.ServiceId:X4}:{key.TransportStreamId:X4}:{key.OriginalNetworkId:X4}";

    private IMetadataProvider GetProvider(Uri streamUri)
    {
        var multiplexUri = streamUri?.GetMultiplexUri() ?? throw new ArgumentException("Invalid stream uri", nameof(streamUri));

        lock (_providers)
        {
            if (!_providers.ContainsKey(multiplexUri))
            {
                var scope = serviceProvider.CreateAsyncScope();
                _providers.Add(multiplexUri, (scope, scope.ServiceProvider.GetRequiredService<IMetadataProvider>()));
            }
        }

        return _providers[multiplexUri].provider;
    }
}