using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using S3Viewer.Models;
using S3Viewer.Services;

namespace S3Viewer.Views;

public sealed partial class ConnectionDialog : Window
{
    public ConnectionProfile Profile { get; private set; }

    public ConnectionDialog() : this(null) { }

    public ConnectionDialog(ConnectionProfile? existing)
    {
        AvaloniaXamlLoader.Load(this);
        Profile = existing?.Clone() ?? new ConnectionProfile { Name = Localization.Get("Model.NewConnection") };
        if (existing is not null) Title = Localization.Get("Dialog.EditConnection");
        this.FindControl<TextBox>("NameText")!.Text = Profile.Name;
        SelectCombo("ProviderCombo", Profile.Provider);
        this.FindControl<TextBox>("RegionText")!.Text = Profile.Region;
        this.FindControl<TextBox>("EndpointText")!.Text = Profile.Endpoint;
        this.FindControl<TextBox>("AccessKeyText")!.Text = Profile.AccessKeyId;
        this.FindControl<TextBox>("SecretKeyText")!.Text = Profile.SecretAccessKey;
        this.FindControl<TextBox>("SessionTokenText")!.Text = Profile.SessionToken;
        this.FindControl<CheckBox>("PathStyleCheck")!.IsChecked = Profile.UsePathStyle;
        this.FindControl<CheckBox>("HttpCheck")!.IsChecked = Profile.UseHttp;
        this.FindControl<CheckBox>("DualStackCheck")!.IsChecked = Profile.UseDualStack;
        this.FindControl<CheckBox>("AccelerationCheck")!.IsChecked = Profile.UseAcceleration;
        SelectCombo("SignatureCombo", Profile.SignatureVersion);
        this.FindControl<NumericUpDown>("RetriesNumber")!.Value = Profile.MaxRetries;
    }

    private ConnectionProfile ReadProfile()
    {
        Profile.Name = Text("NameText");
        Profile.Provider = ComboText("ProviderCombo");
        Profile.Region = Text("RegionText");
        Profile.Endpoint = Text("EndpointText");
        Profile.AccessKeyId = Text("AccessKeyText");
        Profile.SecretAccessKey = this.FindControl<TextBox>("SecretKeyText")!.Text ?? "";
        Profile.SessionToken = this.FindControl<TextBox>("SessionTokenText")!.Text ?? "";
        if (!string.IsNullOrEmpty(Profile.SecretAccessKey)) Profile.CredentialsUnavailable = false;
        Profile.UsePathStyle = this.FindControl<CheckBox>("PathStyleCheck")!.IsChecked == true;
        Profile.UseHttp = this.FindControl<CheckBox>("HttpCheck")!.IsChecked == true;
        Profile.UseDualStack = this.FindControl<CheckBox>("DualStackCheck")!.IsChecked == true;
        Profile.UseAcceleration = this.FindControl<CheckBox>("AccelerationCheck")!.IsChecked == true;
        Profile.SignatureVersion = ComboText("SignatureCombo");
        Profile.MaxRetries = (int)(this.FindControl<NumericUpDown>("RetriesNumber")!.Value ?? 3);
        if (string.IsNullOrWhiteSpace(Profile.Name) || string.IsNullOrWhiteSpace(Profile.Region) ||
            string.IsNullOrWhiteSpace(Profile.AccessKeyId) || string.IsNullOrWhiteSpace(Profile.SecretAccessKey))
            throw new ArgumentException(Localization.Get("Validation.ConnectionFieldsRequired"));
        if (Profile.IsCustomEndpoint && !Uri.TryCreate(Profile.Endpoint, UriKind.Absolute, out _))
            throw new ArgumentException(Localization.Get("Validation.CustomEndpointAbsolute"));
        return Profile;
    }

    private async void Test_Click(object? sender, RoutedEventArgs e)
    {
        var status = this.FindControl<TextBlock>("StatusText")!;
        try
        {
            status.Text = Localization.Get("Dialog.TestingConnection");
            using var service = new S3Service(ReadProfile(), new S3ClientFactory());
            var buckets = await service.ListBucketsAsync();
            status.Foreground = Avalonia.Media.Brushes.SeaGreen;
            status.Text = buckets.Count == 1
                ? Localization.Get("Dialog.ConnectionSucceededOne")
                : Localization.Format("Dialog.ConnectionSucceededMany", buckets.Count);
        }
        catch (Exception error)
        {
            status.Foreground = this.FindResource("BrushRed") as Avalonia.Media.IBrush;
            status.Text = S3Error.Describe(error);
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        try { ReadProfile(); Close(true); }
        catch (Exception error)
        {
            var status = this.FindControl<TextBlock>("StatusText")!;
            status.Text = error.Message;
            status.Foreground = this.FindResource("BrushRed") as Avalonia.Media.IBrush;
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
    private string Text(string name) => this.FindControl<TextBox>(name)!.Text?.Trim() ?? "";
    private string ComboText(string name) => this.FindControl<ComboBox>(name)!.SelectedItem is ComboBoxItem item
        ? item.Tag?.ToString() ?? item.Content?.ToString() ?? ""
        : "";
    private void SelectCombo(string name, string value)
    {
        var combo = this.FindControl<ComboBox>(name)!;
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(item =>
            (item.Tag?.ToString() ?? item.Content?.ToString()) == value) ?? combo.Items[0];
    }
}
