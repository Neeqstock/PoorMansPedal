using System.Diagnostics;

namespace PedalForPoors.Surface.Server;

/// <summary>
/// Keeps "adb reverse tcp:PORT tcp:PORT" applied to every attached, authorized device.
/// The phone then reaches the PC at 127.0.0.1:PORT over the USB cable.
/// </summary>
public sealed class AdbTunnelService : IDisposable
{
    private readonly SurfaceServerOptions _options;
    private readonly Action<string>? _log;
    private static readonly TimeSpan VerifyInterval = TimeSpan.FromSeconds(15);

    private readonly Dictionary<string, DateTime> _applied = new(StringComparer.Ordinal);
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public AdbTunnelService(SurfaceServerOptions options, Action<string>? log)
    {
        _options = options;
        _log = log;
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await ScanAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log?.Invoke($"adb tunnel: {ex.Message}");
            }

            try
            {
                await Task.Delay(_options.AdbPollIntervalMs, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        string? output = await RunAsync(_options.AdbPath, "devices -l", cancellationToken).ConfigureAwait(false);
        if (output is null)
            return;

        var present = new HashSet<string>(StringComparer.Ordinal);

        foreach (string rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith("List of devices", StringComparison.Ordinal) ||
                line.StartsWith("*", StringComparison.Ordinal))
            {
                continue;
            }

            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[1] != "device")
                continue;

            string serial = parts[0];
            present.Add(serial);

            bool known = _applied.TryGetValue(serial, out DateTime verifiedUtc);
            if (known && DateTime.UtcNow - verifiedUtc < VerifyInterval)
                continue;

            // adb reverse mappings vanish when the cable or adb server restarts,
            // so re-check the mapping periodically instead of trusting the cache.
            if (known && await IsMappedAsync(serial, cancellationToken).ConfigureAwait(false))
            {
                _applied[serial] = DateTime.UtcNow;
                continue;
            }

            string? result = await RunAsync(
                _options.AdbPath,
                $"-s {serial} reverse tcp:{_options.Port} tcp:{_options.Port}",
                cancellationToken).ConfigureAwait(false);

            if (result is not null)
            {
                _applied[serial] = DateTime.UtcNow;
                _log?.Invoke($"adb reverse ready for {serial}");
            }
        }

        foreach (string serial in _applied.Keys.Where(s => !present.Contains(s)).ToArray())
            _applied.Remove(serial);
    }

    private async Task<bool> IsMappedAsync(string serial, CancellationToken cancellationToken)
    {
        string? output = await RunAsync(
            _options.AdbPath,
            $"-s {serial} reverse --list",
            cancellationToken).ConfigureAwait(false);

        return output is not null &&
               output.Contains($"tcp:{_options.Port}", StringComparison.Ordinal);
    }

    private async Task RemoveAllAsync()
    {
        foreach (string serial in _applied.Keys.ToArray())
        {
            try
            {
                await RunAsync(
                    _options.AdbPath,
                    $"-s {serial} reverse --remove tcp:{_options.Port}",
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _applied.Clear();
    }

    private static async Task<string?> RunAsync(string fileName, string arguments, CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using Process? process = Process.Start(startInfo);
            if (process is null)
                return null;

            string stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            return process.ExitCode == 0 ? stdout : null;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();

        try
        {
            _loop?.Wait(2000);
        }
        catch
        {
        }

        RemoveAllAsync().GetAwaiter().GetResult();
        _cts?.Dispose();
    }
}
