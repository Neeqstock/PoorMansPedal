namespace PoorMansPedal.Surface.Core.Protocol;

/// <summary>
/// Frame types carried by the surface TCP stream. Values are part of the wire protocol.
/// </summary>
public enum FrameType : byte
{
    Hello = 0x01,
    Welcome = 0x02,
    ScreenSet = 0x03,
    ScreenClear = 0x04,
    ScreenAck = 0x05,
    Touch = 0x10,
    Ping = 0x20,
    Pong = 0x21,
    Resize = 0x30,
    ClientSettings = 0x31,
    Haptic = 0x40,
    Error = 0x7F,
}
