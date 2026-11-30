using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.M3U;

public class M3UChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost) : ChannelReader
{
    private readonly Dictionary<string, M3uEntry> _entriesByChannelId = new(StringComparer.OrdinalIgnoreCase);

    public override async Task<IEnumerable<ChannelInfo>> GetChannels()
    {
        var configuration = Plugin.GetConfiguration();
        var channels = new Dictionary<string, ChannelInfo>(StringComparer.OrdinalIgnoreCase);
        _entriesByChannelId.Clear();

        foreach (var playlistLocation in configuration.AdditionalPlaylistUris)
        {
            foreach (var entry in await ReadPlaylist(playlistLocation, satIpHost.Host, configuration.ReplacePlaylistHostWithTunerHost))
            {
                var channel = CreateChannelInfo(entry);
                channels[channel.Id] = channel;
                _entriesByChannelId[channel.Id] = entry;
            }
        }

        if (!string.IsNullOrWhiteSpace(satIpHost.Device.SatIpM3U) && !configuration.IgnoreServerPlaylist)
        {
            foreach (var entry in await ReadPlaylist(satIpHost.Device.SatIpM3U))
            {
                var channel = CreateChannelInfo(entry);
                channels[channel.Id] = channel;
                _entriesByChannelId[channel.Id] = entry;
            }
        }

        return channels.Values;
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

    private ChannelInfo CreateChannelInfo(M3uEntry entry) => new()
    {
        Id = $"{tunerHost.DeviceId}/{entry.MediaUri.Query}",
        Name = entry.Title,
        Number = entry.TvgChno >= 0 ? entry.TvgChno.ToString() : string.Empty,
        ImageUrl = entry.TvgLogo,
        HasImage = !string.IsNullOrWhiteSpace(entry.TvgLogo),
        TunerHostId = tunerHost.DeviceId
    };

    private MediaSourceInfo CreateMediaSourceInfo(M3uEntry entry) => new()
    {
        Id = $"{tunerHost.DeviceId}/{entry.MediaUri.Query}".ToMd5Guid().ToString(),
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

    public override async Task<IEnumerable<MediaSourceInfo>> GetMediaSource(ChannelInfo channel)
    {
        if (!_entriesByChannelId.TryGetValue(channel.Id, out var entry))
        {
            await GetChannels();
        }

        return _entriesByChannelId.TryGetValue(channel.Id, out entry)
            ? [CreateMediaSourceInfo(entry)]
            : [];
    }
}