using Amazon.S3;
using Amazon.S3.Model;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Moq;
using Newtonsoft.Json.Linq;
using S3Viewer.Models;
using S3Viewer.Services;
using S3Viewer.ViewModels;
using S3Viewer.Views;
using Xunit;

namespace S3Viewer.Tests;

public sealed class BucketConfigurationTests
{
    [AvaloniaFact]
    public void EveryWritableConfigurationBuildsStrictSdkRequest()
    {
        foreach (var operation in S3Service.GetAdvancedOperations().Where(operation => operation.CanWrite))
        {
            var form = new ConfigurationForm(ConfigurationFormFactory.Create(operation.Id), "{}");
            Populate(form.Fields);
            foreach (var group in form.Groups)
            {
                var item = group.AddItem();
                Populate(item.Fields);
            }

            var json = form.BuildRequestJson();
            var request = S3Service.DeserializeAdvancedRequest(operation.Id, json);

            Assert.NotNull(request);
        }
    }

    [AvaloniaFact]
    public void PolicyEditorPreservesUnexposedStatementFields()
    {
        var policy = new JObject(
            new JProperty("Version", "2012-10-17"),
            new JProperty("Statement", new JArray(new JObject(
                new JProperty("Sid", "ReadOnly"),
                new JProperty("Effect", "Allow"),
                new JProperty("Principal", new JObject(new JProperty("AWS", "arn:aws:iam::123456789012:user/reader"))),
                new JProperty("Action", new JArray("s3:GetObject")),
                new JProperty("Resource", "arn:aws:s3:::example-bucket/*"),
                new JProperty("Condition", new JObject(new JProperty("Bool", new JObject(new JProperty("aws:SecureTransport", "true")))))))));
        var request = new JObject(new JProperty("BucketName", "example-bucket"), new JProperty("Policy", policy.ToString())).ToString();
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("policy"), request);

        form.Groups[0].Items[0].Fields.Single(field => field.Schema.Path == "Principal").Value = "*";
        var saved = JObject.Parse(form.BuildRequestJson());
        var statement = JObject.Parse(saved["Policy"]!.Value<string>()!)["Statement"]!.Single();

        Assert.Equal("*", statement["Principal"]);
        Assert.Equal("true", statement["Condition"]!["Bool"]!["aws:SecureTransport"]);
        Assert.Equal("example-bucket", saved["BucketName"]);
    }

    [AvaloniaFact]
    public void DisabledLoggingDoesNotRecreateConfigurationFromChildFields()
    {
        const string request = """
        {
          "BucketName": "source-bucket",
          "LoggingConfig": { "TargetBucketName": "log-bucket", "TargetPrefix": "logs/" }
        }
        """;
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("logging"), request);
        form.Fields.Single(field => field.Schema.Kind == ConfigurationFieldKind.ObjectBoolean).IsChecked = false;

        var saved = JObject.Parse(form.BuildRequestJson());

        Assert.Null(saved["LoggingConfig"]);
    }

    [AvaloniaFact]
    public void MfaDeleteRequiresCredentialsAndMapsAuthenticationValue()
    {
        var form = new ConfigurationForm(ConfigurationFormFactory.Create("versioning"), "{}");
        form.Fields.Single(field => field.Schema.Path == "VersioningConfig.EnableMfaDelete").IsChecked = true;

        Assert.Throws<FormatException>(() => form.BuildRequestJson());

        form.Fields.Single(field => field.Schema.Path == "MfaCodes.SerialNumber").Value = "arn:aws:iam::123456789012:mfa/admin";
        form.Fields.Single(field => field.Schema.Path == "MfaCodes.AuthenticationValue").Value = "123456";
        var request = Assert.IsType<PutBucketVersioningRequest>(S3Service.DeserializeAdvancedRequest("versioning", form.BuildRequestJson()));

        Assert.Equal("123456", request.MfaCodes.AuthenticationValue);
        Assert.True(request.VersioningConfig.EnableMfaDelete);
    }

    [AvaloniaFact]
    public void AllFormResourcesAreLocalized()
    {
        try
        {
            foreach (var language in new[] { Localization.English, Localization.Chinese })
            {
                Localization.SetLanguage(language);
                foreach (var operation in S3Service.GetAdvancedOperations())
                {
                    var schema = ConfigurationFormFactory.Create(operation.Id);
                    var fields = schema.Fields.Concat(schema.Groups.SelectMany(group => group.Fields));
                    foreach (var field in fields)
                    {
                        Assert.False(field.Label.StartsWith("Form.", StringComparison.Ordinal), field.Label);
                        Assert.All(field.Options ?? [], option => Assert.False(option.Label.StartsWith("Form.Option.", StringComparison.Ordinal), option.Label));
                    }
                }
            }
        }
        finally
        {
            Localization.SetLanguage(Localization.English);
        }
    }

    [AvaloniaFact]
    public async Task BucketConfigurationDialogRendersGuidedForm()
    {
        var client = new Mock<IAmazonS3>();
        client.Setup(c => c.GetBucketVersioningAsync(It.IsAny<GetBucketVersioningRequest>(), default))
            .ReturnsAsync(new GetBucketVersioningResponse
            {
                VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled, EnableMfaDelete = false }
            });
        using var service = new S3Service(client.Object);
        var model = new BucketConfigurationViewModel(service, "example-bucket");
        var window = new BucketConfigurationDialog { DataContext = model };
        try
        {
            window.Show();
            for (var attempt = 0; attempt < 100 && model.Editor?.Fields[0].Value != "Enabled"; attempt++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10);
            }
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(window.FindControl<ItemsControl>("GuidedFields"));
            Assert.NotNull(window.FindControl<ItemsControl>("GuidedGroups"));
            Assert.Equal("Enabled", model.Editor!.Fields[0].Value);
            Assert.Equal(4, model.Editor.Fields.Count);
            Assert.False(model.Editor.Fields[2].IsEnabled);
            model.Editor.Fields[1].IsChecked = true;
            Assert.True(model.Editor.Fields[2].IsEnabled);
            model.Editor.Fields[1].IsChecked = false;

            if (Environment.GetEnvironmentVariable("S3VIEWER_CONFIGURATION_SCREENSHOT") is { Length: > 0 } path)
            {
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                frame.Save(path);
                Assert.True(File.Exists(path));
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static void Populate(IEnumerable<ConfigurationField> fields)
    {
        foreach (var field in fields)
        {
            if (field.IsBoolean)
            {
                field.IsChecked = true;
                continue;
            }
            if (field.IsChoice && field.Value.Length == 0 && field.Options.FirstOrDefault(option => option.Value.Length > 0) is { } option)
                field.Value = option.Value;
            if (field.Value.Length > 0) continue;
            field.Value = field.Schema.Kind switch
            {
                ConfigurationFieldKind.Integer => Math.Max(1, field.Schema.Minimum).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ConfigurationFieldKind.Principal => "*",
                ConfigurationFieldKind.TextList when field.Schema.Path == "Events" => "s3:ObjectCreated:*",
                ConfigurationFieldKind.TextList when field.Schema.Path == "Action" => "s3:GetObject",
                ConfigurationFieldKind.TextList when field.Schema.Path == "AllowedMethods" => "GET",
                ConfigurationFieldKind.TextList => "Size",
                _ => "sample"
            };
        }
    }
}
