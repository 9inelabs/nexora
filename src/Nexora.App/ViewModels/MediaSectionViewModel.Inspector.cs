using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexora.Core.Model;

namespace Nexora.App.ViewModels;

/// <summary>
/// The media inspector: turn, flip, crop and colour for the picked picture or video. Saved with the file in the
/// bin, so it looks the same every time it is played, on every screen.
/// </summary>
public sealed partial class MediaSectionViewModel
{
    [ObservableProperty] private bool _inspectorOpen;
    [ObservableProperty] private int _adjRotate;
    [ObservableProperty] private bool _adjFlip;
    [ObservableProperty] private double _adjCropLeft;
    [ObservableProperty] private double _adjCropTop;
    [ObservableProperty] private double _adjCropRight;
    [ObservableProperty] private double _adjCropBottom;
    [ObservableProperty] private double _adjBrightness;
    [ObservableProperty] private double _adjContrast;
    [ObservableProperty] private double _adjSaturation;
    private bool _loadingAdjust;
    private DispatcherTimer? _adjustSave;

    /// <summary>What the picked file's preview shows: the settings as they are being changed.</summary>
    public MediaAdjust? PreviewAdjust => PickedIsVisual && CurrentAdjust() is { IsNone: false } a ? a : null;

    public bool PickedIsVisual => Picked?.Info.Kind is MediaKind.Image or MediaKind.Video;

    public string AdjustText => CurrentAdjust() is { IsNone: false } a
        ? string.Join(" · ", new[]
        {
            a.Rotate != 0 ? $"turned {a.Rotate}°" : null,
            a.FlipH ? "flipped" : null,
            a.HasCrop ? "cropped" : null,
            a.HasColour ? "colour changed" : null,
        }.Where(x => x is not null))
        : "As it is";

    private MediaAdjust CurrentAdjust() => new MediaAdjust(AdjRotate, AdjCropLeft, AdjCropTop, AdjCropRight, AdjCropBottom,
        (int)Math.Round(AdjBrightness), (int)Math.Round(AdjContrast), (int)Math.Round(AdjSaturation), AdjFlip).Clamped();

    private void LoadAdjust()
    {
        _loadingAdjust = true;
        var a = Picked?.Info.Adjust ?? new MediaAdjust();
        AdjRotate = a.Rotate;
        AdjFlip = a.FlipH;
        AdjCropLeft = a.CropLeft;
        AdjCropTop = a.CropTop;
        AdjCropRight = a.CropRight;
        AdjCropBottom = a.CropBottom;
        AdjBrightness = a.Brightness;
        AdjContrast = a.Contrast;
        AdjSaturation = a.Saturation;
        _loadingAdjust = false;
        OnPropertyChanged(nameof(PickedIsVisual));
        OnPropertyChanged(nameof(AdjustText));
        OnPropertyChanged(nameof(PreviewAdjust));
    }

    partial void OnAdjRotateChanged(int value) => AdjustChanged();
    partial void OnAdjFlipChanged(bool value) => AdjustChanged();
    partial void OnAdjCropLeftChanged(double value) => AdjustChanged();
    partial void OnAdjCropTopChanged(double value) => AdjustChanged();
    partial void OnAdjCropRightChanged(double value) => AdjustChanged();
    partial void OnAdjCropBottomChanged(double value) => AdjustChanged();
    partial void OnAdjBrightnessChanged(double value) => AdjustChanged();
    partial void OnAdjContrastChanged(double value) => AdjustChanged();
    partial void OnAdjSaturationChanged(double value) => AdjustChanged();

    /// <summary>Saves a moment after the last change, so dragging a slider sends one save, not hundreds.</summary>
    private void AdjustChanged()
    {
        if (_loadingAdjust) return;
        OnPropertyChanged(nameof(AdjustText));
        OnPropertyChanged(nameof(PreviewAdjust));
        _adjustSave ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => SaveAdjust());
        _adjustSave.Stop();
        _adjustSave.Start();
    }

    private void SaveAdjust()
    {
        _adjustSave?.Stop();
        if (Picked is not { } p || !PickedIsVisual) return;
        var a = CurrentAdjust();
        var adjust = a.IsNone ? null : a;
        if (adjust == p.Info.Adjust) return;
        Save(Items.Select(i => i == p ? i.Info with { Adjust = adjust } : i.Info), Playlist.Select(i => i.Info.File));
        // On screen now: show the change straight away.
        if (NowPlaying is { } now && now.Media.File == p.Info.File && !IsTrainee)
            _ = SendMedia(now with { Media = now.Media with { Adjust = adjust } });
    }

    [RelayCommand]
    private void ToggleInspector() => InspectorOpen = !InspectorOpen;

    [RelayCommand]
    private void TurnLeft() => AdjRotate = (AdjRotate + 270) % 360;

    [RelayCommand]
    private void TurnRight() => AdjRotate = (AdjRotate + 90) % 360;

    [RelayCommand]
    private void ResetAdjust()
    {
        _loadingAdjust = true;
        AdjRotate = 0; AdjFlip = false;
        AdjCropLeft = AdjCropTop = AdjCropRight = AdjCropBottom = 0;
        AdjBrightness = AdjContrast = AdjSaturation = 0;
        _loadingAdjust = false;
        AdjustChanged();
    }
}
