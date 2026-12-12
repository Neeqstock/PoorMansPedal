using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Host;

public sealed class PreviewInput
{
    private readonly ActionResolver _actions;
    private readonly Dictionary<byte, RegionDefinition> _captured = new();

    public PreviewInput(ActionResolver actions) => _actions = actions;

    public Guid SessionId { get; } = Guid.NewGuid();
    public event Action<string, TouchSample>? RegionTouched;

    public void Handle(ScreenDefinition screen, TouchSample sample)
    {
        _actions.HandleTouch(SessionId, screen, sample);
        RegionDefinition? region = sample.Action switch
        {
            TouchAction.Down => screen.HitTest(sample.NormalizedX, sample.NormalizedY),
            _ => _captured.GetValueOrDefault(sample.PointerId),
        };
        if (region is null)
            return;

        if (sample.Action == TouchAction.Down)
            _captured[sample.PointerId] = region;
        if (sample.Action is TouchAction.Up or TouchAction.Cancel)
            _captured.Remove(sample.PointerId);
        _actions.Handle(SessionId, region, sample);
        RegionTouched?.Invoke(region.Id, sample);
    }

    public void Cancel()
    {
        _actions.ReleaseSession(SessionId);
        _captured.Clear();
    }
}
