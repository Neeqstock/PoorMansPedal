using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoorMansPedal.Surface.Core.Protocol;

/// <summary>
/// Shared JSON settings for control messages. Touch data is binary and never goes through here.
/// </summary>
public static class SurfaceJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static T? Deserialize<T>(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize<T>(utf8Json, Options);
}
