namespace PoorMansPedal.Host;

public sealed class TouchpadSettings
{
    public bool Multitouch { get; set; }
    public bool MidiEnabled { get; set; }
    public bool InvertX { get; set; }
    public bool InvertY { get; set; } = true;
    public int DragIntervalMs { get; set; } = 15;
    public TouchpadEventMapping Onset { get; set; } = new();
    public TouchpadEventMapping Drag { get; set; } = new();
    public TouchpadEventMapping Release { get; set; } = new();
}

public sealed class TouchpadEventMapping
{
    public bool Enabled { get; set; }
    public string Position { get; set; } = "current";
    public int Channel { get; set; } = 1;
    public int? XController { get; set; }
    public int? YController { get; set; }
    public int? FixedController { get; set; }
    public int FixedValue { get; set; }
    public string NoteMessage { get; set; } = "none";
    public string NoteSource { get; set; } = "fixed";
    public int Note { get; set; } = 60;
    public string VelocitySource { get; set; } = "fixed";
    public int Velocity { get; set; } = 100;

    public bool IsValid() =>
        Position is "origin" or "current" && Channel is >= 1 and <= 16 &&
        XController is null or >= 0 and <= 127 &&
        YController is null or >= 0 and <= 127 &&
        FixedController is null or >= 0 and <= 127 &&
        FixedValue is >= 0 and <= 127 &&
        NoteMessage is "none" or "on" or "off" &&
        NoteSource is "fixed" or "x" or "y" && Note is >= 0 and <= 127 &&
        VelocitySource is "fixed" or "x" or "y" && Velocity is >= 1 and <= 127;
}
