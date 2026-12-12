using PoorMansPedal.Surface.Core.Protocol;
using PoorMansPedal.Surface.Core.Screens;

namespace PoorMansPedal.Surface.Server;

public sealed class SurfaceRegionEventArgs : EventArgs
{
    public SurfaceRegionEventArgs(
        SurfaceSession session,
        ScreenDefinition screen,
        RegionDefinition region,
        TouchSample sample,
        double dispatchMicroseconds)
    {
        Session = session;
        Screen = screen;
        Region = region;
        Sample = sample;
        DispatchMicroseconds = dispatchMicroseconds;
    }

    public SurfaceSession Session { get; }
    public ScreenDefinition Screen { get; }
    public RegionDefinition Region { get; }
    public TouchSample Sample { get; }

    /// <summary>
    /// PC-side decode + hit-test time for this sample, measured before the event is raised.
    /// </summary>
    public double DispatchMicroseconds { get; }
}
