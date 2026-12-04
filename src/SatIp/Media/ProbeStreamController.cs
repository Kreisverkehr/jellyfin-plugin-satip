using Microsoft.AspNetCore.Mvc;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp.Media;

[ApiController]
[Route("Plugin/Kreisverkehr/SatIp/ProbeStreams")]
public sealed class ProbeStreamController(IProbeStreamRegistry probeStreamRegistry) : ControllerBase
{
    [HttpGet("{id}")]
    public IActionResult Get(string id)
    {
        if (!Guid.TryParseExact(id, "N", out var streamId)
            || !probeStreamRegistry.TryTake(streamId, out var stream)
            || stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return new FileStreamResult(stream, "video/mp2t");
    }
}
