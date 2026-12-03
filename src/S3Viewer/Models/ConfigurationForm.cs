using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using S3Viewer.Services;

namespace S3Viewer.Models;

public enum ConfigurationFieldKind
{
    Text,
    Multiline,
    Boolean,
    ObjectBoolean,
    Choice,
    Integer,
    TextList,
    Principal
}

public sealed record ConfigurationOption(string Value, string Label);

public sealed record ConfigurationFieldSchema(
    string Path,
    string Label,
    string Hint = "",
    ConfigurationFieldKind Kind = ConfigurationFieldKind.Text,
    bool Required = false,
    string DefaultValue = "",
    int Minimum = 0,
    IReadOnlyList<ConfigurationOption>? Options = null,
    string RequiredWhenPath = "",
    string RequiredWhenValue = "",
    string PresencePath = "",
    bool EmptyUsesDefault = false);

public sealed record ConfigurationGroupSchema(
    string Title,
    string Description,
    string ItemPath,
    string ItemTitle,
    string TitleFieldPath,
    IReadOnlyList<ConfigurationFieldSchema> Fields,
    int MinimumItems = 0);

public sealed record ConfigurationFormSchema(
    IReadOnlyList<ConfigurationFieldSchema> Fields,
    IReadOnlyList<ConfigurationGroupSchema> Groups,
    bool EmbeddedPolicy = false,
    bool DeleteWhenDisabled = false);

public sealed partial class ConfigurationField : ObservableObject
{
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isEnabled = true;
    [ObservableProperty] private ConfigurationOption? _selectedOption;
    private JToken? _loadedPrincipal;
    private string? _loadedPrincipalText;

    public ConfigurationField(ConfigurationFieldSchema schema)
    {
        Schema = schema;
        Value = schema.DefaultValue;
        IsChecked = string.Equals(schema.DefaultValue, "true", StringComparison.OrdinalIgnoreCase);
    }

    public ConfigurationFieldSchema Schema { get; }
    public string Label => Schema.Label;
    public string Hint => Schema.Hint;
    public bool HasHint => !string.IsNullOrWhiteSpace(Schema.Hint);
    public IReadOnlyList<ConfigurationOption> Options => Schema.Options ?? [];
    public bool IsText => Schema.Kind is ConfigurationFieldKind.Text or ConfigurationFieldKind.Integer;
    public bool IsMultiline => Schema.Kind is ConfigurationFieldKind.Multiline or ConfigurationFieldKind.TextList or ConfigurationFieldKind.Principal;
    public bool IsBoolean => Schema.Kind is ConfigurationFieldKind.Boolean or ConfigurationFieldKind.ObjectBoolean;
    public bool IsChoice => Schema.Kind == ConfigurationFieldKind.Choice;

    partial void OnValueChanged(string value)
    {
        var option = Options.FirstOrDefault(candidate => candidate.Value == value);
        if (SelectedOption != option) SelectedOption = option;
    }

    partial void OnSelectedOptionChanged(ConfigurationOption? value)
    {
        if (value is not null && Value != value.Value) Value = value.Value;
    }

    internal void Load(JToken root)
    {
        var token = root.SelectToken(Schema.Path);
        if (Schema.Kind == ConfigurationFieldKind.ObjectBoolean)
        {
            var presence = string.IsNullOrWhiteSpace(Schema.PresencePath) ? token : root.SelectToken(Schema.PresencePath);
            IsChecked = presence is not null && (presence.Type != JTokenType.String || !string.IsNullOrWhiteSpace(presence.Value<string>()));
            return;
        }
        if (Schema.Kind is ConfigurationFieldKind.Boolean)
        {
            IsChecked = token?.Value<bool?>() ?? string.Equals(Schema.DefaultValue, "true", StringComparison.OrdinalIgnoreCase);
            return;
        }
        if (Schema.Kind == ConfigurationFieldKind.Principal)
        {
            _loadedPrincipal = token?.DeepClone();
            Value = PrincipalText(token);
            _loadedPrincipalText = Value;
            return;
        }
        if (Schema.EmptyUsesDefault && token?.Type == JTokenType.String && string.IsNullOrEmpty(token.Value<string>()))
            token = null;
        Value = Schema.Kind switch
        {
            ConfigurationFieldKind.TextList => ListText(token),
            _ => token?.Type == JTokenType.String ? token.Value<string>() ?? Schema.DefaultValue : token?.ToString(Formatting.None) ?? Schema.DefaultValue
        };
    }

    internal void Write(JObject root)
    {
        var requiredToken = string.IsNullOrWhiteSpace(Schema.RequiredWhenPath) ? null : root.SelectToken(Schema.RequiredWhenPath);
        var required = Schema.Required || (requiredToken is not null &&
            (Schema.RequiredWhenValue == "*" && (requiredToken.Type != JTokenType.String || requiredToken.Value<string>()?.Length > 0) ||
             string.Equals(requiredToken.ToString(), Schema.RequiredWhenValue, StringComparison.OrdinalIgnoreCase)));
        if (Schema.Kind == ConfigurationFieldKind.ObjectBoolean)
        {
            if (IsChecked)
            {
                if (root.SelectToken(Schema.Path) is not JObject) JsonFormPath.Set(root, Schema.Path, new JObject());
            }
            else
            {
                JsonFormPath.Set(root, Schema.Path, null);
            }
            return;
        }
        if (Schema.Kind == ConfigurationFieldKind.Boolean)
        {
            JsonFormPath.Set(root, Schema.Path, new JValue(IsChecked));
            return;
        }

        var values = Values();
        if (required && values.Count == 0) throw new FormatException(Localization.Format("Validation.ConfigurationFieldRequired", Label));
        if (Schema.Kind == ConfigurationFieldKind.Integer && values.Count > 0 &&
            (!int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < Schema.Minimum))
            throw new FormatException(Localization.Format("Validation.ConfigurationFieldInteger", Label, Schema.Minimum));

        JToken? value = values.Count == 0 ? null : Schema.Kind switch
        {
            ConfigurationFieldKind.Integer => new JValue(int.Parse(values[0], CultureInfo.InvariantCulture)),
            ConfigurationFieldKind.TextList => new JArray(values),
            ConfigurationFieldKind.Principal => _loadedPrincipal is not null && Value == _loadedPrincipalText
                ? _loadedPrincipal.DeepClone()
                : PrincipalValue(values),
            _ => new JValue(values[0])
        };
        JsonFormPath.Set(root, Schema.Path, value);
    }

    private List<string> Values()
    {
        if (Schema.Kind is ConfigurationFieldKind.TextList or ConfigurationFieldKind.Principal)
            return Value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(value => value.Length > 0).ToList();
        var value = Value.Trim();
        return value.Length == 0 ? [] : [value];
    }

    private static string ListText(JToken? token) => token switch
    {
        JArray array => string.Join(Environment.NewLine, array.Values<string>().Where(value => value is not null)),
        null => "",
        _ => token.Type == JTokenType.String ? token.Value<string>() ?? "" : token.ToString(Formatting.None)
    };

    private static readonly string[] PrincipalTypes = ["AWS", "Service", "Federated", "CanonicalUser"];

    // Principals are shown one per line. AWS principals are bare; other principal types use a
    // "Type:value" prefix so Service, Federated, and CanonicalUser principals survive a save.
    private static string PrincipalText(JToken? token)
    {
        if (token is not JObject principal) return ListText(token);
        if (principal.Properties().All(property => property.Name == "AWS")) return ListText(principal["AWS"]);
        return string.Join(Environment.NewLine, principal.Properties().SelectMany(property =>
            ListText(property.Value).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => property.Name == "AWS" ? value : $"{property.Name}:{value}")));
    }

    private static JToken PrincipalValue(IReadOnlyList<string> values)
    {
        if (values.Count == 1 && values[0] == "*") return new JValue("*");
        var principal = new JObject();
        foreach (var line in values)
        {
            var type = PrincipalTypes.FirstOrDefault(candidate => line.StartsWith(candidate + ":", StringComparison.OrdinalIgnoreCase));
            var value = type is null ? line : line[(type.Length + 1)..].Trim();
            type ??= "AWS";
            if (value.Length == 0) continue;
            principal[type] = principal[type] switch
            {
                null => new JValue(value),
                JArray array => new JArray(array.Append(new JValue(value))),
                var existing => new JArray(existing, new JValue(value))
            };
        }
        return principal;
    }
}

public sealed partial class ConfigurationItem : ObservableObject
{
    [ObservableProperty] private string _title = "";
    private int _index;

    public ConfigurationItem(ConfigurationGroupSchema schema, JObject data, int index)
    {
        Schema = schema;
        Data = data;
        _index = index;
        Fields = new ObservableCollection<ConfigurationField>(schema.Fields.Select(field => new ConfigurationField(field)));
        foreach (var field in Fields)
        {
            field.Load(data);
            field.PropertyChanged += (_, _) => UpdateTitle();
        }
        UpdateTitle();
    }

    public ConfigurationGroupSchema Schema { get; }
    public JObject Data { get; }
    public ObservableCollection<ConfigurationField> Fields { get; }

    internal void Write()
    {
        foreach (var field in Fields) field.Write(Data);
    }

    internal void SetIndex(int index)
    {
        _index = index;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        var name = Fields.FirstOrDefault(field => field.Schema.Path == Schema.TitleFieldPath)?.Value.Trim();
        Title = string.IsNullOrWhiteSpace(name) ? $"{Schema.ItemTitle} {_index}" : name;
    }
}

public sealed class ConfigurationGroup
{
    public ConfigurationGroup(ConfigurationGroupSchema schema, JToken root)
    {
        Schema = schema;
        if (root.SelectToken(schema.ItemPath) is JArray array)
        {
            foreach (var data in array.OfType<JObject>()) Items.Add(new ConfigurationItem(schema, data, Items.Count + 1));
        }
    }

    public ConfigurationGroupSchema Schema { get; }
    public string Title => Schema.Title;
    public string Description => Schema.Description;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Schema.Description);
    public ObservableCollection<ConfigurationItem> Items { get; } = [];

    public ConfigurationItem AddItem()
    {
        var item = new ConfigurationItem(Schema, new JObject(), Items.Count + 1);
        Items.Add(item);
        return item;
    }

    public void RemoveItem(ConfigurationItem item)
    {
        if (!Items.Remove(item)) return;
        for (var index = 0; index < Items.Count; index++) Items[index].SetIndex(index + 1);
    }

    internal void Write(JObject root)
    {
        if (Items.Count < Schema.MinimumItems)
            throw new FormatException(Localization.Format("Validation.ConfigurationItemsRequired", Title, Schema.MinimumItems));
        var array = new JArray();
        foreach (var item in Items)
        {
            item.Write();
            array.Add(item.Data);
        }
        JsonFormPath.Set(root, Schema.ItemPath, array);
    }
}

public sealed class ConfigurationForm
{
    private readonly JObject _request;
    private readonly JObject _document;

    public ConfigurationForm(ConfigurationFormSchema schema, string requestJson)
    {
        Schema = schema;
        _request = string.IsNullOrWhiteSpace(requestJson) ? new JObject() : JObject.Parse(requestJson);
        _document = schema.EmbeddedPolicy ? ParsePolicy(_request) : _request;
        Fields = new ObservableCollection<ConfigurationField>(schema.Fields.Select(field => new ConfigurationField(field)));
        foreach (var field in Fields)
        {
            field.Load(_document);
            field.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(ConfigurationField.Value) or nameof(ConfigurationField.IsChecked)) UpdateEnabledStates();
            };
        }
        UpdateEnabledStates();
        Groups = new ObservableCollection<ConfigurationGroup>(schema.Groups.Select(group => new ConfigurationGroup(group, _document)));
    }

    public ConfigurationFormSchema Schema { get; }
    public ObservableCollection<ConfigurationField> Fields { get; }
    public ObservableCollection<ConfigurationGroup> Groups { get; }
    public bool ShouldDelete => Schema.DeleteWhenDisabled && Fields.Any(configurationField => configurationField.Schema.Kind == ConfigurationFieldKind.ObjectBoolean && !configurationField.IsChecked);

    public string BuildRequestJson()
    {
        foreach (var field in Fields.Where(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean)) field.Write(_document);
        foreach (var field in Fields.Where(field => field.Schema.Kind != ConfigurationFieldKind.ObjectBoolean && !IsDisabled(field.Schema.Path))) field.Write(_document);
        foreach (var group in Groups.Where(group => !IsDisabled(group.Schema.ItemPath))) group.Write(_document);
        // Clearing optional child fields prunes empty parents; re-assert enabled object toggles.
        foreach (var field in Fields.Where(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean && field.IsChecked)) field.Write(_document);
        if (Schema.EmbeddedPolicy) _request["Policy"] = _document.ToString(Formatting.None);
        return _request.ToString(Formatting.Indented);
    }

    private bool IsDisabled(string path) => Fields.Any(field =>
        field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean && !field.IsChecked &&
        path.StartsWith(field.Schema.Path + ".", StringComparison.Ordinal));

    private void UpdateEnabledStates()
    {
        foreach (var field in Fields)
        {
            if (string.IsNullOrWhiteSpace(field.Schema.RequiredWhenPath))
            {
                field.IsEnabled = true;
                continue;
            }
            var source = Fields.FirstOrDefault(candidate => candidate.Schema.Path == field.Schema.RequiredWhenPath &&
                candidate.Schema.Kind is ConfigurationFieldKind.Boolean or ConfigurationFieldKind.ObjectBoolean);
            if (source is not null)
            {
                field.IsEnabled = field.Schema.RequiredWhenValue == "*"
                    ? source.IsChecked
                    : string.Equals(source.IsChecked.ToString(), field.Schema.RequiredWhenValue, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            var token = _document.SelectToken(field.Schema.RequiredWhenPath);
            field.IsEnabled = field.Schema.RequiredWhenValue == "*"
                ? token is not null && (token.Type != JTokenType.String || token.Value<string>()?.Length > 0)
                : string.Equals(token?.ToString(), field.Schema.RequiredWhenValue, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static JObject ParsePolicy(JObject request)
    {
        var policy = request["Policy"]?.Value<string>();
        if (!string.IsNullOrWhiteSpace(policy)) return JObject.Parse(policy);
        return new JObject(new JProperty("Version", "2012-10-17"), new JProperty("Statement", new JArray()));
    }
}

internal static class JsonFormPath
{
    public static void Set(JObject root, string path, JToken? value)
    {
        var segments = Parse(path);
        if (segments.Count == 0) return;
        if (value is null) Remove(root, segments);
        else SetValue(root, segments, 0, value);
    }

    // Removes the target without creating missing parents, then prunes parents left empty so
    // blank optional fields never produce "{}" objects that AWS rejects as malformed.
    private static void Remove(JObject root, IReadOnlyList<PathSegment> segments)
    {
        var chain = new List<JContainer> { root };
        for (var offset = 0; offset < segments.Count - 1; offset++)
        {
            if (Child(chain[^1], segments[offset]) is not JContainer next) return;
            chain.Add(next);
        }
        var leaf = segments[^1];
        if (leaf.Name is not null) (chain[^1] as JObject)?.Property(leaf.Name)?.Remove();
        else if (chain[^1] is JArray array && leaf.Index!.Value < array.Count) array.RemoveAt(leaf.Index.Value);

        for (var index = chain.Count - 1; index > 0; index--)
        {
            var container = chain[index];
            if (container.HasValues) break;
            if (container.Parent is JProperty property) property.Remove();
            else if (container.Parent is JArray parent && ReferenceEquals(parent.Last, container)) container.Remove();
            else break;
        }
    }

    private static JToken? Child(JContainer container, PathSegment segment) => segment.Name is not null
        ? (container as JObject)?[segment.Name]
        : container is JArray array && segment.Index!.Value < array.Count ? array[segment.Index.Value] : null;

    private static void SetValue(JContainer container, IReadOnlyList<PathSegment> segments, int offset, JToken value)
    {
        var segment = segments[offset];
        var last = offset == segments.Count - 1;
        if (segment.Name is not null)
        {
            var obj = (JObject)container;
            if (last)
            {
                obj[segment.Name] = value;
                return;
            }
            var next = obj[segment.Name] as JContainer;
            if (next is null || segments[offset + 1].Name is not null && next is not JObject || segments[offset + 1].Index is not null && next is not JArray)
            {
                next = segments[offset + 1].Index is not null ? new JArray() : new JObject();
                obj[segment.Name] = next;
            }
            SetValue(next, segments, offset + 1, value);
            return;
        }

        var array = (JArray)container;
        while (array.Count <= segment.Index!.Value) array.Add(JValue.CreateNull());
        if (last)
        {
            array[segment.Index.Value] = value;
            return;
        }
        var child = array[segment.Index.Value] as JContainer;
        if (child is null || segments[offset + 1].Name is not null && child is not JObject || segments[offset + 1].Index is not null && child is not JArray)
        {
            child = segments[offset + 1].Index is not null ? new JArray() : new JObject();
            array[segment.Index.Value] = child;
        }
        SetValue(child, segments, offset + 1, value);
    }

    private static IReadOnlyList<PathSegment> Parse(string path)
    {
        var result = new List<PathSegment>();
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracket = part.IndexOf('[');
            if (bracket < 0)
            {
                result.Add(new PathSegment(part, null));
                continue;
            }
            result.Add(new PathSegment(part[..bracket], null));
            var index = int.Parse(part.AsSpan(bracket + 1, part.Length - bracket - 2), CultureInfo.InvariantCulture);
            result.Add(new PathSegment(null, index));
        }
        return result;
    }

    private sealed record PathSegment(string? Name, int? Index);
}
