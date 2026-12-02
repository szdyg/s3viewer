using CommunityToolkit.Mvvm.ComponentModel;
using S3Viewer.Services;

namespace S3Viewer.Models;

public sealed partial class TransferItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Direction { get; init; }
    public CancellationTokenSource Cancellation { get; } = new();

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _status = Localization.Get("Model.Queued");
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private bool _isFaulted;
}
