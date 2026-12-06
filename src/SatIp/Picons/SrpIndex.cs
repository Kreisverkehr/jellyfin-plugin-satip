using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Web;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Extensions;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Picons;

public interface ISrpIndex : IReadOnlyCollection<SrpEntry>
{
    Uri? GetPiconUri(ChannelKey channelKey, Uri streamUri);
}

public class SrpIndex : ISrpIndex
{
    private const string SRP_INDEX = "https://raw.githubusercontent.com/picons/picons/refs/heads/master/build-source/srp.index";
    private const string SRP_LOGO_LIST = "https://api.github.com/repos/picons/picons/git/trees/master?recursive=1";
    private Lazy<List<SrpEntry>> _entries;
    private Lazy<GitTree> _gitTree;

    public SrpIndex()
    {
        _entries = new(Parse, LazyThreadSafetyMode.ExecutionAndPublication);
        _gitTree = new(GetTree, LazyThreadSafetyMode.ExecutionAndPublication);
        // var test = _gitTree.Value;
    }

    public Uri? GetPiconUri(ChannelKey channelKey, Uri streamUri)
    {
        var keyPrefix = GetKeyPrefix(streamUri.QueryParameters["msys"] ?? string.Empty);
        var entry = _entries.Value.FirstOrDefault(e => MatchesChannel(e, channelKey, keyPrefix));
        if (entry is null)
            return null;

        return new($"https://raw.githubusercontent.com/picons/picons/refs/heads/master/build-source/logos/{entry.IconReference}.default.svg");
    }

    private uint GetKeyPrefix(string frontendType)
    {
        if (frontendType.StartsWith("dvbc", StringComparison.OrdinalIgnoreCase))
            return 0xFFFF;
        if (frontendType.StartsWith("dvbt", StringComparison.OrdinalIgnoreCase))
            return 0xEEEE;

        return 0;
    }

    private bool MatchesChannel(SrpEntry entry, ChannelKey key, uint nsPrefix)
        => entry.Key.Namespace.Prefix == nsPrefix
        && entry.Key.ServiceId == key.ServiceId
        && entry.Key.TransportStreamId == key.TransportStreamId
        && entry.Key.OriginalNetworkId == key.OriginalNetworkId
    ;

    private List<SrpEntry> Parse()
    {
        var httpClient = new HttpClient();
        using var responseReader = new StreamReader(httpClient.GetStreamAsync(SRP_INDEX).GetAwaiter().GetResult());

        string? line;
        List<SrpEntry> entries = [];
        while ((line = responseReader.ReadLine()) != null)
        {
            try
            {
                var parts = line.Split('=');
                var keyParts = parts[0].Split('_');
                uint nsNum = uint.Parse(keyParts[3], NumberStyles.HexNumber);
                entries.Add(new(
                    new(
                        ushort.Parse(keyParts[0], NumberStyles.HexNumber),
                        ushort.Parse(keyParts[1], NumberStyles.HexNumber),
                        ushort.Parse(keyParts[2], NumberStyles.HexNumber),
                        new((ushort)(nsNum >> 16), (ushort)(nsNum & 0xFFFFFFFF))
                    ),
                    parts[1]
                ));
            }
            catch (Exception) { }
        }
        return entries;
    }

    private GitTree GetTree()
    {
        var httpClient = new HttpClient();
        return httpClient.GetFromJsonAsync<GitTree>(SRP_LOGO_LIST).GetAwaiter().GetResult() ?? new();
    }

    public int Count => _entries.Value.Count;

    public IEnumerator<SrpEntry> GetEnumerator() => _entries.Value.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _entries.Value.GetEnumerator();
}

public record SrpEntry(SrpKey Key, string IconReference);
public record SrpKey(ushort ServiceId, ushort TransportStreamId, ushort OriginalNetworkId, SrpNamespace Namespace);
public record SrpNamespace(ushort Prefix, ushort Suffix);

public class GitTree
{
    [JsonPropertyName("sha")]
    public string Sha { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("tree")]
    public TreeEntry[] Tree { get; set; } = [];
}

public class TreeEntry
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = string.Empty;
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;
    [JsonPropertyName("sha")]
    public string Sha { get; set; } = string.Empty;
    [JsonPropertyName("size")]
    public uint Size { get; set; }
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}