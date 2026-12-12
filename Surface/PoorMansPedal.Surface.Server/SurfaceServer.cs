using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Surface.Server;

/// <summary>
/// Listens for phones, owns the session registry, and dispatches touch events.
/// One TCP listener serves both LAN clients and adb-reverse USB clients.
/// </summary>
public sealed class SurfaceServer : IAsyncDisposable
{
    private readonly SurfaceServerOptions _options;
    private readonly Action<string>? _log;
    private readonly ScreenRegistry _screens = new();
    private readonly SessionRegistry _sessions = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _screenUpdate = new(1, 1);
    private TcpListener? _listener;
    private DiscoveryResponder? _discovery;
    private AdbTunnelService? _adb;
    private Task? _acceptTask;
    private Task? _livenessTask;
    private bool _started;

    public SurfaceServer(SurfaceServerOptions options, Action<string>? log = null)
    {
        _options = options;
        _log = log;
    }

    public event EventHandler<SurfaceSession>? SessionConnected;
    public event EventHandler<SurfaceSession>? SessionDisconnected;
    public event EventHandler<SurfaceSession>? SessionResized;
    public event EventHandler<SurfaceRegionEventArgs>? RegionTouched;
    public event EventHandler<SurfaceSession>? TouchReceived;
    public event Action<SurfaceSession, ScreenDefinition, TouchSample>? TouchSampleReceived;

    public IReadOnlyCollection<SurfaceSession> Sessions => _sessions.All;
    public string? AccessCode => _options.AccessCode;

    public void SetDefaultScreen(ScreenDefinition screen) => _screens.SetDefault(screen);

    public async Task SetDefaultScreenAndBroadcastAsync(ScreenDefinition screen)
    {
        await _screenUpdate.WaitAsync().ConfigureAwait(false);
        try
        {
            _screens.SetDefault(screen);
            foreach (SurfaceSession session in _sessions.All)
            {
                try
                {
                    await session.SendScreenAsync(screen).ConfigureAwait(false);
                }

                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or ChannelClosedException)
                {
                    _log?.Invoke($"Surface: could not update {session.DeviceName}: {ex.Message}");
                }
            }
        }
        finally
        {
            _screenUpdate.Release();
        }
    }

    public async Task SetVibrationAsync(bool enabled)
    {
        await _screenUpdate.WaitAsync().ConfigureAwait(false);
        try
        {
            _options.VibrateWhilePressed = enabled;
            byte[] payload = SurfaceJson.Serialize(new ClientSettingsMessage { VibrateWhilePressed = enabled });
            foreach (SurfaceSession session in _sessions.All)
            {
                try
                {
                    await session.SendAsync(FrameType.ClientSettings, payload).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or ChannelClosedException)
                {
                    _log?.Invoke($"Surface: could not update {session.DeviceName}: {ex.Message}");
                }
            }
        }
        finally
        {
            _screenUpdate.Release();
        }
    }

    public void SetScreen(ScreenDefinition screen)
    {
        _screens.Set(screen);
        _ = PushScreenAsync(screen);
    }

    public void AssignScreen(Guid sessionId, string screenId)
    {
        SurfaceSession? session = _sessions.Get(sessionId);
        ScreenDefinition? screen = _screens.Get(screenId);
        if (session is not null && screen is not null)
            _ = SafeSendScreenAsync(session, screen);
    }

    public void Start()
    {
        if (_started)
            return;

        try
        {
            _listener = new TcpListener(IPAddress.Any, _options.Port);
            _listener.Start();
            _log?.Invoke($"Surface server listening on 0.0.0.0:{_options.Port}");

            if (_options.EnableDiscovery)
            {
                _discovery = new DiscoveryResponder(_options, _log);
                _discovery.Start();
            }

            if (_options.EnableAdbTunnel)
            {
                _adb = new AdbTunnelService(_options, _log);
                _adb.Start();
            }

            _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
            _livenessTask = Task.Run(() => LivenessLoopAsync(_cts.Token));
            _started = true;
        }
        catch
        {
            _discovery?.Dispose();
            _discovery = null;
            _adb?.Dispose();
            _adb = null;

            try
            {
                _listener?.Stop();
            }
            catch
            {
            }

            _listener = null;
            throw;
        }
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Socket socket;
            try
            {
                socket = await _listener!.AcceptSocketAsync(cancellationToken).ConfigureAwait(false);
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
                _log?.Invoke($"Surface accept error: {ex.Message}");
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(socket, cancellationToken), cancellationToken);
        }
    }

    private async Task HandleClientAsync(Socket socket, CancellationToken cancellationToken)
    {
        SurfaceSession? session = null;

        try
        {
            using (var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                handshakeCts.CancelAfter(_options.HandshakeTimeoutMs);
                session = await SurfaceSession.CreateAsync(socket, _options, handshakeCts.Token).ConfigureAwait(false);
            }

            SurfaceSession? duplicate = _sessions.FindByDeviceId(session.DeviceId);
            if (duplicate is not null)
            {
                _log?.Invoke($"Surface: replacing previous session for {session.DeviceId}");
                duplicate.Close();
                if (_sessions.Remove(duplicate))
                    SessionDisconnected?.Invoke(this, duplicate);
                await duplicate.DisposeAsync().ConfigureAwait(false);
            }

            await _screenUpdate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                _sessions.Add(session);

                await session.SendAsync(FrameType.Welcome, SurfaceJson.Serialize(new WelcomeMessage
                {
                    SessionId = session.Id.ToString(),
                    ServerName = _options.ServerName,
                    Protocol = 1,
                    HeartbeatMs = 1000,
                    VibrateWhilePressed = _options.VibrateWhilePressed,
                })).ConfigureAwait(false);

                ScreenDefinition? screen = _screens.GetDefault();
                if (screen is not null)
                {
                    bool known = session.KnownScreens.Any(knownScreen =>
                        string.Equals(knownScreen.Id, screen.Id, StringComparison.Ordinal) &&
                        knownScreen.Revision >= screen.Revision);

                    if (known)
                        session.SetScreen(screen);
                    else
                        await session.SendScreenAsync(screen).ConfigureAwait(false);
                }
            }
            finally
            {
                _screenUpdate.Release();
            }

            SessionConnected?.Invoke(this, session);
            _log?.Invoke($"Surface: {session.DeviceName} connected ({session.Transport}) from {socket.RemoteEndPoint}");

            while (!cancellationToken.IsCancellationRequested)
            {
                Frame? frame = await session.ReadFrameAsync(cancellationToken).ConfigureAwait(false);
                if (frame is null)
                    break;

                session.Touch();
                await DispatchAsync(session, frame.Value, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (SurfaceHandshakeException ex)
        {
            _log?.Invoke($"Surface handshake rejected: {ex.Code} - {ex.Message}");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Surface session error: {ex.Message}");
        }
        finally
        {
            if (session is not null)
            {
                if (_sessions.Remove(session))
                    SessionDisconnected?.Invoke(this, session);

                await session.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                try
                {
                    socket.Dispose();
                }
                catch
                {
                }
            }
        }
    }

    private async Task DispatchAsync(SurfaceSession session, Frame frame, CancellationToken cancellationToken)
    {
        switch (frame.Type)
        {
            case FrameType.Touch:
            {
                if (!TouchCodec.TryDecode(frame.Payload, out TouchSample[] samples))
                {
                    _log?.Invoke("Surface: malformed touch frame");
                    return;
                }

                ScreenDefinition? screen = session.GetScreen();
                if (screen is null)
                    return;

                foreach (TouchSample sample in samples)
                {
                    long startTicks = Stopwatch.GetTimestamp();
                    TouchReceived?.Invoke(this, session);
                    TouchSampleReceived?.Invoke(session, screen, sample);

                    RegionDefinition? region = sample.Action switch
                    {
                        TouchAction.Down => session.CaptureRegion(
                            sample.PointerId,
                            sample.NormalizedX,
                            sample.NormalizedY),
                        TouchAction.Up or TouchAction.Cancel => session.ReleaseRegion(sample.PointerId),
                        _ => null,
                    };

                    if (region is null)
                        continue;

                    double dispatchMicroseconds =
                        (Stopwatch.GetTimestamp() - startTicks) * 1_000_000.0 / Stopwatch.Frequency;

                    RegionTouched?.Invoke(
                        this,
                        new SurfaceRegionEventArgs(session, screen, region, sample, dispatchMicroseconds));
                }

                break;
            }

            case FrameType.Ping:
            {
                if (TouchCodec.TryDecodePing(frame.Payload, out uint timestamp))
                    await session.SendAsync(FrameType.Pong, TouchCodec.EncodePing(timestamp)).ConfigureAwait(false);
                break;
            }

            case FrameType.Resize:
            {
                ResizeMessage? resize = SurfaceJson.Deserialize<ResizeMessage>(frame.Payload);
                if (resize is not null)
                {
                    session.UpdateScreenSize(resize.Width, resize.Height, resize.DensityDpi);
                    SessionResized?.Invoke(this, session);
                }
                break;
            }

            case FrameType.ScreenAck:
                break;

            default:
                _log?.Invoke($"Surface: ignoring frame type 0x{(byte)frame.Type:X2}");
                break;
        }
    }

    private async Task PushScreenAsync(ScreenDefinition screen)
    {
        foreach (SurfaceSession session in _sessions.All)
        {
            ScreenDefinition? current = session.GetScreen();
            if (current is null || !string.Equals(current.Id, screen.Id, StringComparison.Ordinal))
                continue;

            await SafeSendScreenAsync(session, screen).ConfigureAwait(false);
        }
    }

    private static async Task SafeSendScreenAsync(SurfaceSession session, ScreenDefinition screen)
    {
        try
        {
            await session.SendScreenAsync(screen).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task LivenessLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            DateTime cutoff = DateTime.UtcNow.AddMilliseconds(-_options.LivenessTimeoutMs);

            foreach (SurfaceSession session in _sessions.All)
            {
                if (session.LastSeenUtc >= cutoff)
                    continue;

                _log?.Invoke($"Surface: {session.DeviceName} timed out");
                session.Close();
                if (_sessions.Remove(session))
                    SessionDisconnected?.Invoke(this, session);

                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();

        try
        {
            _listener?.Stop();
        }
        catch
        {
        }

        _discovery?.Dispose();
        _adb?.Dispose();

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (_livenessTask is not null)
        {
            try
            {
                await _livenessTask.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        foreach (SurfaceSession session in _sessions.All)
            await session.DisposeAsync().ConfigureAwait(false);

        _cts.Dispose();
        _started = false;
    }
}
