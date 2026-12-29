using System.Net;
using System.Net.Sockets;

namespace DesktopAgent.AI.LlamaRuntime;

internal static class PortFinder
{
    public static int GetFreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
