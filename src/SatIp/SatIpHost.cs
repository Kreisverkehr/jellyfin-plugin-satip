using Kreisverkehr.Jellyfin.Plugin.SatIp.Upnp;
using MediaBrowser.Model.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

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