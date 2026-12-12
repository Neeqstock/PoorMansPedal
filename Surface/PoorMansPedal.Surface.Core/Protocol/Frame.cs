namespace PoorMansPedal.Surface.Core.Protocol;

/// <summary>
/// A decoded protocol frame. The payload is owned by the frame.
/// </summary>
public readonly record struct Frame(FrameType Type, byte[] Payload);
