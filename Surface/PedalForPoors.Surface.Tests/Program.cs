using System.Net;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using PedalForPoors.Daemon;
using PedalForPoors.Host;
using PedalForPoors.Surface.Core.Protocol;
using PedalForPoors.Surface.Core.Screens;
using PedalForPoors.Surface.Server;

await SharedNoteAcrossPhones();
await SharedNoteAcrossPointers();
await DisconnectReleasesOnlyItsNotes();
await ReconnectAndCancel();
await TimeoutReleasesNote();
await ShutdownReleasesNote();
await DashboardUpdatesPhones();
ScreenTextureCompatibility();
Console.WriteLine("All MIDI lifecycle tests passed.");

static void ScreenTextureCompatibility()
{
    const string legacy = """{"id":"custom","rev":1,"background":"#123456","regions":[]}""";
    var screen = JsonSerializer.Deserialize<ScreenDefinition>(legacy, SurfaceJson.Options)
        ?? throw new InvalidOperationException("Could not read legacy screen.");
    using var serialized = JsonDocument.Parse(SurfaceJson.Serialize(screen));
    if (screen.BackgroundTexture is not null ||
        serialized.RootElement.TryGetProperty("backgroundTexture", out _) ||
        screen.Background != "#123456")
        throw new InvalidOperationException("Legacy screen changed when reading or writing it.");
}

static async Task SharedNoteAcrossPhones()
{
    await using var test = new TestServer();
    using var first = await test.Connect("first");
    using var second = await test.Connect("second");
    await test.Touch(first, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(second, TouchAction.Down, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(first, TouchAction.Up, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(second, TouchAction.Up, 0, 1000);
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task SharedNoteAcrossPointers()
{
    await using var test = new TestServer();
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(phone, TouchAction.Down, 1, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Cancel, 0, 1000);
    test.ExpectNoMidi();
    await test.Touch(phone, TouchAction.Up, 1, 1000);
    await test.ExpectMidi("off 1 60");
}

static async Task DisconnectReleasesOnlyItsNotes()
{
    await using var test = new TestServer();
    using var first = await test.Connect("first");
    using var second = await test.Connect("second");
    await test.Touch(first, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(first, TouchAction.Down, 1, 60000);
    await test.ExpectMidi("on 2 65 100");
    await test.Touch(second, TouchAction.Down, 0, 1000);
    test.ExpectNoMidi();
    first.Dispose();
    await test.ExpectDisconnect("first");
    await test.ExpectMidi("off 2 65");
    test.ExpectNoMidi();
    await test.Touch(second, TouchAction.Cancel, 0, 1000);
    await test.ExpectMidi("off 1 60");
}

static async Task ReconnectAndCancel()
{
    await using var test = new TestServer();
    using var original = await test.Connect("phone");
    await test.Touch(original, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    using var replacement = await test.Connect("phone");
    await test.ExpectDisconnect("phone");
    await test.ExpectMidi("off 1 60");
    await test.Touch(replacement, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.Touch(replacement, TouchAction.Cancel, 0, 1000);
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task TimeoutReleasesNote()
{
    await using var test = new TestServer(livenessTimeoutMs: 200);
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.ExpectDisconnect("phone");
    await test.ExpectMidi("off 1 60");
}

static async Task ShutdownReleasesNote()
{
    var test = new TestServer();
    using var phone = await test.Connect("phone");
    await test.Touch(phone, TouchAction.Down, 0, 1000);
    await test.ExpectMidi("on 1 60 100");
    await test.DisposeAsync();
    await test.ExpectMidi("off 1 60");
    test.ExpectNoMidi();
}

static async Task DashboardUpdatesPhones()
{
    string directory = Path.Combine(Path.GetTempPath(), $"pfp-dashboard-test-{Guid.NewGuid():N}");
    Directory.CreateDirectory(directory);
    string profilePath = Path.Combine(directory, "profile.json");
    try
    {
        await using var test = new TestServer();
        using var first = await test.Connect("first");
        using var second = await test.Connect("second");
        await test.Touch(first, TouchAction.Down, 1, 1000);
        await test.ExpectMidi("on 1 60 100");
        int port = TestServer.FreePort();
        const string accessCode = "test-code-123";
        await using var web = await WebDashboard.StartAsync(port, test.Controls(profilePath), accessCode);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        JsonElement state = await http.GetFromJsonAsync<JsonElement>("/api/state");
        if (state.GetProperty("accessCode").GetString() != accessCode)
            throw new InvalidOperationException("Dashboard did not expose the active access code.");
        var update = new ControlsUpdate("two",
        [
            new("kick", "Ctrl+J", "tap"),
            new("snare", "K", "hold"),
            new("hat", "L", "tap"),
            new("clap", "P", "tap"),
        ]);
        using var denied = await http.PostAsJsonAsync("/api/controls", update);
        if (denied.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Cross-origin protection did not reject missing Origin.");
        using var hostile = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(update) };
        hostile.Headers.Add("Origin", "http://attacker.invalid");
        using var rejected = await http.SendAsync(hostile);
        if (rejected.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Cross-origin protection did not reject a hostile Origin.");
        using var badHost = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        badHost.Headers.Host = $"attacker.invalid:{port}";
        using var hostResult = await http.SendAsync(badHost);
        if (hostResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Host validation did not reject an untrusted hostname.");
        using var hostileState = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        hostileState.Headers.Add("Origin", "http://attacker.invalid");
        using var hostileStateResult = await http.SendAsync(hostileState);
        if (hostileStateResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("State must reject a cross-origin request.");
        using var crossSiteState = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        crossSiteState.Headers.Add("Sec-Fetch-Site", "cross-site");
        using var crossSiteResult = await http.SendAsync(crossSiteState);
        if (crossSiteResult.StatusCode != HttpStatusCode.Forbidden)
            throw new InvalidOperationException("State must reject cross-site navigation.");
        var invalid = update with
        {
            Regions =
            [
                new("kick", "UnknownKey", "tap"),
                new("snare", "K", "hold"),
                new("hat", "L", "tap"),
                new("clap", "P", "tap"),
            ],
        };
        using var invalidRequest = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(invalid) };
        invalidRequest.Headers.Add("Origin", $"http://127.0.0.1:{port}");
        using var invalidResult = await http.SendAsync(invalidRequest);
        if (invalidResult.StatusCode != HttpStatusCode.BadRequest || File.Exists(profilePath))
            throw new InvalidOperationException("Invalid shortcuts must be rejected without saving.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/controls") { Content = JsonContent.Create(update) };
        request.Headers.Add("Origin", $"http://127.0.0.1:{port}");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        JsonElement updatedState = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (updatedState.GetProperty("accessCode").GetString() != accessCode)
            throw new InvalidOperationException("Updated state lost the active access code.");

        foreach (TcpClient client in new[] { first, second })
        {
            ScreenSetMessage screen = await TestServer.ReadScreen(client);
            if (screen.Definition.Regions.Count != 2 || screen.Definition.Regions[0].Label != "Ctrl+J")
                throw new InvalidOperationException("Updated screen was not delivered to both phones.");
            if (screen.Definition.BackgroundTexture != "wood" ||
                screen.Definition.Regions.Any(region => region.Shape != "rect" || region.Color != "#0A0A0A"))
                throw new InvalidOperationException("Built-in screen did not carry the wood-and-dark-pad style.");
        }
        await test.Touch(first, TouchAction.Up, 1, 5000);
        await test.ExpectMidi("off 1 60");
        await test.Touch(first, TouchAction.Down, 0, 5000);
        await test.ExpectKeyboard("tap Ctrl+J");
        await test.Touch(second, TouchAction.Down, 0, 50000);
        await test.ExpectKeyboard("down K");
        await test.Touch(second, TouchAction.Up, 0, 50000);
        await test.ExpectKeyboard("up K");
        KeyboardProfile saved = KeyboardProfileLoader.Load(profilePath);
        if (saved.SurfaceLayout != "two" || saved.Regions["kick"].Shortcut != "Ctrl+J" || saved.SurfaceRevision != 2)
            throw new InvalidOperationException("Updated surface was not persisted.");
        ScreenDefinition restored = test.Controls(profilePath, saved).CreateScreen(saved);
        if (restored.Regions.Count != 2 || restored.Regions[0].Label != "Ctrl+J")
            throw new InvalidOperationException("Saved surface was not restored.");
    }
    finally
    {
        if (File.Exists(profilePath))
            File.Delete(profilePath);
        Directory.Delete(directory);
    }
}

sealed class TestServer : IAsyncDisposable
{
    private readonly SurfaceHost _host;
    private readonly ActionResolver _actions;
    private readonly RecordingMidi _midi = new();
    private readonly RecordingKeyboard _keyboard = new();
    private readonly Channel<string> _disconnects = Channel.CreateUnbounded<string>();
    private readonly int _port;

    public TestServer(int livenessTimeoutMs = 5000)
    {
        _port = FreePort();
        _actions = new ActionResolver(new KeyboardProfile(), _keyboard, _midi);
        _host = new SurfaceHost(new SurfaceServerOptions
        {
            Port = _port,
            EnableDiscovery = false,
            EnableAdbTunnel = false,
            LivenessTimeoutMs = livenessTimeoutMs,
        }, message => Console.WriteLine(message));
        _host.Screen = new ScreenDefinition
        {
            Id = "test",
            Revision = 1,
            Regions =
            [
                new RegionDefinition
                {
                    Id = "first",
                    Rect = new NormalizedRect(0, 0, 0.5, 1),
                    Action = new ActionDefinition { Type = "midi", Note = 60, Channel = 1 },
                },
                new RegionDefinition
                {
                    Id = "second",
                    Rect = new NormalizedRect(0.5, 0, 0.5, 1),
                    Action = new ActionDefinition { Type = "midi", Note = 65, Channel = 2 },
                },
            ],
        };
        _host.RegionTouched += _actions.Handle;
        _host.SessionDisconnected += session =>
        {
            _actions.ReleaseSession(session);
            _disconnects.Writer.TryWrite(session.DeviceId);
        };
        _host.Start();
    }

    public static int FreePort()
    {
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        int port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        return port;
    }

    public SurfaceControls Controls(string profilePath, KeyboardProfile? profile = null) =>
        new(_host, _actions, profile ?? KeyboardProfileLoader.Default(), profilePath, customScreen: false);

    public async Task<TcpClient> Connect(string deviceId)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _port);
        NetworkStream stream = client.GetStream();
        await FrameCodec.WriteAsync(stream, FrameType.Hello, SurfaceJson.Serialize(new HelloMessage { DeviceId = deviceId }));
        await ReadFrame(stream, FrameType.Welcome);
        await ReadFrame(stream, FrameType.ScreenSet);
        return client;
    }

    public async Task Touch(TcpClient client, TouchAction action, byte pointer, ushort x)
    {
        NetworkStream stream = client.GetStream();
        var sample = new TouchSample(action, pointer, TouchFlags.None, x, 30000, 0, 0);
        await FrameCodec.WriteAsync(stream, FrameType.Touch, TouchCodec.Encode([sample]));
        await FrameCodec.WriteAsync(stream, FrameType.Ping, TouchCodec.EncodePing(1));
        await ReadFrame(stream, FrameType.Pong);
    }

    public async Task ExpectMidi(string expected)
    {
        string actual = await _midi.Events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != expected)
            throw new InvalidOperationException($"Expected MIDI '{expected}', got '{actual}'.");
    }

    public async Task ExpectKeyboard(string expected)
    {
        string actual = await _keyboard.Events.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != expected)
            throw new InvalidOperationException($"Expected keyboard '{expected}', got '{actual}'.");
    }

    public static async Task<ScreenSetMessage> ReadScreen(TcpClient client)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Frame? frame = await FrameCodec.ReadAsync(client.GetStream(), timeout.Token);
        if (frame?.Type != FrameType.ScreenSet)
            throw new InvalidOperationException($"Expected ScreenSet, got {frame?.Type}.");
        return SurfaceJson.Deserialize<ScreenSetMessage>(frame.Value.Payload)
            ?? throw new InvalidOperationException("Invalid ScreenSet.");
    }

    public void ExpectNoMidi()
    {
        if (_midi.Events.Reader.TryRead(out string? actual))
            throw new InvalidOperationException($"Unexpected MIDI: {actual}");
    }

    public async Task ExpectDisconnect(string deviceId)
    {
        string actual = await _disconnects.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        if (actual != deviceId)
            throw new InvalidOperationException($"Expected disconnect '{deviceId}', got '{actual}'.");
    }

    private static async Task ReadFrame(NetworkStream stream, FrameType expected)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Frame? frame = await FrameCodec.ReadAsync(stream, timeout.Token);
        if (frame?.Type != expected)
            throw new InvalidOperationException($"Expected {expected}, got {frame?.Type}.");
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        _actions.Dispose();
    }
}

sealed class RecordingKeyboard : IKeyboardBackend
{
    public Channel<string> Events { get; } = Channel.CreateUnbounded<string>();
    public string Description => "recording";
    public bool IsAvailable => true;
    public void SendShortcut(string shortcut) => Events.Writer.TryWrite($"tap {shortcut}");
    public void ShortcutDown(string shortcut) => Events.Writer.TryWrite($"down {shortcut}");
    public void ShortcutUp(string shortcut) => Events.Writer.TryWrite($"up {shortcut}");
    public void ReleaseAll() { }
    public void Dispose() { }
}

sealed class RecordingMidi : IMidiBackend
{
    public Channel<string> Events { get; } = Channel.CreateUnbounded<string>();
    public string Description => "recording";
    public bool IsAvailable => true;
    public void NoteOn(int channel, int note, int velocity) => Events.Writer.TryWrite($"on {channel} {note} {velocity}");
    public void NoteOff(int channel, int note) => Events.Writer.TryWrite($"off {channel} {note}");
    public void AllNotesOff() { }
    public void Dispose() { }
}
