using System;
using System.Collections.Concurrent;
using System.Net;
using System.Runtime.CompilerServices;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using Kreisverkehr.Jellyfin.Plugin.SatIp.M3U;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Upnp;
using Kreisverkehr.NetUpnp;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.DependencyInjection;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public interface ISatIpClient
{
    IAsyncEnumerable<TunerHostInfo> DiscoverServers(int discoveryDurationSeconds, CancellationToken cancellationToken = default);
    IEnumerable<TunerHostInfo> GetTunerHosts();
    Task<List<ChannelInfo>> GetChannels(bool respondFromCache, CancellationToken cancellationToken);
    Task<IEnumerable<ChannelInfo>> GetChannelsForTunerHost(TunerHostInfo tunerHost, bool respondFromCache = true);
    Task<ChannelInfo?> GetChannelById(string channelId, CancellationToken cancellationToken = default);
    Task<List<MediaSourceInfo>> GetMediaSources(string channelId, CancellationToken cancellationToken = default);
}

public class SatIpClient : ISatIpClient
{
    private const string SATIP_DEVICE_TYPE = "urn:ses-com:device:SatIPServer:1";
    private readonly IServiceProvider _serviceProvider;
    private readonly IServerConfigurationManager _config;
    private readonly ConcurrentDictionary<string, IReadOnlyList<ChannelInfo>> _channelCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _channelLoadLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _configurationLock = new(1, 1);

    public SatIpClient(IServiceProvider serviceProvider, IServerConfigurationManager config)
    {
        _serviceProvider = serviceProvider;
        _config = config;
    }

    public async IAsyncEnumerable<TunerHostInfo> DiscoverServers(int discoveryDurationSeconds, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var upnpDevices = _serviceProvider.GetRequiredService<IUpnpDeviceCollection<SatIpDescription>>();
        var upnpClient = _serviceProvider.GetRequiredService<IUpnpClient>();
        var pluginConfig = Plugin.GetConfiguration();
        await upnpClient.RunDiscoverDevicesAsync(SATIP_DEVICE_TYPE, discoveryDurationSeconds, waitForResponses: true, cancellationToken);
        foreach (var desc in _serviceProvider.GetRequiredService<IUpnpDeviceCollection<SatIpDescription>>())
        {
            if (desc.Item2.Device is SatIpDevice satIpDevice && desc.Item2.Device.DeviceType == SATIP_DEVICE_TYPE)
            {
                SatIpHost host = new() { Host = desc.Item1.Host, Device = satIpDevice };
                var index = pluginConfig.KnownSatIpHosts.FindIndex(existing => existing.Equals(host));
                if (index >= 0)
                {
                    pluginConfig.KnownSatIpHosts[index] = host;
                }
                else
                {
                    pluginConfig.KnownSatIpHosts.Add(host);
                }

                foreach (var hostInfo in host.GetTunerHosts().Where(h => h.DeviceId.Split('/')[1].Equals("M3U", StringComparison.OrdinalIgnoreCase)))
                {
                    yield return hostInfo;
                }
            }
        }
        Plugin.Instance?.UpdateConfiguration(pluginConfig);
    }

    public async Task<IEnumerable<ChannelInfo>> GetChannelsForTunerHost(TunerHostInfo tunerHost, bool respondFromCache = true)
    {
        if (respondFromCache && _channelCache.TryGetValue(tunerHost.DeviceId, out var cachedChannels))
            return cachedChannels;

        var channelLoadLock = _channelLoadLocks.GetOrAdd(tunerHost.DeviceId, _ => new SemaphoreSlim(1, 1));
        await channelLoadLock.WaitAsync();
        try
        {
            if (respondFromCache && _channelCache.TryGetValue(tunerHost.DeviceId, out cachedChannels))
                return cachedChannels;

            PluginConfiguration configuration;
            await _configurationLock.WaitAsync();
            try
            {
                configuration = Plugin.GetConfiguration();
            }
            finally
            {
                _configurationLock.Release();
            }

            if (respondFromCache)
            {
                var persistedCache = configuration.CachedTunerHostChannels
                    .FirstOrDefault(cache => string.Equals(cache.TunerHostId, tunerHost.DeviceId, StringComparison.OrdinalIgnoreCase));
                if (persistedCache is not null)
                {
                    cachedChannels = persistedCache.Channels.ToArray();
                    _channelCache[tunerHost.DeviceId] = cachedChannels;
                    return cachedChannels;
                }
            }

            var host = configuration.KnownSatIpHosts.FirstOrDefault(candidate =>
                candidate.Device.UniqueDeviceName.Equals(tunerHost.DeviceId.Split('/').FirstOrDefault(), StringComparison.OrdinalIgnoreCase));
            if (host is null)
                return Enumerable.Empty<ChannelInfo>();

            cachedChannels = (await ChannelReader.CreateChannelReader(tunerHost, host).GetChannels()).ToArray();

            await _configurationLock.WaitAsync();
            try
            {
                var currentConfiguration = Plugin.GetConfiguration();
                var persistentEntry = currentConfiguration.CachedTunerHostChannels
                    .FirstOrDefault(cache => string.Equals(cache.TunerHostId, tunerHost.DeviceId, StringComparison.OrdinalIgnoreCase));
                if (persistentEntry is null)
                {
                    currentConfiguration.CachedTunerHostChannels.Add(new CachedTunerHostChannels
                    {
                        TunerHostId = tunerHost.DeviceId,
                        Channels = cachedChannels.ToList(),
                    });
                }
                else
                {
                    persistentEntry.Channels = cachedChannels.ToList();
                }

                Plugin.Instance?.UpdateConfiguration(currentConfiguration);
            }
            finally
            {
                _configurationLock.Release();
            }

            _channelCache[tunerHost.DeviceId] = cachedChannels;
            return cachedChannels;
        }
        finally
        {
            channelLoadLock.Release();
        }
    }

    public async Task<List<ChannelInfo>> GetChannels(bool respondFromCache, CancellationToken cancellationToken = default)
    {
        var channels = new Dictionary<string, ChannelInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var tunerHost in GetTunerHosts())
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var channel in await GetChannelsForTunerHost(tunerHost, respondFromCache))
            {
                channels[channel.Id] = channel;
            }
        }

        return channels.Values.ToList();
    }

    public async Task<ChannelInfo?> GetChannelById(string channelId, CancellationToken cancellationToken = default)
        => (await GetChannels(respondFromCache: true, cancellationToken))
            .FirstOrDefault(channel => string.Equals(channel.Id, channelId, StringComparison.OrdinalIgnoreCase));

    public async Task<List<MediaSourceInfo>> GetMediaSources(string channelId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var channel = await GetChannelById(channelId);
        if (channel is null)
            return [];

        var tunerHost = GetTunerHostById(channel.TunerHostId);
        if (tunerHost is null)
            return [];

        var satIpHost = GetSatIpHostForTuner(tunerHost);
        if (satIpHost is null)
            return [];

        var mediaSources = await ChannelReader.CreateChannelReader(tunerHost, satIpHost).GetMediaSource(channel);
        return mediaSources.ToList();
    }

    public SatIpHost? GetSatIpHostForTuner(TunerHostInfo tunerHost)
        => Plugin.GetConfiguration().KnownSatIpHosts.FirstOrDefault(h => h.Device.UniqueDeviceName.Equals(tunerHost.DeviceId.Split('/').FirstOrDefault(), StringComparison.OrdinalIgnoreCase));

    public IEnumerable<TunerHostInfo> GetTunerHosts()
        => from tunerHost in _config.GetLiveTvOptions()?.TunerHosts ?? []
           where tunerHost.Type.Equals(TunerHost.SATIP_TUNER_HOST_TYPE, StringComparison.OrdinalIgnoreCase)
           where Plugin.GetConfiguration().KnownSatIpHosts.Select(h => h.Device.UniqueDeviceName).Contains(tunerHost.DeviceId.Split('/').FirstOrDefault(), StringComparer.OrdinalIgnoreCase)
           select tunerHost;

    public TunerHostInfo? GetTunerHostById(string tunerHostId)
        => _config.GetLiveTvOptions()?.TunerHosts?.FirstOrDefault(t => t.DeviceId == tunerHostId);
}

public abstract class ChannelReader
{
    private static readonly ConcurrentDictionary<string, Lazy<ChannelReader>> _channelReaders = new(StringComparer.OrdinalIgnoreCase);

    public static ChannelReader CreateChannelReader(TunerHostInfo tunerHost, SatIpHost satIpHost)
        => _channelReaders.GetOrAdd(tunerHost.DeviceId, _ => new Lazy<ChannelReader>(() => CreateChannelReaderInstance(tunerHost, satIpHost), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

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

public class SatIpHost : IEquatable<SatIpHost>
{
    public required string Host { get; set; }
    public required SatIpDevice Device { get; set; }

    public IEnumerable<TunerHostInfo> GetTunerHosts()
    {
        List<string> deviceCap = Device.SatIpCapabilities?.Split(',')?.ToList() ?? [];
        if (!string.IsNullOrWhiteSpace(Device.SatIpM3U) || Plugin.GetConfiguration().AdditionalPlaylistUris.Count != 0)
            deviceCap.Add("M3U-1");

        return deviceCap.Select(CreateTunerHostInfo);
    }

    private TunerHostInfo CreateTunerHostInfo(string satIpRes)
    {
        var capabilityParts = satIpRes.Split('-', 2);
        var modulationSystem = capabilityParts[0];
        var friendlyName = string.IsNullOrWhiteSpace(modulationSystem)
            ? Device.FriendlyName
            : $"[{modulationSystem}] - {Device.FriendlyName}";

        return new TunerHostInfo
        {
            DeviceId = $"{Device.UniqueDeviceName}/{modulationSystem}",
            FriendlyName = friendlyName,
            Url = Device.PresentationUrl,
            Source = modulationSystem,
            Type = TunerHost.SATIP_TUNER_HOST_TYPE,
            TunerCount = int.Parse(capabilityParts[1]),
        };
    }

    public bool Equals(SatIpHost? other)
        => other is not null
        && other.Device.UniqueDeviceName.Equals(Device.UniqueDeviceName, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode()
        => StringComparer.OrdinalIgnoreCase.GetHashCode(Device.UniqueDeviceName);

    public override bool Equals(object? obj)
        => obj is SatIpHost satIpHost
        && Equals(satIpHost);
}