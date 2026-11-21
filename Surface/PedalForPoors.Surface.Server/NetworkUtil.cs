using System.Net;
using System.Net.Sockets;

namespace PedalForPoors.Surface.Server;

public static class NetworkUtil
{
    public static string GetLocalIPv4()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
                return endPoint.Address.ToString();
        }
        catch
        {
        }

        try
        {
            IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
            IPAddress? address = host.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (address is not null)
                return address.ToString();
        }
        catch
        {
        }

        return "127.0.0.1";
    }
}
