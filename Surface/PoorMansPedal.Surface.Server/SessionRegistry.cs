using System.Collections.Concurrent;

namespace PoorMansPedal.Surface.Server;

public sealed class SessionRegistry
{
    private readonly ConcurrentDictionary<Guid, SurfaceSession> _sessions = new();

    public IReadOnlyCollection<SurfaceSession> All => _sessions.Values.ToArray();

    public void Add(SurfaceSession session) => _sessions[session.Id] = session;

    public bool Remove(SurfaceSession session) => _sessions.TryRemove(session.Id, out _);

    public SurfaceSession? Get(Guid id) =>
        _sessions.TryGetValue(id, out SurfaceSession? session) ? session : null;

    public SurfaceSession? FindByDeviceId(string deviceId) =>
        _sessions.Values.FirstOrDefault(s => string.Equals(s.DeviceId, deviceId, StringComparison.Ordinal));
}
