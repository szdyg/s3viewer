using Amazon.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace S3Viewer.Services;

public sealed class AwsConstantClassConverter : JsonConverter
{
    public override bool CanConvert(Type objectType) => typeof(ConstantClass).IsAssignableFrom(objectType);

    public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null) return null;
        var value = reader.TokenType == JsonToken.String
            ? reader.Value?.ToString()
            : JObject.Load(reader).Value<string>("Value");
        return value is null ? null : Activator.CreateInstance(objectType, value);
    }

    public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) =>
        writer.WriteValue((value as ConstantClass)?.Value);
}
