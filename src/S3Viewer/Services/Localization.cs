using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace S3Viewer.Services;

public sealed record LanguageOption(string Code, string DisplayName);

public static class Localization
{
    public const string English = "en";
    public const string Chinese = "zh-CN";

    private static readonly List<ResourceDictionary> ResourceSets = [];
    private static string _currentLanguage = English;

    public static IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new LanguageOption(English, "English"),
        new LanguageOption(Chinese, "简体中文")
    ];

    public static string CurrentLanguage => _currentLanguage;
    public static event EventHandler? LanguageChanged;

    public static void Initialize() => SetLanguage(_currentLanguage);

    public static void SetLanguage(string language)
    {
        _currentLanguage = language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Chinese : English;
        var culture = CultureInfo.GetCultureInfo(_currentLanguage);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        foreach (var resources in ResourceSets)
            Application.Current?.Resources.MergedDictionaries.Remove(resources);
        ResourceSets.Clear();
        ResourceSets.Add(LoadResources("Strings"));
        ResourceSets.Add(LoadResources("DialogStrings"));
        if (Application.Current is { } application)
        {
            foreach (var resources in ResourceSets) application.Resources.MergedDictionaries.Add(resources);
        }
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static string Get(string key)
    {
        if (ResourceSets.Count == 0) Initialize();
        foreach (var resources in ResourceSets.AsEnumerable().Reverse())
        {
            if (resources.TryGetValue(key, out var value) && value is string text) return text;
        }
        return key;
    }

    public static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    private static ResourceDictionary LoadResources(string name) =>
        (ResourceDictionary)AvaloniaXamlLoader.Load(new Uri(
            $"avares://S3Viewer/Resources/{name}.{_currentLanguage}.axaml", UriKind.Absolute));
}
