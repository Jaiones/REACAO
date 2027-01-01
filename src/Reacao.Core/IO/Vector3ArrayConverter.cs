using System.Text.Json;
using System.Text.Json.Serialization;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>Vetor como [x, y, z] no arquivo, como os contornos dos panos.</summary>
public sealed class Vector3ArrayConverter : JsonConverter<Vector3>
{
    public override Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var v = JsonSerializer.Deserialize<double[]>(ref reader, options);
        return v is { Length: 3 } ? new Vector3(v[0], v[1], v[2]) : throw new JsonException("vetor precisa de três números [x, y, z]");
    }

    public override void Write(Utf8JsonWriter writer, Vector3 value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteEndArray();
    }
}
