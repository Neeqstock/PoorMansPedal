using System.Net;
using System.Net.Sockets;
using System.Text;
using PoorMansPedal.Surface.Core.Protocol;

namespace PoorMansPedal.Surface.Server;

/// <summary>
/// Answers "PFPDISCOVER1" UDP broadcasts with the PC's LAN address and surface port.
/// </summary>
public sealed class DiscoveryResponder : IDisposable
{
    private readonly SurfaceServerOptions _options;
    private readonly Action<string>? _log;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public DiscoveryResponder(SurfaceServerOptions options, Action<string>? log)
    {
        _options = options;
        _log = log;
    }

    public void Start()
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, _options.DiscoveryPort))
        {
            EnableBroadcast = true,
        };

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        _log?.Invoke($"Surface discovery listening on UDP {_options.DiscoveryPort}");
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udp!.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                _log?.Invoke($"Surface discovery error: {ex.Message}");
                continue;
            }

            string request = Encoding.UTF8.GetString(result.Buffer);
            if (!request.StartsWith("PFPDISCOVER1", StringComparison.Ordinal))
                continue;

            var reply = new DiscoveryReply
            {
                Name = _options.ServerName,
                Ip = NetworkUtil.GetLocalIPv4(),
                Port = _options.Port,
                Protocol = 1,
            };

            try
            {
                byte[] payload = SurfaceJson.Serialize(reply);
                await _udp.SendAsync(payload, result.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Surface discovery reply failed: {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Dispose();

        try
        {
            _loop?.Wait(1000);
        }
        catch
        {
        }

        _cts?.Dispose();
    }
}
