using System.Buffers;
using System.Buffers.Binary;

namespace PoorMansPedal.Surface.Core.Protocol;

/// <summary>
/// Length-prefixed framing for the surface TCP stream.
/// Wire format: [u32 payloadLength LE][u8 type][payload].
/// </summary>
public static class FrameCodec
{
    public const int MaxPayloadLength = 1024 * 1024;
    private const int HeaderLength = 5;

    public static async ValueTask WriteAsync(
        Stream stream,
        FrameType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (payload.Length > MaxPayloadLength)
            throw new ArgumentOutOfRangeException(nameof(payload), $"Frame payload exceeds {MaxPayloadLength} bytes.");

        int totalLength = HeaderLength + payload.Length;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(totalLength);
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, 4), payload.Length);
            buffer[4] = (byte)type;
            payload.Span.CopyTo(buffer.AsSpan(HeaderLength));

            await stream.WriteAsync(buffer.AsMemory(0, totalLength), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static async ValueTask<Frame?> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        byte[] header = ArrayPool<byte>.Shared.Rent(HeaderLength);
        try
        {
            int headerRead = await ReadUpToAsync(stream, header.AsMemory(0, HeaderLength), cancellationToken).ConfigureAwait(false);
            if (headerRead == 0)
                return null;
            if (headerRead < HeaderLength)
                throw new EndOfStreamException("Truncated frame header.");

            int payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            if (payloadLength < 0 || payloadLength > MaxPayloadLength)
                throw new InvalidDataException($"Invalid frame payload length: {payloadLength}.");

            var type = (FrameType)header[4];
            byte[] payload = payloadLength == 0 ? [] : new byte[payloadLength];
            if (payloadLength > 0)
                await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);

            return new Frame(type, payload);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }
    }

    private static async ValueTask<int> ReadUpToAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
        }

        return total;
    }
}
