using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Media;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Picons;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public class TunerHost : ITunerHost
{
    internal const string SATIP_TUNER_HOST_TYPE = "satip";
    private readonly ILogger<TunerHost> _logger;
    private readonly ISatIpClient _satIpClient;
    private readonly IConfigurationManager _configurationManager;
    private readonly IServiceProvider _serviceProvider;
    private readonly ISatIpLiveStreamFactory _liveStreamFactory;
    private readonly IStreamProbeHelper _streamProbe;

    public string Name => "SAT>IP Tuner";

    public string Type => SATIP_TUNER_HOST_TYPE;

    public bool IsSupported => true;

    public TunerHost(ILogger<TunerHost> logger, ISatIpClient satIpClient, IConfigurationManager configurationManager, IServiceProvider serviceProvider, ISatIpLiveStreamFactory liveStreamFactory, IStreamProbeHelper streamProbe)
    {
        _logger = logger;
        _satIpClient = satIpClient;
        _configurationManager = configurationManager;
        _liveStreamFactory = liveStreamFactory;
        _serviceProvider = serviceProvider;
        _streamProbe = streamProbe;
    }

    public async Task<List<TunerHostInfo>> DiscoverDevices(int discoveryDurationMs, CancellationToken cancellationToken)
    {
        _logger.LogEnterMethod();
        var tunerHosts = await _satIpClient.DiscoverServers(discoveryDurationMs / 1000, cancellationToken).ToListAsync();
        _logger.LogExitMethod();
        return tunerHosts;
    }

    public async Task<List<ChannelInfo>> GetChannels(bool enableCache, CancellationToken cancellationToken)
    {
        var channels = await _satIpClient.GetChannels(enableCache, cancellationToken);
        RegisterListingsProvider();
        return channels;
    }

    private void RegisterListingsProvider()
    {
        _logger.LogEnterMethod();
        var options = _configurationManager.GetLiveTvOptions();
        if (options is null)
        {
            _logger.LogMissingLiveTvConfigurationStore();
            return;
        }

        var existingProviderInfo = options.ListingProviders?.FirstOrDefault(p => string.Equals(p.Type, "satip", StringComparison.OrdinalIgnoreCase));
        var providerInfo = existingProviderInfo ?? new();
        var configuredDeviceIds = GetConfiguredDeviceIds().ToArray();
        var oldEnabledTuners = providerInfo.EnabledTuners is null ? string.Empty : string.Join(", ", providerInfo.EnabledTuners);
        var updateRequired = providerInfo.EnabledTuners is null || !providerInfo.EnabledTuners.SequenceEqual(configuredDeviceIds);
        _logger.LogListingsProviderConfiguration(
            "before update",
            existingProviderInfo is not null,
            providerInfo.EnableAllTuners,
            oldEnabledTuners);

        if (updateRequired)
        {
            providerInfo.Type = "satip";
            providerInfo.EnableAllTuners = false;
            providerInfo.EnabledTuners = configuredDeviceIds;

            var listingsMgr = _serviceProvider.GetRequiredService<IListingsManager>();
            listingsMgr.SaveListingProvider(providerInfo, validateLogin: false, validateListings: false);
        }

        _logger.LogListingsProviderConfiguration(
            updateRequired ? "after update" : "unchanged",
            existingProviderInfo is not null,
            providerInfo.EnableAllTuners,
            providerInfo.EnabledTuners is null ? string.Empty : string.Join(", ", providerInfo.EnabledTuners));
        _logger.LogExitMethod();
    }

    private HashSet<string> GetConfiguredDeviceIds()
    {
        _logger.LogEnterMethod();
        var liveTvOptions = _configurationManager.GetLiveTvOptions();
        if (liveTvOptions is null)
        {
            _logger.LogMissingLiveTvConfigurationStore();
            return [];
        }

        _logger.LogExitMethod();
        return liveTvOptions?.TunerHosts?
            .Where(t => string.Equals(t.Type, SATIP_TUNER_HOST_TYPE, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.DeviceId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
    }

    public async Task<ILiveStream> GetChannelStream(string channelId, string streamId, IList<ILiveStream> currentLiveStreams, CancellationToken cancellationToken)
    {
        _logger.LogEnterMethod();
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogGetChannelStream(channelId, streamId);
        var channel = await _satIpClient.GetChannelById(channelId, cancellationToken) ?? throw new ArgumentException($"Channel '{channelId}' was not found.", nameof(channelId));
        var mediaSource = (await _satIpClient.GetMediaSources(channelId, cancellationToken)).FirstOrDefault()
            ?? throw new InvalidOperationException($"No media source was found for channel '{channelId}'.");

        var sharedStream = currentLiveStreams.FirstOrDefault(liveStream =>
            liveStream.EnableStreamSharing
            && string.Equals(liveStream.TunerHostId, channel.TunerHostId, StringComparison.OrdinalIgnoreCase)
            && (string.Equals(liveStream.OriginalStreamId, streamId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(liveStream.MediaSource.Id, mediaSource.Id, StringComparison.OrdinalIgnoreCase)));

        if (sharedStream is not null)
        {
            _logger.LogReturningSharedStream(channelId, sharedStream.UniqueId);
            return sharedStream;
        }

        var newStream = _liveStreamFactory.Create(mediaSource, channel.TunerHostId, streamId);
        if (newStream is not IProbeableLiveStream probeableStream)
        {
            await newStream.Close();
            throw new InvalidOperationException("The SAT>IP live stream does not support probing.");
        }

        var streamReady = false;

        try
        {
            _logger.LogReturningNewStream(channelId, newStream.UniqueId);
            await newStream.Open(cancellationToken);

            // await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);

            var source = newStream.MediaSource;
            var info = await _streamProbe.ProbeStream(probeableStream);

            source.MediaStreams = info.MediaStreams.ToArray();
            source.Bitrate = info.Bitrate;
            source.Container = info.Container;
            source.Formats = info.Formats;
            source.Timestamp = info.Timestamp;
            source.Video3DFormat = info.Video3DFormat;
            source.VideoType = info.VideoType;
            source.SupportsProbing = false;
            source.AnalyzeDurationMs = 100;

            streamReady = true;
            _logger.LogExitMethod();
            return newStream;
        }
        finally
        {
            if (!streamReady)
            {
                await newStream.Close();
            }
        }
    }


    public Task<List<MediaSourceInfo>> GetChannelStreamMediaSources(string channelId, CancellationToken cancellationToken)
        => _satIpClient.GetMediaSources(channelId, cancellationToken);
}