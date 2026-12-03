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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning))] private bool _isCompleted;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning))] private bool _isFaulted;

    /// <summary>Only running transfers can be cancelled; failed or cancelled ones are finished too.</summary>
    public bool IsRunning => !IsCompleted && !IsFaulted;
}
