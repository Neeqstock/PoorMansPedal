using PoorMansPedal.Surface.Core.Protocol;

namespace PoorMansPedal.Desktop;

internal sealed class TouchFeedback
{
    private readonly Dictionary<(Guid Session, byte Pointer), string> _pressed = new();

    public void Handle(Guid session, byte pointer, string region, TouchAction action)
    {
        var key = (session, pointer);
        if (action == TouchAction.Down)
            _pressed[key] = region;
        else if (action is TouchAction.Up or TouchAction.Cancel)
            _pressed.Remove(key);
    }

    public void Disconnect(Guid session)
    {
        foreach (var key in _pressed.Keys.Where(key => key.Session == session).ToArray())
            _pressed.Remove(key);
    }

    public HashSet<string> Snapshot() => new(_pressed.Values, StringComparer.Ordinal);
}
