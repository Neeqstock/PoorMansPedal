using System.Text.Json;
using System.Text.Json.Serialization;

namespace PoorMansPedal.Surface.Core.Screens;

/// <summary>
/// A rectangle in normalized 0..1 screen coordinates, serialized as [x, y, w, h].
/// </summary>
[JsonConverter(typeof(NormalizedRectJsonConverter))]
public readonly record struct NormalizedRect(double X, double Y, double Width, double Height)
{
    public bool Contains(double x, double y) =>
        x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

public sealed class NormalizedRectJsonConverter : JsonConverter<NormalizedRect>
{
    public override NormalizedRect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected an array [x, y, w, h].");

        Span<double> values = stackalloc double[4];
        int count = 0;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
                break;
            if (reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected a number in [x, y, w, h].");
            if (count >= 4)
                throw new JsonException("Expected exactly four numbers in [x, y, w, h].");

            values[count++] = reader.GetDouble();
        }

        if (count != 4)
            throw new JsonException("Expected exactly four numbers in [x, y, w, h].");

        return new NormalizedRect(values[0], values[1], values[2], values[3]);
    }

    public override void Write(Utf8JsonWriter writer, NormalizedRect value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Width);
        writer.WriteNumberValue(value.Height);
        writer.WriteEndArray();
    }
}
