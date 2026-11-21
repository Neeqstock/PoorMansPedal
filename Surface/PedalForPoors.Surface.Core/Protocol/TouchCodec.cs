using System.Buffers.Binary;

namespace PedalForPoors.Surface.Core.Protocol;

public enum TouchAction : byte
{
    Down = 0,
    Move = 1,
    Up = 2,
    Cancel = 3,
}

[Flags]
public enum TouchFlags : byte
{
    None = 0,
    PressureValid = 1,
    Historical = 2,
    Predicted = 4,
}

public readonly record struct TouchSample(
    TouchAction Action,
    byte PointerId,
    TouchFlags Flags,
    ushort X,
    ushort Y,
    byte Pressure,
    uint TimestampMs)
{
    public double NormalizedX => X / 65535.0;
    public double NormalizedY => Y / 65535.0;
}

/// <summary>
/// Binary touch batch codec.
/// Payload: [u16 count] followed by count * 12-byte samples.
/// Sample: [u8 action][u8 pointerId][u8 flags][u16 x][u16 y][u8 pressure][u32 timestampMs].
/// </summary>
public static class TouchCodec
{
    public const int SampleSize = 12;
    private const int HeaderSize = 2;

    public static byte[] Encode(IReadOnlyList<TouchSample> samples)
    {
        byte[] payload = new byte[HeaderSize + samples.Count * SampleSize];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)samples.Count);

        int offset = HeaderSize;
        foreach (TouchSample sample in samples)
        {
            payload[offset++] = (byte)sample.Action;
            payload[offset++] = sample.PointerId;
            payload[offset++] = (byte)sample.Flags;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(offset, 2), sample.X);
            offset += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(offset, 2), sample.Y);
            offset += 2;
            payload[offset++] = sample.Pressure;
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(offset, 4), sample.TimestampMs);
            offset += 4;
        }

        return payload;
    }

    public static bool TryDecode(ReadOnlySpan<byte> payload, out TouchSample[] samples)
    {
        samples = [];

        if (payload.Length < HeaderSize)
            return false;

        int count = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        if (payload.Length != HeaderSize + count * SampleSize)
            return false;

        TouchSample[] result = new TouchSample[count];
        int offset = HeaderSize;

        for (int i = 0; i < count; i++)
        {
            var action = (TouchAction)payload[offset++];
            byte pointerId = payload[offset++];
            var flags = (TouchFlags)payload[offset++];

            ushort x = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(offset, 2));
            offset += 2;
            ushort y = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(offset, 2));
            offset += 2;

            byte pressure = payload[offset++];
            uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(offset, 4));
            offset += 4;

            result[i] = new TouchSample(action, pointerId, flags, x, y, pressure, timestamp);
        }

        samples = result;
        return true;
    }

    public static byte[] EncodePing(uint timestampMs)
    {
        byte[] payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, timestampMs);
        return payload;
    }

    public static bool TryDecodePing(ReadOnlySpan<byte> payload, out uint timestampMs)
    {
        if (payload.Length != 4)
        {
            timestampMs = 0;
            return false;
        }

        timestampMs = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        return true;
    }
}
