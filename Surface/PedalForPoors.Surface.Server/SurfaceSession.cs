using System.Net.Sockets;
using System.Threading.Channels;
using PedalForPoors.Surface.Core.Protocol;
using PedalForPoors.Surface.Core.Screens;

namespace PedalForPoors.Surface.Server;

/// <summary>
/// One connected phone. Owns its socket, its outbound queue, and its screen state.
/// </summary>
public sealed class SurfaceSession : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly NetworkStream _stream;
    private readonly Channel<Frame> _outbound;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writeTask;
    private readonly object _screenLock = new();
    private readonly Dictionary<byte, RegionDefinition> _capturedRegions = new();
    private ScreenDefinition? _currentScreen;
    private long _lastSeenTicks = DateTime.UtcNow.Ticks;
    private int _disposed;

    private SurfaceSession(Socket socket, NetworkStream stream, HelloMessage hello)
    {
        _socket = socket;
        _stream = stream;

        DeviceId = hello.DeviceId;
        DeviceName = string.IsNullOrWhiteSpace(hello.DeviceName) ? hello.DeviceId : hello.DeviceName;
        Transport = hello.Transport;
        ScreenWidth = hello.ScreenWidth;
        ScreenHeight = hello.ScreenHeight;
        DensityDpi = hello.DensityDpi;
        AppVersion = hello.AppVersion;
        KnownScreens = hello.KnownScreens ?? [];

        _outbound = Channel.CreateBounded<Frame>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        _writeTask = Task.Run(WriteLoopAsync);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public string DeviceId { get; }
    public string DeviceName { get; }
    public string Transport { get; }
    public string AppVersion { get; }
    public IReadOnlyList<ScreenRevision> KnownScreens { get; }
    public int ScreenWidth { get; private set; }
    public int ScreenHeight { get; private set; }
    public int DensityDpi { get; private set; }
    public DateTime LastSeenUtc => new(Interlocked.Read(ref _lastSeenTicks), DateTimeKind.Utc);
    public bool IsClosed => _cts.IsCancellationRequested;

    public static async Task<SurfaceSession> CreateAsync(
        Socket socket,
        SurfaceServerOptions options,
        CancellationToken cancellationToken)
    {
        socket.NoDelay = true;
        var stream = new NetworkStream(socket, ownsSocket: false);

        try
        {
            Frame? frame = await FrameCodec.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
            if (frame is null)
                throw new SurfaceHandshakeException("no_hello", "Connection closed before Hello.");

            if (frame.Value.Type != FrameType.Hello)
            {
                await SendErrorAsync(stream, "expected_hello", "The first frame must be Hello.", cancellationToken)
                    .ConfigureAwait(false);
                throw new SurfaceHandshakeException("expected_hello", "The first frame must be Hello.");
            }

            HelloMessage? hello = SurfaceJson.Deserialize<HelloMessage>(frame.Value.Payload);
            if (hello is null || string.IsNullOrWhiteSpace(hello.DeviceId))
            {
                await SendErrorAsync(stream, "malformed", "Hello is missing deviceId.", cancellationToken)
                    .ConfigureAwait(false);
                throw new SurfaceHandshakeException("malformed", "Hello is missing deviceId.");
            }

            if (hello.Protocol != 1)
            {
                await SendErrorAsync(stream, "protocol_mismatch", $"Unsupported protocol {hello.Protocol}.", cancellationToken)
                    .ConfigureAwait(false);
                throw new SurfaceHandshakeException("protocol_mismatch", $"Unsupported protocol {hello.Protocol}.");
            }

            if (!string.IsNullOrEmpty(options.AccessCode) &&
                !string.Equals(hello.AccessCode, options.AccessCode, StringComparison.Ordinal))
            {
                await SendErrorAsync(stream, "bad_access_code", "The access code is incorrect.", cancellationToken)
                    .ConfigureAwait(false);
                throw new SurfaceHandshakeException("bad_access_code", "The access code is incorrect.");
            }

            return new SurfaceSession(socket, stream, hello);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public ValueTask<Frame?> ReadFrameAsync(CancellationToken cancellationToken) =>
        FrameCodec.ReadAsync(_stream, cancellationToken);

    public ValueTask SendAsync(FrameType type, ReadOnlyMemory<byte> payload)
    {
        if (_cts.IsCancellationRequested)
            return ValueTask.CompletedTask;

        try
        {
            return _outbound.Writer.WriteAsync(new Frame(type, payload.ToArray()), _cts.Token);
        }
        catch (ObjectDisposedException)
        {
            return ValueTask.CompletedTask;
        }
    }

    public void SetScreen(ScreenDefinition screen)
    {
        lock (_screenLock)
        {
            _currentScreen = screen;
        }
    }

    public ValueTask SendScreenAsync(ScreenDefinition screen)
    {
        SetScreen(screen);

        var message = new ScreenSetMessage
        {
            ScreenId = screen.Id,
            Revision = screen.Revision,
            Definition = screen,
        };

        return SendAsync(FrameType.ScreenSet, SurfaceJson.Serialize(message));
    }

    public ScreenDefinition? GetScreen()
    {
        lock (_screenLock)
        {
            return _currentScreen;
        }
    }

    public void Touch() => Interlocked.Exchange(ref _lastSeenTicks, DateTime.UtcNow.Ticks);

    public void UpdateScreenSize(int width, int height, int densityDpi)
    {
        ScreenWidth = width;
        ScreenHeight = height;
        DensityDpi = densityDpi;
    }

    public RegionDefinition? CaptureRegion(byte pointerId, double x, double y)
    {
        RegionDefinition? region = GetScreen()?.HitTest(x, y);
        if (region is not null)
            _capturedRegions[pointerId] = region;
        return region;
    }

    public RegionDefinition? ReleaseRegion(byte pointerId) =>
        _capturedRegions.Remove(pointerId, out RegionDefinition? region) ? region : null;

    public RegionDefinition? PeekRegion(byte pointerId) =>
        _capturedRegions.TryGetValue(pointerId, out RegionDefinition? region) ? region : null;

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (Frame frame in _outbound.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                await FrameCodec.WriteAsync(_stream, frame.Type, frame.Payload, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            Close();
        }
    }

    public void Close()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Close();
        _outbound.Writer.TryComplete();

        try
        {
            await _writeTask.ConfigureAwait(false);
        }
        catch
        {
        }

        _stream.Dispose();
        _socket.Dispose();
        _cts.Dispose();
    }

    private static async Task SendErrorAsync(
        Stream stream,
        string code,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            byte[] payload = SurfaceJson.Serialize(new ErrorMessage { Code = code, Message = message });
            await FrameCodec.WriteAsync(stream, FrameType.Error, payload, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
        }
    }
}

public sealed class SurfaceHandshakeException : Exception
{
    public SurfaceHandshakeException(string code, string message) : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
