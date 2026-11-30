using MediaBrowser.Model.Plugins;
using MediaBrowser.Controller.LiveTv;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public class PluginConfiguration : BasePluginConfiguration
{
	public List<string> AdditionalPlaylistUris { get; set; } = [];

	public bool IgnoreServerPlaylist { get; set; }

	public bool ReplacePlaylistHostWithTunerHost { get; set; } = true;

	public int EpgScanDurationSeconds { get; set; } = 30;

	public int UdpPortRangeStart { get; set; } = 50000;

	public int UdpPortRangeEnd { get; set; } = 50101;

	public List<SatIpHost> KnownSatIpHosts { get; set; } = [];

	public List<CachedTunerHostChannels> CachedTunerHostChannels { get; set; } = [];
}

public class CachedTunerHostChannels
{
	public string TunerHostId { get; set; } = string.Empty;

	public List<ChannelInfo> Channels { get; set; } = [];
}