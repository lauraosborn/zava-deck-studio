using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Pptx;

namespace ZavaDeckStudio.Views;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One line in the "What Local AI is doing" feed.</summary>
public sealed class StepItem : Observable
{
    private static Brush R(string key) => (Brush)Application.Current.Resources[key];

    private string _title = "", _detail = "", _meta = "", _glyph = "\uEA3A";
    private Brush _glyphBrush = R("InkMutedBrush");
    private Visibility _running = Visibility.Collapsed, _glyphVisible = Visibility.Visible, _replay = Visibility.Collapsed;
    private double _opacity = 0.55;

    public StepItem(BuildStep step)
    {
        Id = step.Id;
        IsInference = step.IsInference;
        Tag = step.IsInference ? "ON-DEVICE MODEL" : "APP";
        TagBrush = R(step.IsInference ? "LiveBrush" : "InkMutedBrush");
        Refresh(step);
    }

    public string Id { get; }
    public bool IsInference { get; }
    public string Tag { get; }
    public Brush TagBrush { get; }

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string Meta { get => _meta; private set => Set(ref _meta, value); }
    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }
    public Brush GlyphBrush { get => _glyphBrush; private set => Set(ref _glyphBrush, value); }
    public Visibility RunningVisibility { get => _running; private set => Set(ref _running, value); }
    public Visibility GlyphVisibility { get => _glyphVisible; private set => Set(ref _glyphVisible, value); }
    public Visibility ReplayVisibility { get => _replay; private set => Set(ref _replay, value); }
    public double RowOpacity { get => _opacity; private set => Set(ref _opacity, value); }

    public void Refresh(BuildStep step)
    {
        Title = step.Title;
        Detail = step.Detail;
        Meta = step.IsInference && step.Tokens > 0
            ? $"{step.Tokens:N0} tokens · {step.TokensPerSecond:F1} tok/s{(step.Seconds > 0 ? $" · {step.Seconds:F1} s" : "")}"
            : "";
        RunningVisibility = step.State == StepState.Running ? Visibility.Visible : Visibility.Collapsed;
        GlyphVisibility = step.State == StepState.Running ? Visibility.Collapsed : Visibility.Visible;
        ReplayVisibility = step.IsReplay ? Visibility.Visible : Visibility.Collapsed;
        RowOpacity = step.State == StepState.Pending ? 0.5 : 1;
        (Glyph, GlyphBrush) = step.State switch
        {
            StepState.Done => ("\uE73E", R("LiveBrush")),
            StepState.Warning => ("\uE7BA", R("AmberBrush")),
            StepState.Failed => ("\uEA39", R("RedBrush")),
            _ => ("\uEA3A", R("InkMutedBrush"))
        };
    }
}

/// <summary>A template in the gallery.</summary>
public sealed class TemplateCard : Observable
{
    private ImageSource? _thumbnail;

    public TemplateCard(TemplateInfo info)
    {
        Info = info;
        var style = info.PreviewFor(SlideKind.Title);
        Swatch = new SolidColorBrush(SlideRenderer.Hex(style.Background));
        SwatchAccent = new SolidColorBrush(SlideRenderer.Hex(style.Accent));
        SwatchInk = new SolidColorBrush(SlideRenderer.Hex(style.Title));
        LoadCover();
    }

    public TemplateInfo Info { get; private set; }
    public string Name => Info.Name;
    public bool IsYours => !Info.IsBuiltIn;
    public string Tagline => !Info.IsUsable ? Info.Error ?? ""
        : IsYours ? $"Your template · {Info.AspectLabel} · {Info.LayoutNames.Count} layouts"
        : Info.Tagline;
    public string Badge => Info.IsBuiltIn ? "ZAVA" : "YOURS";
    public Brush Swatch { get; }
    public Brush SwatchAccent { get; }
    public Brush SwatchInk { get; }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            Set(ref _thumbnail, value);
            Raise(nameof(SwatchVisibility));
        }
    }

    public Visibility SwatchVisibility => _thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Swap in a reloaded template (for example once its previews have been rendered).</summary>
    public void Update(TemplateInfo info)
    {
        info.IsBuiltIn = Info.IsBuiltIn;
        Info = info;
        LoadCover();
        Raise(nameof(Info));
        Raise(nameof(Tagline));
    }

    private void LoadCover()
    {
        if (Info.PreviewImagePath is { } cover && File.Exists(cover))
            Thumbnail = ImageLoader.FromFile(cover);
    }
}

public static class ImageLoader
{
    /// <summary>Loads an image without the image cache, so a re-rendered preview is never shown stale.</summary>
    public static BitmapImage? FromFile(string path)
    {
        try
        {
            return new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, UriSource = new Uri(path) };
        }
        catch (Exception ex)
        {
            Services.AppLog.Write($"Image load failed for {path}: {ex.Message}");
            return null;
        }
    }
}

/// <summary>The "Upload your own template" tile at the end of the gallery.</summary>
public sealed class UploadTile
{
    public string Title => "Upload your template";
    public string Hint => ".pptx or .potx · or drop it here";
}

public sealed partial class GalleryTemplateSelector : Microsoft.UI.Xaml.Controls.DataTemplateSelector
{
    public DataTemplate? Card { get; set; }
    public DataTemplate? Upload { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is UploadTile ? Upload : Card;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
