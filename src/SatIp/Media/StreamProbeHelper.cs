using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Microsoft.Extensions.Logging;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Media;

public interface IStreamProbeHelper
{
    IReadOnlySet<string> AvailableDecoders { get; }
    IReadOnlySet<string> AvailableEncoders { get; }
    Task<MediaInfo> ProbeStream(IProbeableLiveStream liveStream, CancellationToken cancellationToken = default);
}

public partial class StreamProbeHelper : IStreamProbeHelper
{
    private readonly ILogger<StreamProbeHelper> _logger;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IProbeStreamRegistry _probeStreamRegistry;
    private readonly IServerApplicationHost _applicationHost;
    private readonly Lazy<IReadOnlySet<string>> _availableDecoders;
    private readonly Lazy<IReadOnlySet<string>> _availableEncoders;

    public StreamProbeHelper(ILogger<StreamProbeHelper> logger, IMediaEncoder mediaEncoder, IProbeStreamRegistry probeStreamRegistry, IServerApplicationHost applicationHost)
    {
        _logger = logger;
        _mediaEncoder = mediaEncoder;
        _probeStreamRegistry = probeStreamRegistry;
        _applicationHost = applicationHost;
        _availableDecoders = new(() => GetCodecs("decoders").ToHashSet(StringComparer.OrdinalIgnoreCase).AsReadOnly(), LazyThreadSafetyMode.ExecutionAndPublication);
        _availableEncoders = new(() => GetCodecs("encoders").ToHashSet(StringComparer.OrdinalIgnoreCase).AsReadOnly(), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlySet<string> AvailableDecoders => _availableDecoders.Value;

    public IReadOnlySet<string> AvailableEncoders => _availableEncoders.Value;

    public async Task<MediaInfo> ProbeStream(IProbeableLiveStream liveStream, CancellationToken cancellationToken = default)
    {
        var probeStream = liveStream.GetStream();
        var probeStreamId = _probeStreamRegistry.Register(probeStream);
        MediaInfo newMediaInfo;

        try
        {
            newMediaInfo = await _mediaEncoder.GetMediaInfo(
                new()
                {
                    MediaSource = new()
                    {
                        Path = $"{_applicationHost.GetApiUrlForLocalAccess().TrimEnd('/')}/Plugin/Kreisverkehr/SatIp/ProbeStreams/{probeStreamId:N}",
                        Protocol = MediaProtocol.Http,
                        AnalyzeDurationMs = (int)TimeSpan.FromSeconds(3).TotalMilliseconds
                    },
                    MediaType = DlnaProfileType.Video,
                    ExtractChapters = false
                },
                cancellationToken);
        }
        finally
        {
            _probeStreamRegistry.Remove(probeStreamId);
        }

        Sanitize(newMediaInfo);

        return newMediaInfo;
    }

    private void Sanitize(MediaInfo mediaInfo)
    {
        foreach (var mediaStream in mediaInfo.MediaStreams.Where(IsUnsupportedStream))
        {
            mediaStream.Type = MediaStreamType.Data;
        }
    }

    private bool IsUnsupportedStream(MediaStream mediaStream) => mediaStream switch
    {
        { Codec: null } => true,
        { Codec: "DVBSUB" } => !AvailableDecoders.Contains("dvbsub"),
        // { Codec: "DVBTXT" } => !AvailableDecoders.Contains("libzvbi_teletextdec"),
        { Type: MediaStreamType.Audio } or { Type: MediaStreamType.Video } => false,
        _ => true
    };

    private IEnumerable<string> GetCodecs(string option)
    {
        _logger.LogEnterMethod();
        string output;
        try
        {
            output = GetProcessOutput(_mediaEncoder.EncoderPath, "-" + option, false, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error detecting available {option}", option);
            return [];
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        var found = CodecRegex
            .Matches(output)
            .Select(x => x.Groups["codec"].Value);

        _logger.LogExitMethod();
        return found;
    }

    private string GetProcessOutput(string path, string arguments, bool readStdErr, string? testKey)
    {
        _logger.LogEnterMethod();
        var redirectStandardIn = !string.IsNullOrEmpty(testKey);
        using (var process = new Process
        {
            StartInfo = new ProcessStartInfo(path, arguments)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                ErrorDialog = false,
                RedirectStandardInput = redirectStandardIn,
                StandardOutputEncoding = Encoding.UTF8,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                RedirectStandardError = true
            }
        })
        {
            _logger.LogDebug("Running {Path} {Arguments}", path, arguments);

            process.Start();

            if (redirectStandardIn)
            {
                using var writer = process.StandardInput;
                writer.Write(testKey);
            }
            
            using var standardOutput = process.StandardOutput;
            using var standardError = process.StandardError;
            var standardOutputTask = standardOutput.ReadToEndAsync();
            var standardErrorTask = standardError.ReadToEndAsync();
            process.WaitForExit();
            Task.WaitAll(standardOutputTask, standardErrorTask);

            _logger.LogExitMethod();
            return (readStdErr ? standardErrorTask : standardOutputTask).GetAwaiter().GetResult();
        }
    }

    [GeneratedRegex("^\\s\\S{6}\\s(?<codec>[\\w|-]+)\\s+.+$", RegexOptions.Multiline)]
    private static partial Regex CodecRegex { get; }
}