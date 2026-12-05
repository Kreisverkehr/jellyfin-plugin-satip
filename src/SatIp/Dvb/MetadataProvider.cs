using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using System.Web;
using Kreisverkehr.DvbMetadataDecoder;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Rtsp;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using Microsoft.EntityFrameworkCore.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;

public class MetadataProvider : IMetadataProvider
{
    private readonly ILogger<MetadataProvider> _logger;
    private readonly IProgramInfoFactory _programInfoFactory;
    private readonly IRtspSessionFactory _rtspSessionFactory;
    private readonly IDvbMetadataRepository _dvbMetadata;
    private readonly IDvbMetadataDecoder _decoder;

    public MetadataProvider(ILogger<MetadataProvider> logger, IProgramInfoFactory programInfoFactory, IRtspSessionFactory rtspSessionFactory, IDvbMetadataRepository dvbMetadata, IDvbMetadataDecoder decoder)
    {
        _logger = logger;
        _programInfoFactory = programInfoFactory;
        _rtspSessionFactory = rtspSessionFactory;
        _dvbMetadata = dvbMetadata;
        _decoder = decoder;
    }

    public async IAsyncEnumerable<ProgramInfo> GetProgramInfoAsync(string channelId, Uri streamUri, DateTime startDateUtc, DateTime endDateUtc, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (_ = _logger.BeginScope("epg scan for channel {channelId}", channelId))
        {
            _logger.LogScanningPrograms(channelId);
            await foreach (var program in ScanStreamAsync(channelId, streamUri, cancellationToken))
            {
                if (program.EndDate >= startDateUtc && program.StartDate <= endDateUtc)
                {
                    program.ChannelId = channelId;
                    _logger.LogDiscoveredProgram(program.Id, program.Name, program.StartDate, program.EndDate);
                    yield return program;
                }
            }
        }
    }

    public async Task<string> GetChannelKey(Uri streamUri, CancellationToken cancellationToken = default)
    {
        if (_dvbMetadata.ProgramAssociationTable.TransportStreamId == 0 || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
        {
            await RunScanMultiplexAsync(streamUri.GetMultiplexUri(), TimeSpan.FromSeconds(2), cancellationToken);
        }

        var requestedServiceId = GetServiceIdInternal(streamUri);
        if (requestedServiceId is null || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
            return string.Empty;

        return $"{requestedServiceId:X4}:{_dvbMetadata.ActualTransportStreamServiceDescriptionTable.TransportStreamId:X4}:{_dvbMetadata.ActualTransportStreamServiceDescriptionTable.OriginalNetworkId:X4}";
    }

    public async Task<string> GetChannelServiceProvider(Uri streamUri, CancellationToken cancellationToken = default)
    {
        if (_dvbMetadata.ProgramAssociationTable.TransportStreamId == 0 || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
        {
            await RunScanMultiplexAsync(streamUri.GetMultiplexUri(), TimeSpan.FromSeconds(2), cancellationToken);
        }

        var requestedServiceId = GetServiceIdInternal(streamUri);
        if (requestedServiceId is null || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
            return string.Empty;

        var serviceDescriptor = GetServiceDescriptor(requestedServiceId.Value);
        if(serviceDescriptor is null)
            return string.Empty;

        return serviceDescriptor.ServiceProviderName;
    }

    public async Task<ChannelType> GetChannelType(Uri streamUri, CancellationToken cancellationToken = default)
    {
        if (_dvbMetadata.ProgramAssociationTable.TransportStreamId == 0 || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
        {
            await RunScanMultiplexAsync(streamUri.GetMultiplexUri(), TimeSpan.FromSeconds(2), cancellationToken);
        }

        var requestedServiceId = GetServiceIdInternal(streamUri);
        if (requestedServiceId is null || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
            return default;

        var serviceDescriptor = GetServiceDescriptor(requestedServiceId.Value);
        if(serviceDescriptor is null)
            return default;

        return (serviceDescriptor.ServiceInfo?.IsRadio ?? false) ? ChannelType.Radio : ChannelType.TV;
    }

    public async Task<bool> GetChannelIsHD(Uri streamUri, CancellationToken cancellationToken = default)
    {
        if (_dvbMetadata.ProgramAssociationTable.TransportStreamId == 0 || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
        {
            await RunScanMultiplexAsync(streamUri.GetMultiplexUri(), TimeSpan.FromSeconds(2), cancellationToken);
        }

        var requestedServiceId = GetServiceIdInternal(streamUri);
        if (requestedServiceId is null || _dvbMetadata.ActualTransportStreamServiceDescriptionTable is null)
            return default;

        var serviceDescriptor = GetServiceDescriptor(requestedServiceId.Value);
        if(serviceDescriptor is null)
            return default;

        return serviceDescriptor.ServiceInfo?.IsHD ?? false;
    }

    private IServiceDescriptor? GetServiceDescriptor(ushort serviceId)
        => _dvbMetadata
            .ActualTransportStreamServiceDescriptionTable?
            .Services
            .FirstOrDefault(s => s.ServiceId == serviceId)?
            .Descriptors
            .OfType<IServiceDescriptor>()
            .FirstOrDefault();

    private async IAsyncEnumerable<ProgramInfo> ScanStreamAsync(string channelId, Uri streamUri, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_dvbMetadata.ProgramAssociationTable.TransportStreamId == 0)
        {
            var scanDuration = TimeSpan.FromSeconds(Math.Max(1, Plugin.GetConfiguration().EpgScanDurationSeconds));
            await RunScanMultiplexAsync(streamUri.GetMultiplexUri(), scanDuration, cancellationToken);
        }

        var requestedServiceId = GetServiceIdInternal(streamUri);
        if (requestedServiceId is null)
        {
            _logger.LogEpgServiceIdNotFound(channelId, HttpUtility.ParseQueryString(streamUri.Query)["pids"] ?? string.Empty);
            yield break;
        }

        if (_dvbMetadata.ActualTransportStreamScheduleEventInformationTables.FirstOrDefault(t => t.ServiceId == requestedServiceId) is not IEventInformationTable eit)
        {
            _logger.LogEpgTableNotFound(channelId, requestedServiceId.Value);
            yield break;
        }

        _logger.LogEpgTableFound(channelId, requestedServiceId.Value);
        await foreach (var program in _programInfoFactory.GetProgramInfoFromEit(eit))
        {
            yield return program;
        }
    }

    private ushort? GetServiceIdInternal(Uri streamUri)
    {
        // Get requested PIDs from the SAT>IP stream URI query parameters
        var pidsValue = HttpUtility.ParseQueryString(streamUri.Query)["pids"];
        var requestedPids = pidsValue?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => int.TryParse(value, out var pid) ? pid : -1)
            .Where(pid => pid is >= 0 and <= 0x1fff)
            .ToHashSet() ?? [];
        if (requestedPids.Count == 0)
        {
            _logger.LogInvalidPidsParameter();
            return null;
        }
        var assoc = _dvbMetadata.ProgramAssociationTable.PidAssociations.FirstOrDefault(assoc => requestedPids.Contains(assoc.ProgramMapPid));

        if (assoc is not null)
            _logger.LogFoundServiceId(assoc.ProgramNumber, assoc.ProgramMapPid);

        return assoc?.ProgramNumber;
    }

    private async Task RunScanMultiplexAsync(Uri multiplexUri, TimeSpan scanDuration, CancellationToken cancellationToken)
    {
        using var scanCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        scanCancellation.CancelAfter(scanDuration);

        RtspSession? session = null;
        try
        {
            session = await _rtspSessionFactory.OpenAsync(multiplexUri, scanCancellation.Token).ConfigureAwait(false);
            while (true)
            {
                var rtpPacket = await session.ReceiveRtpAsync(scanCancellation.Token).ConfigureAwait(false);
                await _decoder.FeedAsync(rtpPacket.Payload);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (session is not null)
                await session.DisposeAsync().ConfigureAwait(false);
        }
    }
}