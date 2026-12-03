using Amazon.S3.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace S3Viewer.Services;

public sealed class AwsFilterPredicateConverter : JsonConverter
{
    private static readonly HashSet<Type> SupportedTypes =
    [
        typeof(IntelligentTieringFilterPredicate),
        typeof(InventoryFilterPredicate),
        typeof(MetricsFilterPredicate),
        typeof(AnalyticsFilterPredicate)
    ];

    public override bool CanWrite => false;
    public override bool CanConvert(Type objectType) => SupportedTypes.Contains(objectType);

    public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
    {
        var token = JObject.Load(reader);
        if (token["Operands"] is JArray operands)
        {
            var listType = typeof(List<>).MakeGenericType(objectType);
            var values = operands.ToObject(listType, serializer);
            return Activator.CreateInstance(ConcreteType(objectType, "AndOperator"), values)!;
        }
        if (token["Tag"] is { } tag)
            return Activator.CreateInstance(ConcreteType(objectType, "TagPredicate"), tag.ToObject<Tag>(serializer))!;
        if (objectType == typeof(MetricsFilterPredicate) && token["AccessPointArn"]?.Value<string>() is { } accessPointArn)
            return new MetricsAccessPointArnPredicate(accessPointArn);
        if (token["Prefix"]?.Value<string>() is { } prefix)
            return Activator.CreateInstance(ConcreteType(objectType, "PrefixPredicate"), prefix)!;
        throw new JsonSerializationException($"Unsupported {objectType.Name} definition.");
    }

    public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer) =>
        throw new NotSupportedException();

    private static Type ConcreteType(Type baseType, string suffix) =>
        baseType.Assembly.GetType($"{baseType.Namespace}.{baseType.Name.Replace("FilterPredicate", suffix, StringComparison.Ordinal)}")
        ?? throw new JsonSerializationException($"Cannot resolve the {suffix} for {baseType.Name}.");
}
