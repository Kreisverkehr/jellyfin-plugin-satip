using Kreisverkehr.Jellyfin.Plugin.SatIp.Dvb;
using Kreisverkehr.Jellyfin.Plugin.SatIp.Rtsp;
using MediaBrowser.Controller;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Kreisverkehr.Jellyfin.Plugin.SatIp;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddUpnp();

        serviceCollection.AddSingleton<ISatIpClient, SatIpClient>();
        serviceCollection.AddSingleton<ITunerHost, TunerHost>();
        serviceCollection.AddSingleton<IListingsProvider,ListingsProvider>();
        serviceCollection.AddSingleton<IProgramInfoFactory, ProgramInfoFactory>();
        serviceCollection.AddSingleton<IRtpPortAllocator, RtpPortAllocator>();
        serviceCollection.AddSingleton<IRtspSessionFactory, RtspSessionFactory>();
        serviceCollection.AddSingleton<ISatIpLiveStreamFactory, SatIpLiveStreamFactory>();
        serviceCollection.AddKeyedTransient<IEpgScanner, Dvb.EpgScanner>("dvb");
        serviceCollection.AddDvbMetadataDecoder();
    }
}