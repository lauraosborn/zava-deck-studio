using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Networking.Connectivity;
using ZavaDeckStudio.Branding;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Pptx;
using ZavaDeckStudio.Services;
using ZavaDeckStudio.Views;

namespace ZavaDeckStudio;

public sealed partial class MainWindow : Window
{
    private static readonly CultureInfo UK = CultureInfo.GetCultureInfo("en-GB");

    private readonly LocalAiRuntime _runtime = LocalAiRuntime.Instance;
    private readonly DeckEngine _engine;
    private readonly ObservableCollection<object> _gallery = new();
    private readonly UploadTile _uploadTile = new();
    private readonly ObservableCollection<StepItem> _steps = new();
    private readonly Dictionary<string, StepItem> _stepIndex = new();
    private readonly DispatcherQueueTimer _timer;
    private readonly TaskCompletionSource _ready = new();
    private readonly PresenterKeyHook _keyHook;
    private readonly bool _initialised;

    private CancellationTokenSource? _cts;
    private DeckBuilder? _builder;
    private DeckBuildResult? _lastResult;
    private TemplateInfo? _template;
    private TemplateInfo? _buildTemplate;
    private TemplateCard? _selectedCard;
    private TemplateCard? _previousCard;
    private bool _picking;
    private BuildUpdate? _lastUpdate;
    private DateTime _buildStarted;
    private DateTime _lastPreviewRender = DateTime.MinValue;
    private int _previewSlideIndex = -1;
    private int _tick;
    private bool _sampling;
    private bool _suppressForm;
    private bool _suppressReplaySwitch;
    private string _modelSignature = "";

    public MainWindow()
    {
        InitializeComponent();
        _engine = new DeckEngine(_runtime);
        ConfigureWindow();

        TemplateGrid.ItemsSource = _gallery;
        StepsList.ItemsSource = _steps;
        WatermarkText.Text = BrandingConstants.Watermark;
        AppTitleText.Text = BrandingConstants.AppName;
        TaglineText.Text = BrandingConstants.Tagline;
        AudienceBar.SelectedItem = AudienceBar.Items[0];
        DetailBar.SelectedItem = DetailBar.Items[1];
        NotesBar.SelectedItem = NotesBar.Items[0];
        BuildHowItWorks();
        BuildSampleButtons();

        _runtime.Consent.ConsentPrompt = AskGpuConsentAsync;
        _runtime.Changed += () => DispatcherQueue.TryEnqueue(UpdateRuntime);
        NetworkInformation.NetworkStatusChanged += _ => DispatcherQueue.TryEnqueue(UpdateNetwork);

        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();

        RootGrid.Loaded += async (_, _) =>
        {
            _ready.TrySetResult();
            await LoadTemplatesAsync();
            // Start with the first sample brief, but keep the template the presenter used last.
            ApplySample(0, selectTemplate: false);
            TopicBox.Focus(FocusState.Programmatic);
            if (PendingImports.Count > 0)
            {
                var paths = PendingImports.ToList();
                PendingImports.Clear();
                await ImportTemplatesAsync(paths);
            }
        };

        _initialised = true;
        UpdateHints();
        UpdateNetwork();
        UpdateRuntime();
        _keyHook = new PresenterKeyHook(this, HandleKey);
    }

    /// <summary>Completes once the window content is loaded, so dialogs (such as GPU consent) can be shown.</summary>
    public Task WhenReadyAsync() => _ready.Task;

    // ───────────────────────────── Window and shortcuts ─────────────────────────────

    private void ConfigureWindow()
    {
        Title = BrandingConstants.AppName;
        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
            if (AppWindow.TitleBar is { } bar)
            {
                var canvas = SlideRenderer.Hex("0B0E12");
                var ink = SlideRenderer.Hex("F3F5F7");
                bar.BackgroundColor = canvas;
                bar.ButtonBackgroundColor = canvas;
                bar.InactiveBackgroundColor = canvas;
                bar.ButtonInactiveBackgroundColor = canvas;
                bar.ForegroundColor = ink;
                bar.ButtonForegroundColor = ink;
                bar.ButtonHoverBackgroundColor = SlideRenderer.Hex("222833");
            }
            if (AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.Maximize();
        }
        catch (Exception ex)
        {
            AppLog.Write($"Window configuration failed: {ex.Message}");
        }
    }

    private bool HandleKey(Windows.System.VirtualKey key, bool ctrl)
    {
        switch (key)
        {
            case Windows.System.VirtualKey.F5:
            case Windows.System.VirtualKey.Enter when ctrl:
                _ = BuildAsync();
                return true;
            case Windows.System.VirtualKey.Escape when _cts is not null:
                _cts.Cancel();
                return true;
            case Windows.System.VirtualKey.F11:
                AppWindow.SetPresenter(AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen
                    ? AppWindowPresenterKind.Overlapped
                    : AppWindowPresenterKind.FullScreen);
                return true;
            case Windows.System.VirtualKey.R when ctrl:
                ReplaySwitch.IsOn = !ReplaySwitch.IsOn;
                return true;
            case Windows.System.VirtualKey.I when ctrl:
                ToggleDetails();
                return true;
            case Windows.System.VirtualKey.O when ctrl:
                if (_lastResult is not null)
                    OpenFile(_lastResult.OutputPath);
                return true;
            case >= Windows.System.VirtualKey.Number1 and <= Windows.System.VirtualKey.Number4 when ctrl:
                if (_cts is null)
                    ApplySample(key - Windows.System.VirtualKey.Number1);
                return true;
            default:
                return false;
        }
    }

    private void Accelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
        args.Handled = HandleKey(sender.Key, sender.Modifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control));

    private void ToggleDetails()
    {
        DetailsDrawer.Visibility = DetailsDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateDetails();
    }

    private readonly SemaphoreSlim _dialogGate = new(1, 1);

    /// <summary>WinUI allows one dialog at a time, so dialogs (GPU approval, template report, ...) queue here.</summary>
    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        await _dialogGate.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    private static Style StyleRes(string key) => (Style)Application.Current.Resources[key];

    // ───────────────────────────── Idle content ─────────────────────────────

    private void BuildHowItWorks()
    {
        var steps = new (string Number, string Title, string Text, bool Ai)[]
        {
            ("01", "Read the template", "Opens the PowerPoint template and maps its slide master, layouts, theme colours and fonts.", false),
            ("02", "Plan the storyline", "The on-device model writes the deck title and a title and key message for every slide.", true),
            ("03", "Write every slide", "One local inference call per slide writes the on-slide text and the speaker notes.", true),
            ("04", "Assemble the deck", "Fills the template's own layouts, sizes text to fit and saves a .pptx on this PC.", false),
        };
        for (var i = 0; i < steps.Length; i++)
        {
            var (number, title, text, ai) = steps[i];
            var panel = new StackPanel { Spacing = 6 };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            top.Children.Add(new TextBlock { Text = number, FontFamily = (FontFamily)Application.Current.Resources["MonoFont"], FontSize = 20, Foreground = Res("AccentBrush"), FontWeight = FontWeights.SemiBold });
            top.Children.Add(new Border
            {
                Background = Res(ai ? "AccentSoftBrush" : "Panel3Brush"),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = ai ? "ON-DEVICE MODEL" : "APP", FontSize = 9, FontFamily = (FontFamily)Application.Current.Resources["MonoFont"], Foreground = Res(ai ? "LiveBrush" : "InkMutedBrush") }
            });
            panel.Children.Add(top);
            panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Res("InkBrush") });
            panel.Children.Add(new TextBlock { Text = text, Style = StyleRes("Small"), FontSize = 12.5 });
            var card = new Border { Style = StyleRes("InsetCard"), Child = panel };
            Grid.SetColumn(card, i);
            HowGrid.Children.Add(card);
        }

        var why = new (string Glyph, string Title, string Text)[]
        {
            ("\uE72E", "Private by design", "Your brief and the finished deck never leave this PC. No cloud service is called, so confidential plans stay confidential."),
            ("\uE701", "Works offline", "No internet needed. Build a deck on a plane, on a customer site or in a locked-down meeting room."),
            ("\uE8C7", "No per-use cost", "Every token is generated on this PC, so there is no cloud bill per deck and no usage limits."),
        };
        for (var i = 0; i < why.Length; i++)
        {
            var (glyph, title, text) = why[i];
            var panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new FontIcon { Glyph = glyph, FontSize = 20, Foreground = Res("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left });
            panel.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Res("InkBrush") });
            panel.Children.Add(new TextBlock { Text = text, Style = StyleRes("Small"), FontSize = 12.5 });
            var card = new Border { Style = StyleRes("Card"), Child = panel };
            Grid.SetColumn(card, i);
            WhyGrid.Children.Add(card);
        }
    }

    private void BuildSampleButtons()
    {
        for (var i = 0; i < SampleBrief.All.Count; i++)
        {
            var index = i;
            var sample = SampleBrief.All[i];
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new TextBlock { Text = (i + 1).ToString(UK), FontFamily = (FontFamily)Application.Current.Resources["MonoFont"], Foreground = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = sample.Label, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button
            {
                Content = content,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 5, 10, 5)
            };
            ToolTipService.SetToolTip(button, $"{sample.Topic} · {Path.GetFileNameWithoutExtension(sample.TemplateFile)} · {sample.Slides} slides · {sample.Audience}");
            button.Click += (_, _) => ApplySample(index);
            SamplePanel.Children.Add(button);
        }
    }

    // ───────────────────────────── Templates ─────────────────────────────

    private IEnumerable<TemplateCard> Cards => _gallery.OfType<TemplateCard>();

    private async Task LoadTemplatesAsync()
    {
        var order = ZavaTemplateSpec.All.Select(s => s.FileName).ToList();
        var builtIn = Directory.Exists(AppPaths.Templates)
            ? Directory.EnumerateFiles(AppPaths.Templates)
                .Where(TemplateLibrary.IsSupported)
                .OrderBy(p => order.IndexOf(Path.GetFileName(p)) is var i && i >= 0 ? i : 99)
                .ToList()
            : new List<string>();
        var mine = TemplateLibrary.List();

        var infos = await Task.Run(() =>
            builtIn.Select(p => { var t = TemplateInfo.Load(p); t.IsBuiltIn = true; return t; })
                .Concat(mine.Select(TemplateInfo.Load))
                .ToList());

        _gallery.Clear();
        foreach (var info in infos)
            _gallery.Add(new TemplateCard(info));
        _gallery.Add(_uploadTile);

        if (!Cards.Any())
        {
            ShowStatus("No templates found", $"Zava Deck Studio looks for templates in {AppPaths.Templates}. Run the forge (tools) to create them, or upload your own.", InfoBarSeverity.Warning);
            return;
        }

        var last = UserSettings.Current.LastTemplate;
        TemplateGrid.SelectedItem = Cards.FirstOrDefault(t => t.Info.Path.Equals(last, StringComparison.OrdinalIgnoreCase)) ?? Cards.First();
        foreach (var card in Cards.Where(c => c.IsYours && c.Info.IsUsable && !TemplateLibrary.HasPreviews(c.Info)).ToList())
            _ = RenderPreviewsAsync(card, quiet: true);
    }

    /// <summary>Templates passed on the command line (for example "Open with Zava Deck Studio"), uploaded once the window is ready.</summary>
    public List<string> PendingImports { get; } = new();

    private void TemplateGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TemplateGrid.SelectedItem is UploadTile)
        {
            // The tile is an action, not a template: put the selection back and open the file picker.
            var previous = _selectedCard;
            DispatcherQueue.TryEnqueue(() =>
            {
                TemplateGrid.SelectedItem = previous;
                _ = PickTemplateAsync();
            });
            return;
        }
        if (TemplateGrid.SelectedItem is not TemplateCard card)
            return;
        _selectedCard = card;
        ShowTemplate(card);
    }

    private void ShowTemplate(TemplateCard card)
    {
        var info = card.Info;
        _template = info;
        UserSettings.Current.LastTemplate = info.Path;
        UserSettings.Current.Save();

        if (!info.IsUsable)
        {
            TemplateInfoBar.Title = "This template can't be used";
            TemplateInfoBar.Message = info.Error ?? "";
            TemplateInfoBar.IsOpen = true;
            TemplateInfoText.Text = "";
        }
        else
        {
            TemplateInfoBar.IsOpen = false;
            var dedicated = info.FitForKind.Count(kv => kv.Value == LayoutFit.Dedicated);
            TemplateInfoText.Text = card.IsYours
                ? $"Your template · {info.AspectLabel} · {info.LayoutNames.Count} layouts · {dedicated} of {info.FitForKind.Count} slide types have their own layout · fonts {info.MajorFont} / {info.MinorFont}"
                : $"{info.LayoutNames.Count} layouts · fonts {info.MajorFont} / {info.MinorFont}"
                  + (string.IsNullOrWhiteSpace(info.BestFor) ? "" : $" · best for {info.BestFor.ToLower(UK)}");
        }
        RemoveTemplateButton.Visibility = card.IsYours ? Visibility.Visible : Visibility.Collapsed;
        TemplateCheckButton.Visibility = card.IsYours && info.IsUsable ? Visibility.Visible : Visibility.Collapsed;
        UpdateShowcase(info);
    }

    private void UpdateShowcase(TemplateInfo info)
    {
        ShowcaseEyebrow.Text = info.IsBuiltIn ? "INSIDE THIS ZAVA TEMPLATE" : "YOUR TEMPLATE, FILLED BY ZAVA DECK STUDIO";
        ShowcaseTitle.Text = info.Name;
        ShowcaseDescription.Text = info.IsBuiltIn && !string.IsNullOrWhiteSpace(info.Description)
            ? info.Description
            : "Your own template. Zava Deck Studio keeps its slide master, layouts, theme colours and fonts, and maps each slide type to the best layout. "
              + (TemplateLibrary.HasPreviews(info) ? "These previews were written with your template and rendered by PowerPoint." : "Previews are drawn in your template's colours and fonts.");
        ShowcaseStrip.Children.Clear();
        foreach (var image in info.PreviewImages.Take(12))
        {
            ShowcaseStrip.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderBrush = Res("StrokeBrush"),
                BorderThickness = new Thickness(1),
                Child = new Image { Source = ImageLoader.FromFile(image), Height = 144, Stretch = Stretch.Uniform }
            });
        }
        if (ShowcaseStrip.Children.Count == 0)
        {
            foreach (var slide in TemplateShowcase.UploadPreview(info.Name).Slides)
                ShowcaseStrip.Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderBrush = Res("StrokeBrush"), BorderThickness = new Thickness(1), Width = 256, Height = 144, Child = SlideRenderer.Scaled(slide, info) });
        }
        ShowcaseLayouts.Text = info.LayoutForKind.Count == 0 ? "" :
            "Slide types → layouts:  " + string.Join("  ·  ", info.LayoutForKind.Select(kv =>
                $"{KindLabel(kv.Key)} → {kv.Value}{(info.IsBuiltIn ? "" : info.FitForKind.GetValueOrDefault(kv.Key) switch { LayoutFit.Standard => " (as text)", LayoutFit.Closest => " (closest)", _ => "" })}"));
    }

    private void AddTemplate_Click(object sender, RoutedEventArgs e) => _ = PickTemplateAsync();

    private async Task PickTemplateAsync()
    {
        if (_cts is not null || _picking)
            return;
        _picking = true;
        try
        {
            var path = await PickFileAsync();
            if (path is not null)
                await ImportTemplatesAsync(new[] { path });
        }
        catch (Exception ex)
        {
            ShowStatus("Could not open the file picker", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _picking = false;
        }
    }

    private async Task<string?> PickFileAsync()
    {
        try
        {
            // Windows App SDK picker: works for unpackaged and elevated apps.
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(AppWindow.Id)
            {
                SuggestedStartLocation = Microsoft.Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                CommitButtonText = "Upload template"
            };
            foreach (var ext in TemplateLibrary.Extensions)
                picker.FileTypeFilter.Add(ext);
            var result = await picker.PickSingleFileAsync();
            return result?.Path;
        }
        catch (Exception ex)
        {
            AppLog.Write($"Windows App SDK picker failed, using the classic picker: {ex.Message}");
            var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (var ext in TemplateLibrary.Extensions)
                picker.FileTypeFilter.Add(ext);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
    }

    /// <summary>Uploads one or more templates, adds them to the gallery and shows how the last one will be used.</summary>
    public async Task ImportTemplatesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || _cts is not null)
            return;
        var added = new List<(TemplateCard Card, bool Already)>();
        var errors = new List<string>();
        foreach (var path in paths)
        {
            ShowStatus($"Checking {Path.GetFileName(path)}", "Reading the slide master, layouts, theme colours and fonts on this PC...", InfoBarSeverity.Informational);
            var result = await TemplateLibrary.ImportAsync(path);
            if (result.Template is not { } info)
            {
                errors.Add($"{Path.GetFileName(path)}: {result.Error}");
                continue;
            }
            var card = Cards.FirstOrDefault(c => c.Info.Path.Equals(info.Path, StringComparison.OrdinalIgnoreCase));
            if (card is null)
            {
                card = new TemplateCard(info);
                _gallery.Insert(_gallery.IndexOf(_uploadTile), card);
            }
            added.Add((card, result.AlreadyAdded));
        }

        StatusBar.IsOpen = false;
        if (errors.Count > 0)
            ShowStatus(errors.Count == 1 && paths.Count == 1 ? "That template can't be used" : "Some files couldn't be added", string.Join("\n", errors), InfoBarSeverity.Warning);
        if (added.Count == 0)
            return;

        var (last, already) = added[^1];
        _previousCard = _selectedCard == last ? null : _selectedCard;
        TemplateGrid.SelectedItem = last;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => (TemplateGrid.ContainerFromItem(last) as UIElement)?.StartBringIntoView());
        foreach (var (card, _) in added.Where(a => !TemplateLibrary.HasPreviews(a.Card.Info)))
            _ = RenderPreviewsAsync(card, quiet: errors.Count > 0);
        await ShowTemplateReportAsync(last, already, errors: errors);
    }

    private async Task RenderPreviewsAsync(TemplateCard card, bool quiet)
    {
        if (!PowerPointBridge.IsInstalled)
            return;
        if (!quiet)
            ShowStatus($"Previewing {card.Name}", "Writing sample slides with your template and rendering them with PowerPoint...", InfoBarSeverity.Informational);
        var updated = await TemplateLibrary.RenderPreviewsAsync(card.Info);
        if (!_gallery.Contains(card))
            return;
        card.Update(updated);
        if (_selectedCard == card)
            ShowTemplate(card);
        if (!quiet && StatusBar.Title.StartsWith("Previewing", StringComparison.Ordinal))
            StatusBar.IsOpen = false;
    }

    private void TemplateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCard is { } card)
            _ = ShowTemplateReportAsync(card, alreadyAdded: false, review: true);
    }

    /// <summary>"Your template is ready": what was found and how Local AI will fill each layout.</summary>
    private async Task ShowTemplateReportAsync(TemplateCard card, bool alreadyAdded, bool review = false, IReadOnlyList<string>? errors = null)
    {
        var info = card.Info;
        var body = new StackPanel { Spacing = 14, Width = 640 };
        if (errors is { Count: > 0 })
        {
            var problems = new StackPanel { Spacing = 4 };
            problems.Children.Add(new TextBlock { Text = errors.Count == 1 ? "1 file couldn't be added" : $"{errors.Count} files couldn't be added", FontWeight = FontWeights.SemiBold, Foreground = Res("AmberBrush") });
            foreach (var error in errors)
                problems.Children.Add(new TextBlock { Text = error, Style = StyleRes("Small"), FontSize = 12.5, Foreground = Res("InkSecondaryBrush") });
            body.Children.Add(new Border { Background = Res("AmberSoftBrush"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Child = problems });
        }

        var top = new Grid { ColumnSpacing = 16 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cover = new SlideContent { Kind = SlideKind.Title, Title = info.Name, Subtitle = "Your template, ready for Local AI", Eyebrow = "Template preview", Message = "Zava Deck Studio" };
        top.Children.Add(new Border
        {
            Width = 280, Height = 157.5, CornerRadius = new CornerRadius(8), BorderBrush = Res("StrokeBrush"), BorderThickness = new Thickness(1),
            Child = info.PreviewImagePath is { } img && File.Exists(img)
                ? new Image { Source = ImageLoader.FromFile(img), Stretch = Stretch.Uniform }
                : SlideRenderer.Scaled(cover, info)
        });
        var facts = new StackPanel { Spacing = 6 };
        facts.Children.Add(new TextBlock { Text = info.Name, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("InkBrush"), TextWrapping = TextWrapping.Wrap });
        facts.Children.Add(new TextBlock { Text = $"{info.AspectLabel} slides · {info.LayoutNames.Count} layouts · {info.MasterCount} slide master{(info.MasterCount == 1 ? "" : "s")}", Style = StyleRes("Small") });
        facts.Children.Add(new TextBlock { Text = $"Fonts: {info.MajorFont} (headings) · {info.MinorFont} (body)", Style = StyleRes("Small") });
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var key in new[] { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6" })
        {
            if (!info.ThemeColors.TryGetValue(key, out var hex))
                continue;
            var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(SlideRenderer.Hex(hex)), BorderBrush = Res("StrokeBrush"), BorderThickness = new Thickness(1) };
            ToolTipService.SetToolTip(swatch, $"{key} #{hex}");
            swatches.Children.Add(swatch);
        }
        facts.Children.Add(new TextBlock { Text = "Theme colours", Style = StyleRes("Small"), Margin = new Thickness(0, 6, 0, 0) });
        facts.Children.Add(swatches);
        Grid.SetColumn(facts, 1);
        top.Children.Add(facts);
        body.Children.Add(top);

        body.Children.Add(new TextBlock { Text = "HOW LOCAL AI WILL FILL YOUR LAYOUTS", Style = StyleRes("Eyebrow") });
        var table = new Grid { ColumnSpacing = 12, RowSpacing = 5 };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var row = 0;
        foreach (var (kind, layout) in info.LayoutForKind)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var fit = info.FitForKind.GetValueOrDefault(kind);
            var label = new TextBlock { Text = KindLabel(kind), FontSize = 13, Foreground = Res("InkSecondaryBrush") };
            var name = new TextBlock { Text = layout, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("InkBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            var (badgeText, badgeBrush, badgeInk) = fit switch
            {
                LayoutFit.Dedicated => ("Own layout", "AccentSoftBrush", "LiveBrush"),
                LayoutFit.Standard => ("Placed as text", "Panel3Brush", "BlueBrush"),
                _ => ("Closest fit", "AmberSoftBrush", "AmberBrush")
            };
            var badge = new Border
            {
                Background = Res(badgeBrush), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 1, 8, 2),
                Child = new TextBlock { Text = badgeText, FontSize = 11, Foreground = Res(badgeInk) }
            };
            Grid.SetRow(label, row);
            Grid.SetRow(name, row);
            Grid.SetColumn(name, 1);
            Grid.SetRow(badge, row);
            Grid.SetColumn(badge, 2);
            table.Children.Add(label);
            table.Children.Add(name);
            table.Children.Add(badge);
            row++;
        }
        body.Children.Add(table);

        var notes = info.Notes.ToList();
        notes.Add(alreadyAdded
            ? "This template was already uploaded, so the existing copy is used."
            : $"A copy is kept in {Path.GetDirectoryName(info.Path)}. Your original file is not changed.");
        foreach (var note in notes)
        {
            var line = new Grid { ColumnSpacing = 8 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.Children.Add(new FontIcon { Glyph = "\uE946", FontSize = 12, Foreground = Res("InkMutedBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) });
            var text = new TextBlock { Text = note, Style = StyleRes("Small"), FontSize = 12.5 };
            Grid.SetColumn(text, 1);
            line.Children.Add(text);
            body.Children.Add(line);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = review ? "How Local AI uses your template" : alreadyAdded ? "This template is already in Zava Deck Studio" : "Your template is ready",
            Content = new ScrollViewer { Content = body, MaxHeight = 620, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = review ? "Done" : "Use this template",
            SecondaryButtonText = "Open in PowerPoint",
            CloseButtonText = review ? "" : "Not now",
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = ElementTheme.Dark
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        var previous = _previousCard;
        var choice = await ShowDialogAsync(dialog);
        if (choice == ContentDialogResult.Secondary)
            OpenFile(info.Path);
        else if (choice == ContentDialogResult.None && !review && previous is not null && _gallery.Contains(previous))
            TemplateGrid.SelectedItem = previous;
    }

    private async void RemoveTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedCard is not { IsYours: true } card || _cts is not null)
            return;
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = $"Remove {card.Name}?",
            Content = "This removes the copy kept by Zava Deck Studio and its previews. Your original file and any decks you built with it are not affected.",
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = ElementTheme.Dark
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
            return;
        try
        {
            TemplateLibrary.Remove(card.Info);
            var index = _gallery.IndexOf(card);
            _gallery.Remove(card);
            TemplateGrid.SelectedItem = Cards.ElementAtOrDefault(Math.Max(0, index - 1)) ?? Cards.FirstOrDefault();
            ShowStatus("Template removed", $"{card.Name} is no longer in the gallery.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            ShowStatus("Could not remove the template", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void Template_DragOver(object sender, DragEventArgs e)
    {
        if (_cts is not null || !e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            return;
        e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Upload to Zava Deck Studio";
        DropOverlay.Visibility = Visibility.Visible;
    }

    private void Template_DragLeave(object sender, DragEventArgs e) => DropOverlay.Visibility = Visibility.Collapsed;

    private async void Template_Drop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (_cts is not null || !e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            return;
        var deferral = e.GetDeferral();
        List<string> paths;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            paths = items.OfType<Windows.Storage.StorageFile>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
        }
        finally
        {
            deferral.Complete();
        }
        if (paths.Count == 0)
        {
            ShowStatus("Nothing to upload", "Drop a PowerPoint .pptx or .potx file.", InfoBarSeverity.Warning);
            return;
        }
        await ImportTemplatesAsync(paths);
    }

    private void OpenTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (_template is not null)
            OpenFile(_template.Path);
    }

    private void TemplatesFolder_Click(object sender, RoutedEventArgs e) =>
        PowerPointBridge.OpenFolder(_selectedCard?.IsYours == true ? TemplateLibrary.Folder : AppPaths.Templates);
    // ───────────────────────────── The brief ─────────────────────────────

    private void ApplySample(int index, bool selectTemplate = true)
    {
        if (index < 0 || index >= SampleBrief.All.Count)
            return;
        var s = SampleBrief.All[index];
        _suppressForm = true;
        TopicBox.Text = s.Topic;
        BriefBox.Text = s.Brief;
        SlidesSlider.Value = s.Slides;
        Select(AudienceBar, s.Audience.ToString());
        Select(DetailBar, s.Detail.ToString());
        Select(NotesBar, s.Notes.ToString());
        AppendixSwitch.IsOn = true;
        var card = Cards.FirstOrDefault(t => t.Info.IsBuiltIn && Path.GetFileName(t.Info.Path).Equals(s.TemplateFile, StringComparison.OrdinalIgnoreCase));
        if (card is not null && selectTemplate)
            TemplateGrid.SelectedItem = card;
        _suppressForm = false;
        UpdateHints();
    }

    private static void Select(SelectorBar bar, string tag)
    {
        var item = bar.Items.FirstOrDefault(i => (i.Tag as string) == tag);
        if (item is not null)
            bar.SelectedItem = item;
    }

    private static string TagOf(SelectorBar bar, string fallback) => (bar.SelectedItem?.Tag as string) ?? fallback;

    private DeckRequest ReadRequest() => new()
    {
        Topic = TopicBox.Text.Trim(),
        Brief = BriefBox.Text.Trim(),
        SlideCount = (int)Math.Round(SlidesSlider.Value),
        Audience = Enum.Parse<Audience>(TagOf(AudienceBar, "External")),
        Detail = Enum.Parse<DetailLevel>(TagOf(DetailBar, "Balanced")),
        Notes = Enum.Parse<NotesStyle>(TagOf(NotesBar, "TalkingPoints")),
        IncludeLocalAiAppendix = AppendixSwitch.IsOn,
        TemplatePath = _template?.Path ?? ""
    };

    private void Form_Changed(object sender, RoutedEventArgs e) => UpdateHints();
    private void Selector_Changed(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) => UpdateHints();
    private void SlidesSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => UpdateHints();

    private void UpdateHints()
    {
        if (!_initialised || _suppressForm)
            return;
        var request = ReadRequest();
        var n = request.ClampedSlideCount;
        var extras = new List<string>();
        if (DeckStructure.HasAgenda(n))
            extras.Add("agenda");
        if (DeckStructure.HasSections(n))
            extras.Add("section dividers");
        var buildTime = EstimateBuildSeconds(request) is { } secs ? $" · about {FormatSpan(TimeSpan.FromSeconds(secs))} to build" : "";
        LengthText.Text = $"{n} slides{(request.IncludeLocalAiAppendix ? " + appendix" : "")} · {DeckStructure.EstimatedTalkTime(n)}{buildTime}";
        AudienceHint.Text = request.Audience == Audience.External
            ? "Customers and partners: their outcomes, plain language and soft next steps such as a workshop."
            : "Colleagues: priorities, owners, risks and concrete next steps." + (extras.Count > 0 ? "" : "");
        var spec = DetailSpec.For(request.Detail);
        DetailHint.Text = $"{Capitalise(spec.Description)}: up to {spec.Bullets} bullets of {spec.BulletWords} words.";
        NotesHint.Text = request.Notes == NotesStyle.FullScript
            ? "A natural spoken script for every slide, ending with a transition."
            : "Short talking points for every slide that add what the slide leaves out.";
        BriefCountText.Text = $"{BriefBox.Text.Length:N0} / {PromptBuilder.MaxBriefCharacters:N0}";
        BuildButtonText.Text = _runtime.ForceReplay || _runtime.State == RuntimeState.Replay ? "Build deck (replay)" : "Build deck with Local AI";
    }

    private double? EstimateBuildSeconds(DeckRequest request)
    {
        if (!UserSettings.Current.TypicalTokensPerSecond.TryGetValue(_runtime.ModelAlias, out var tps) || tps <= 1)
            return null;
        var slides = DeckStructure.Build(request);
        var content = slides.Where(s => s.NeedsModel).ToList();
        var tokens = PromptBuilder.Outline(request, slides).ExpectedTokens + content.Sum(s => PromptBuilder.ExpectedTokens(s.Kind, request));
        var ttft = _runtime.WarmupFirstTokenMs > 0 ? _runtime.WarmupFirstTokenMs / 1000.0 : 1.0;
        return tokens / tps + (content.Count + 1) * ttft + 3;
    }

    // ───────────────────────────── Build ─────────────────────────────

    private void BuildButton_Click(object sender, RoutedEventArgs e) => _ = BuildAsync();

    private void StopButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private async Task BuildAsync()
    {
        if (_cts is not null)
            return;
        var request = ReadRequest();
        if (request.Topic.Length == 0)
        {
            ShowStatus("Add a topic first", "Give the deck a topic, or press Ctrl+1 to load a sample brief.", InfoBarSeverity.Warning);
            TopicBox.Focus(FocusState.Programmatic);
            return;
        }
        if (_template is null || !_template.IsUsable)
        {
            ShowStatus("Choose a template", _template?.Error ?? "Pick one of the Zava templates or add your own.", InfoBarSeverity.Warning);
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        SetBuilding(true);
        StatusBar.IsOpen = false;
        _buildTemplate = _template;
        _steps.Clear();
        _stepIndex.Clear();
        _lastUpdate = null;
        _previewSlideIndex = -1;
        PreviewHost.Children.Clear();
        PreviewCaption.Text = "";
        NotesText.Text = "The model writes speaker notes for every slide.";
        ProgressPercent.Text = "0%";
        BuildProgress.Value = 0;
        TimeLeftText.Text = "Estimating time...";
        ProgressMeta.Text = "";
        FeedSummary.Text = "";
        ShowPanel(BuildPanel);

        try
        {
            if (!_runtime.ForceReplay && _runtime.State is RuntimeState.Starting or RuntimeState.Preparing or RuntimeState.Downloading or RuntimeState.WarmingUp)
            {
                BuildEyebrow.Text = "GETTING READY";
                ActivityText.Text = $"Waiting for {_runtime.ModelAlias} to finish loading on this PC...";
                while (_runtime.State is RuntimeState.Starting or RuntimeState.Preparing or RuntimeState.Downloading or RuntimeState.WarmingUp)
                    await Task.Delay(250, ct);
            }

            if (!_runtime.IsLive)
            {
                if (_runtime.Replay.Count == 0)
                {
                    ShowStatus("Local AI isn't available yet", "No on-device model is loaded and there are no recordings to replay. Load a model from Details (Ctrl+I).", InfoBarSeverity.Error);
                    ShowPanel(IdlePanel);
                    return;
                }
                ShowStatus("REPLAY: recorded on-device output",
                    _runtime.Replay.HasExact(request)
                        ? "This build replays output recorded live on this PC for this exact brief. It is labelled REPLAY everywhere."
                        : "No recording matches this brief exactly, so slides recorded on this PC for a similar brief are reused. Load a sample (Ctrl+1 to 4) for an exact replay.",
                    InfoBarSeverity.Warning);
            }

            _engine.BeginBuild(request);
            BuildEyebrow.Text = _runtime.IsLive
                ? $"BUILDING ON THIS PC'S {_runtime.Device} · {_runtime.ModelAlias}".ToUpperInvariant()
                : "REPLAYING A BUILD RECORDED ON THIS PC";
            ActivityText.Text = "Preparing the build";
            _buildStarted = DateTime.Now;

            UserSettings.Current.TypicalTokensPerSecond.TryGetValue(_runtime.ModelAlias, out var typical);
            var builder = new DeckBuilder(_engine, update => DispatcherQueue.TryEnqueue(() => ApplyUpdate(update)))
            {
                InitialTokensPerSecond = _runtime.IsLive ? typical : 0,
                InitialFirstTokenMs = _runtime.WarmupFirstTokenMs
            };
            _builder = builder;
            var result = await Task.Run(() => builder.BuildAsync(request, AppPaths.Decks, ct), ct);
            _engine.CompleteBuild(true);

            if (_runtime.IsLive && result.Stats.ReplayCalls == 0 && result.Stats.TokensPerSecond > 1)
            {
                UserSettings.Current.TypicalTokensPerSecond[_runtime.ModelAlias] = Math.Round(result.Stats.TokensPerSecond, 1);
                UserSettings.Current.Save();
            }
            _lastResult = result;
            AppLog.Write($"Built {result.OutputPath}: {result.Plan.Slides.Count} slides, {result.Stats.OutputTokens} tokens, {result.Stats.TokensPerSecond:F1} tok/s, replay calls {result.Stats.ReplayCalls}");
            await ShowResultAsync(result);
        }
        catch (OperationCanceledException)
        {
            _engine.CompleteBuild(false);
            ActivityText.Text = "Build stopped. Nothing was saved.";
            TimeLeftText.Text = "Stopped";
            ShowStatus("Build stopped", "Press F5 to start again.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            _engine.CompleteBuild(false);
            AppLog.Write($"Build failed: {ex}");
            ActivityText.Text = "The build did not finish.";
            ShowStatus("The build did not finish", ex.Message, InfoBarSeverity.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _builder = null;
            SetBuilding(false);
            UpdateRuntime();
            UpdateHints();
        }
    }

    private void ApplyUpdate(BuildUpdate update)
    {
        var builder = _builder;
        if (builder is null)
            return;
        _lastUpdate = update;

        if (update.StepsChanged || _steps.Count != builder.Steps.Count)
        {
            _steps.Clear();
            _stepIndex.Clear();
            foreach (var step in builder.Steps)
            {
                var item = new StepItem(step);
                _steps.Add(item);
                _stepIndex[step.Id] = item;
            }
        }
        else if (update.Step is { } changed && _stepIndex.TryGetValue(changed.Id, out var item))
        {
            item.Refresh(changed);
        }

        ProgressPercent.Text = $"{Math.Round(update.Progress * 100):0}%";
        BuildProgress.Value = update.Progress * 100;
        TimeLeftText.Text = update.Remaining is { } left
            ? left.TotalSeconds < 4 ? "Almost done" : $"About {FormatSpan(left)} left"
            : "Estimating time...";
        SetActivity(Activity(update));
        UpdateProgressMeta();

        var stats = update.Stats;
        FeedSummary.Text = $"{stats.InferenceCalls} on-device inference calls so far"
                           + (stats.Retries > 0 ? $" · {stats.Retries} re-asked" : "")
                           + (stats.FallbackSlides > 0 ? $" · {stats.FallbackSlides} composed from the brief" : "")
                           + (stats.ReplayCalls > 0 ? $" · {stats.ReplayCalls} replayed" : "");

        if (update.Slide is { } slide && update.SlideIndex >= 0)
        {
            var force = update.SlideIndex != _previewSlideIndex || update.Step?.State != StepState.Running;
            if (force || DateTime.Now - _lastPreviewRender > TimeSpan.FromMilliseconds(150))
                RenderPreview(slide, update.SlideIndex);
        }
        UpdateTokens();
    }

    /// <summary>
    /// The headline above the progress bar. It is worked out from the step that is running now, with the
    /// slide's settled title, so it changes only when the build moves on (not on every token).
    /// Returns null between steps, which keeps the current headline.
    /// </summary>
    private string? Activity(BuildUpdate update)
    {
        var builder = _builder;
        if (builder is null)
            return update.Message;
        var step = builder.Steps.FirstOrDefault(s => s.State == StepState.Running);
        if (step is null)
            return update.Message == "Deck ready" ? "Deck ready" : null;

        var live = _runtime.IsLive;
        var model = _runtime.ModelAlias;
        if (step.Id == "outline")
            return live
                ? $"{model} is planning the storyline: the deck title and a key message for every slide"
                : "Replaying the storyline recorded on this PC";
        if (!step.IsInference)
            return step.Detail.Length > 0 ? step.Detail : step.Title;

        var n = step.SlideIndex + 1;
        var title = step.SlideTitle.Length > 0 ? step.SlideTitle : step.Title;
        if (!live)
            return $"Replaying slide {n}, \"{title}\", recorded on this PC";
        return step.Phase switch
        {
            BuildPhase.Reformatting => $"{model} is rewriting slide {n}, \"{title}\", in the slide format",
            BuildPhase.WritingNotes => $"{model} is writing fuller speaker notes for slide {n}, \"{title}\"",
            _ => $"{model} is writing slide {n}, \"{title}\", and its speaker notes"
        };
    }

    private void SetActivity(string? text)
    {
        if (text is null || ActivityText.Text == text)
            return;
        ActivityText.Text = text;
        ToolTipService.SetToolTip(ActivityText, text);
    }
    private void UpdateProgressMeta()
    {
        if (_lastUpdate is not { } update || _builder is not { } builder)
            return;
        var slideSteps = builder.Steps.Where(s => s.IsInference && s.Id.StartsWith("slide-", StringComparison.Ordinal)).ToList();
        var written = slideSteps.Count(s => s.State is StepState.Done or StepState.Warning);
        var running = builder.Steps.FirstOrDefault(s => s.State == StepState.Running && s.IsInference);
        var speed = running is { TokensPerSecond: > 0 } ? running.TokensPerSecond : update.Stats.TokensPerSecond;
        ProgressMeta.Text = $"{written}/{slideSteps.Count} slides written  ·  {update.Stats.OutputTokens:N0} tokens  ·  {speed:F1} tok/s  ·  elapsed {FormatClock(DateTime.Now - _buildStarted)}";
    }

    private void RenderPreview(SlideContent slide, int index)
    {
        var template = _buildTemplate ?? _template;
        if (template is null)
            return;
        _lastPreviewRender = DateTime.Now;
        _previewSlideIndex = index;
        PreviewHost.Children.Clear();
        PreviewHost.Children.Add(SlideRenderer.Render(slide, template));
        var total = _builder?.Steps.Count(s => s.Id.StartsWith("slide-", StringComparison.Ordinal)) ?? 0;
        var layout = template.LayoutForKind.TryGetValue(slide.Kind, out var name) ? $" · layout \"{name}\"" : "";
        PreviewCaption.Text = $"Slide {index + 1} of {total} · {KindLabel(slide.Kind)}{layout}";
        NotesText.Text = string.IsNullOrWhiteSpace(slide.Notes)
            ? (slide.NeedsModel ? "Writing the speaker notes..." : "Speaker notes are composed from the storyline.")
            : slide.Notes;
    }

    private async Task ShowResultAsync(DeckBuildResult result)
    {
        ShowPanel(ResultPanel);
        var stats = result.Stats;
        var replay = stats.ReplayCalls > 0;
        ResultEyebrow.Text = replay ? "YOUR DECK IS READY · BUILT FROM A REPLAY" : "YOUR DECK IS READY · BUILT ON THIS PC";
        ResultReplayBadge.Visibility = replay ? Visibility.Visible : Visibility.Collapsed;
        ResultReplayText.Text = replay ? $"REPLAY · {_engine.ReplaySource?.Label ?? "recorded on this PC"}" : "";
        ResultTitle.Text = result.Plan.Title;
        ResultFile.Text = result.OutputPath;

        var metrics = new (string Value, string Label)[]
        {
            (result.Plan.Slides.Count.ToString(UK), "slides, each with speaker notes"),
            (DeckBuilder.FormatDuration(result.Duration), "to build"),
            (stats.OutputTokens.ToString("N0", UK), replay ? "tokens (replayed)" : "tokens written on this PC"),
            (stats.TokensPerSecond > 0 ? $"{stats.TokensPerSecond:F1}" : "-", "tokens per second"),
            (stats.InferenceCalls.ToString(UK), "on-device inference calls"),
            ("0 bytes", "sent to the cloud"),
        };
        ResultMetrics.Children.Clear();
        ResultMetrics.ColumnDefinitions.Clear();
        for (var i = 0; i < metrics.Length; i++)
        {
            ResultMetrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = metrics[i].Value, Style = StyleRes("MetricValue"), Foreground = i == 5 ? Res("LiveBrush") : Res("InkBrush") });
            panel.Children.Add(new TextBlock { Text = metrics[i].Label, Style = StyleRes("MetricLabel") });
            var tile = new Border { Style = StyleRes("InsetCard"), Child = panel };
            Grid.SetColumn(tile, i);
            ResultMetrics.Children.Add(tile);
        }

        var engine = result.Engine;
        var content = result.Plan.Slides.Count(s => s.NeedsModel);
        var lines = new List<string>
        {
            replay
                ? $"Replay: the text was recorded earlier on this PC ({_engine.ReplaySource?.Label ?? "on-device recording"}) and is labelled REPLAY. {_engine.LastNote}"
                : $"Model: {engine.ModelAlias} ({engine.ModelId}), running in-process with {engine.Runtime}. No web service, no cloud endpoint.",
            replay ? "" : $"Hardware: this PC's {engine.Device} ({engine.Accelerator}){(string.IsNullOrEmpty(engine.ExecutionProvider) ? "" : $" through the {engine.ExecutionProvider} execution provider")}.",
            $"Storyline: one call planned the title, subtitle and a title and key message for {content} content slides.",
            $"Slides: {content} calls wrote the on-slide text and speaker notes. Title, agenda, section and appendix slides were composed from the storyline without extra calls.",
            $"Tokens: {stats.PromptTokens:N0} prompt tokens read{(stats.PromptTokensEstimated ? " (estimated)" : "")}, {stats.OutputTokens:N0} written"
                + (stats.AverageFirstTokenMs > 0 ? $", first token after {stats.AverageFirstTokenMs:F0} ms on average." : "."),
            stats.Retries + stats.FallbackSlides > 0
                ? $"Quality checks: {stats.Retries} replies did not follow the format and were re-asked; {stats.FallbackSlides} slides were composed from the brief."
                : "Quality checks: every reply followed the slide format first time.",
            $"Template: {result.TemplateName}, using its own slide masters, layouts, theme colours and fonts.",
            "Privacy: the brief and the deck never left this PC. 0 bytes were sent to the cloud. Review claims and figures before presenting."
        };
        ResultSummary.Children.Clear();
        foreach (var line in lines.Where(l => l.Length > 0))
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon { Glyph = "\uE73E", FontSize = 12, Foreground = Res("LiveBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) });
            var text = new TextBlock { Text = line, Style = StyleRes("Body") };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            ResultSummary.Children.Add(row);
        }

        // Instant previews, then the real slides rendered by PowerPoint from the saved file.
        ThumbGrid.Items.Clear();
        var template = _buildTemplate ?? _template!;
        for (var i = 0; i < result.Plan.Slides.Count; i++)
            ThumbGrid.Items.Add(Thumb(i, result.Plan.Slides[i].Title, SlideRenderer.Scaled(result.Plan.Slides[i], template)));
        ThumbSourceText.Text = PowerPointBridge.IsInstalled ? "Preview · rendering the saved deck with PowerPoint..." : "Preview";

        var images = await PowerPointBridge.RenderThumbnailsAsync(result.OutputPath, 800);
        if (_lastResult == result && images.Count == result.Plan.Slides.Count)
        {
            ThumbGrid.Items.Clear();
            for (var i = 0; i < images.Count; i++)
                ThumbGrid.Items.Add(Thumb(i, result.Plan.Slides[i].Title, new Image { Source = ImageLoader.FromFile(images[i]), Stretch = Stretch.Uniform }));
            ThumbSourceText.Text = "Rendered by PowerPoint from the saved .pptx · click to open";
        }
        else if (_lastResult == result)
        {
            ThumbSourceText.Text = "Preview · open the deck in PowerPoint to see the final slides";
        }
    }

    private static FrameworkElement Thumb(int index, string title, FrameworkElement content)
    {
        var panel = new StackPanel { Spacing = 4, Width = 250, Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new Border
        {
            Width = 250,
            Height = 140.6,
            CornerRadius = new CornerRadius(6),
            BorderBrush = Res("StrokeBrush"),
            BorderThickness = new Thickness(1),
            Child = content
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"{index + 1}  {title}",
            Style = StyleRes("Small"),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return panel;
    }

    private void ThumbGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_lastResult is not null)
            OpenFile(_lastResult.OutputPath);
    }

    private void OpenDeck_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult is not null)
            OpenFile(_lastResult.OutputPath);
    }

    private void ShowDeck_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult is not null)
            PowerPointBridge.ShowInFolder(_lastResult.OutputPath);
    }

    private void BuildAnother_Click(object sender, RoutedEventArgs e)
    {
        ShowPanel(IdlePanel);
        StatusBar.IsOpen = false;
        TopicBox.Focus(FocusState.Programmatic);
    }

    private void OpenFile(string path)
    {
        try
        {
            PowerPointBridge.Open(path);
        }
        catch (Exception ex)
        {
            ShowStatus("Could not open the file", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void SetBuilding(bool building)
    {
        BuildButton.IsEnabled = !building;
        StopButton.Visibility = building ? Visibility.Visible : Visibility.Collapsed;
        BuildButtonText.Text = building ? "Building on this PC..." : "Build deck with Local AI";
        foreach (var control in new Control[] { TopicBox, BriefBox, SlidesSlider, AppendixSwitch, OpenTemplateButton, AddTemplateButton, RemoveTemplateButton, TemplateCheckButton, LoadModelButton, ModelPicker })
            control.IsEnabled = !building;
        TemplateGrid.IsEnabled = !building;
        TemplateCardBorder.AllowDrop = !building;
        AudienceBar.IsEnabled = DetailBar.IsEnabled = NotesBar.IsEnabled = !building;
        SamplePanel.IsHitTestVisible = !building;
        SamplePanel.Opacity = building ? 0.5 : 1;
    }

    private void ShowPanel(FrameworkElement panel)
    {
        IdlePanel.Visibility = panel == IdlePanel ? Visibility.Visible : Visibility.Collapsed;
        BuildPanel.Visibility = panel == BuildPanel ? Visibility.Visible : Visibility.Collapsed;
        ResultPanel.Visibility = panel == ResultPanel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.IsOpen = true;
    }

    // ───────────────────────────── Runtime status ─────────────────────────────

    private void UpdateRuntime()
    {
        var rt = _runtime;
        var live = rt.IsLive;
        WhereText.Text = rt.ForceReplay ? "Replay (switched on)" : rt.State switch
        {
            RuntimeState.Ready => rt.WhereLabel,
            RuntimeState.Replay => "Replay only",
            RuntimeState.Downloading => "Downloading model",
            RuntimeState.WarmingUp => $"{rt.Device} · warming up",
            _ => "Preparing..."
        };
        WhereDetailText.Text = live ? $"This PC · {rt.Accelerator}" : rt.State == RuntimeState.Ready ? "Recorded on-device output" : rt.Status;
        WhereDot.Fill = Res(live ? "LiveBrush" : rt.State == RuntimeState.Replay || rt.ForceReplay ? "AmberBrush" : "BlueBrush");
        ModelText.Text = rt.ModelAlias;
        ModelDetailText.Text = rt.ModelId.Length > 0 ? $"{rt.ModelId} · Foundry Local" : "Foundry Local, in-process";

        var replay = rt.ForceReplay || rt.State == RuntimeState.Replay;
        ReplayBadge.Visibility = replay ? Visibility.Visible : Visibility.Collapsed;
        ReplayBadgeText.Text = rt.Replay.Count > 0 ? $"{rt.Replay.Count} builds recorded on this PC" : "nothing recorded yet";
        RibbonStatus.Text = rt.Status;

        _suppressReplaySwitch = true;
        ReplaySwitch.IsOn = rt.ForceReplay;
        _suppressReplaySwitch = false;

        var signature = string.Join("|", rt.Models.Select(m => m.ToString()));
        if (signature != _modelSignature)
        {
            _modelSignature = signature;
            var options = rt.Models.ToList();
            ModelPicker.ItemsSource = options;
            ModelPicker.SelectedItem = options.FirstOrDefault(m => m.Alias == rt.ModelAlias) ?? options.FirstOrDefault();
        }
        if (_cts is null)
            LoadModelButton.IsEnabled = rt.State is RuntimeState.Ready or RuntimeState.Replay;

        UpdateTokens();
        UpdateDetails();
        UpdateHints();
    }

    private void UpdateTokens()
    {
        var rt = _runtime;
        var replayBuild = _cts is not null && !rt.IsLive && _lastUpdate is not null;
        if (replayBuild)
        {
            TokensText.Text = _lastUpdate!.Stats.OutputTokens.ToString("N0", UK);
            SpeedText.Text = "";
            TokensDetailText.Text = "replayed, recorded on this PC";
        }
        else
        {
            TokensText.Text = rt.SessionOutputTokens.ToString("N0", UK);
            SpeedText.Text = rt.LastTokensPerSecond > 0 ? $"{rt.LastTokensPerSecond:F1} tok/s" : "";
            TokensDetailText.Text = rt.SessionPromptTokens > 0 ? $"written · {rt.SessionPromptTokens:N0} prompt tokens read" : "written on this PC this session";
        }
        TransparencyText.Text = TransparencyLine();
    }

    /// <summary>Ribbon transparency line: shows the processor actually running the model, never an idle NPU.</summary>
    private string TransparencyLine()
    {
        var rt = _runtime;
        var status = rt.IsLive ? "on this device" : rt.ForceReplay || rt.State == RuntimeState.Replay ? "replay" : "starting on this device";
        var onNpu = rt.IsLive && rt.Device == "NPU";
        var processor = onNpu || (rt.Telemetry.NpuDetected && !rt.IsLive) ? "NPU" : "GPU";
        var load = processor == "NPU" ? rt.Monitor.NpuPercent : rt.Monitor.GpuPercent;
        return BrandingConstants.FormatTransparencyLine(rt.ModelAlias, status, processor, load, rt.LastTokensPerSecond);
    }

    private void UpdateNetwork()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var online = profile?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
            NetworkText.Text = online ? "Online, but not used" : "Offline · still working";
            NetworkText.Foreground = Res(online ? "InkMutedBrush" : "LiveBrush");
            NetworkChip.BorderBrush = Res(online ? "StrokeBrush" : "LiveBrush");
        }
        catch
        {
            NetworkText.Text = "Network unknown";
        }
    }

    private void Tick()
    {
        _tick++;
        if (_cts is not null)
        {
            UpdateProgressMeta();
            UpdateTokens();
        }
        if (_tick % 2 == 0 && !_sampling)
        {
            _sampling = true;
            var monitor = _runtime.Monitor;
            Task.Run(monitor.Sample).ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
            {
                _sampling = false;
                LoadText.Text = monitor.Available ? $"GPU {monitor.GpuPercent:F0}%" : "GPU n/a";
                NpuText.Visibility = _runtime.Telemetry.NpuDetected ? Visibility.Visible : Visibility.Collapsed;
                NpuText.Text = $"NPU {monitor.NpuPercent:F0}%";
                LoadText.Foreground = Res(monitor.GpuPercent >= 5 ? "LiveBrush" : "InkBrush");
                TransparencyText.Text = TransparencyLine();
                if (DetailsDrawer.Visibility == Visibility.Visible)
                    UpdateDetails();
            }));
        }
    }

    private void UpdateDetails()
    {
        if (DetailsDrawer.Visibility != Visibility.Visible)
            return;
        var rt = _runtime;
        var t = rt.Telemetry;
        var rows = new (string Label, string Value)[]
        {
            ("Runtime", "Foundry Local SDK, in-process (no web service)"),
            ("Status", rt.Status),
            ("Model", rt.ModelAlias),
            ("Model build", rt.ModelId.Length > 0 ? rt.ModelId : "-"),
            ("Size · licence", $"{(rt.ModelSizeMb is { } mb ? $"{mb / 1024.0:F1} GB" : "-")} · {(rt.License.Length > 0 ? rt.License : "-")}"),
            ("Running on", rt.IsModelLoaded ? $"{rt.Device}{(rt.ExecutionProvider.Length > 0 ? $" via {rt.ExecutionProvider}" : "")}" : rt.Device),
            ("Hardware", rt.Accelerator.Length > 0 ? rt.Accelerator : t.GpuName),
            ("NPU", t.NpuDetected ? $"{t.NpuName}{(t.NpuAccessible ? "" : " (not accessible)")}" : "None detected (no ComputeAccelerator device)"),
            ("NPU attempt", rt.NpuOutcome.Length > 0 ? rt.NpuOutcome : "-"),
            ("GPU approval", rt.Consent.LastDecision),
            ("CPU", t.CpuName),
            ("Load time", rt.LoadMs > 0 ? $"{rt.LoadMs / 1000:F1} s" : "-"),
            ("Warm-up first token", rt.WarmupFirstTokenMs > 0 ? $"{rt.WarmupFirstTokenMs:F0} ms" : "-"),
            ("Last call", rt.LastTokensPerSecond > 0 ? $"{rt.LastTokensPerSecond:F1} tok/s · first token {rt.LastFirstTokenMs:F0} ms" : "-"),
            ("Session tokens", $"{rt.SessionPromptTokens:N0} prompt · {rt.SessionOutputTokens:N0} output"),
            ("Utilisation", rt.Monitor.Available ? $"GPU {rt.Monitor.GpuPercent:F0}% (peak {rt.Monitor.PeakGpu:F0}%) · NPU {rt.Monitor.NpuPercent:F0}%" : "Counters unavailable"),
            ("Replay recordings", $"{rt.Replay.Count} builds recorded on this PC"),
            ("Decks folder", AppPaths.Decks),
        };
        DetailsRows.Children.Clear();
        foreach (var (label, value) in rows)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = label, Style = StyleRes("Small") });
            var v = new TextBlock { Text = value, FontSize = 12, Foreground = Res("InkBrush"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Grid.SetColumn(v, 1);
            row.Children.Add(v);
            DetailsRows.Children.Add(row);
        }
        ReplayInfoText.Text = rt.Replay.Count > 0
            ? $"{rt.Replay.Count} builds recorded live on this PC. Replayed output is always labelled REPLAY and is never presented as live."
            : "Nothing recorded yet. Every successful live build is recorded automatically.";
    }

    private void ReplaySwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressReplaySwitch)
            return;
        _runtime.ForceReplay = ReplaySwitch.IsOn;
        _runtime.Raise();
    }

    private async void LoadModel_Click(object sender, RoutedEventArgs e)
    {
        if (ModelPicker.SelectedItem is not ModelOption option || _cts is not null)
            return;
        if (!option.Cached)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = $"Download {option.Alias}?",
                Content = $"{option.Alias} isn't on this PC yet{(option.SizeMb is { } mb ? $" ({mb / 1024.0:F1} GB)" : "")}. Downloading needs the internet once; after that it runs offline.",
                PrimaryButtonText = "Download and load",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };
            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary)
                return;
        }
        LoadModelButton.IsEnabled = false;
        await _runtime.LoadAsync(option.Alias);
        UserSettings.Current.PreferredModel = option.Alias;
        UserSettings.Current.Save();
    }

    private void Details_Click(object sender, RoutedEventArgs e) => ToggleDetails();
    private void CloseDetails_Click(object sender, RoutedEventArgs e) => ToggleDetails();
    private void OpenDecksFolder_Click(object sender, RoutedEventArgs e) => PowerPointBridge.OpenFolder(AppPaths.Decks);
    private void OpenLogs_Click(object sender, RoutedEventArgs e) => PowerPointBridge.OpenFolder(AppPaths.Root);

    private void ForgetGpu_Click(object sender, RoutedEventArgs e)
    {
        GpuFallbackConsentService.Forget();
        ShowStatus("GPU approval forgotten", "You'll be asked again the next time a model needs the GPU.", InfoBarSeverity.Informational);
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow(_runtime).Activate();

    /// <summary>The GPU is never used silently: the presenter approves it here.</summary>
    private async Task<(bool Approved, bool Remember)> AskGpuConsentAsync(string model, string reason, CancellationToken ct)
    {
        await _ready.Task;
        var tcs = new TaskCompletionSource<(bool, bool)>();
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var remember = new CheckBox { Content = "Remember my choice for this model on this PC" };
                var body = new StackPanel { Spacing = 12, MaxWidth = 470 };
                body.Children.Add(new TextBlock { Text = $"Zava Deck Studio always tries the NPU first, but {reason}.", TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new TextBlock
                {
                    Text = $"{model} can run on this PC's GPU instead ({_runtime.Telemetry.GpuName}). It still runs entirely on this device and nothing is sent to the cloud.",
                    TextWrapping = TextWrapping.Wrap
                });
                body.Children.Add(new TextBlock
                {
                    Text = "Choose Replay only to build from output recorded earlier on this PC, always labelled REPLAY.",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Res("InkMutedBrush"),
                    FontSize = 12
                });
                body.Children.Add(remember);
                var dialog = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = "Run Local AI on the GPU?",
                    Content = body,
                    PrimaryButtonText = "Use the GPU",
                    CloseButtonText = "Replay only",
                    DefaultButton = ContentDialogButton.Primary,
                    RequestedTheme = ElementTheme.Dark
                };
                var result = await ShowDialogAsync(dialog);
                tcs.TrySetResult((result == ContentDialogResult.Primary, remember.IsChecked == true));
            }
            catch (Exception ex)
            {
                AppLog.Write($"Consent dialog failed: {ex.Message}");
                tcs.TrySetResult((false, false));
            }
        });
        return await tcs.Task;
    }

    // ───────────────────────────── Formatting ─────────────────────────────

    private static string KindLabel(SlideKind kind) => kind switch
    {
        SlideKind.Title => "Title",
        SlideKind.Agenda => "Agenda",
        SlideKind.Section => "Section",
        SlideKind.Bullets => "Bullets",
        SlideKind.TwoColumn => "Two columns",
        SlideKind.KeyStat => "Key figure",
        SlideKind.ThreeCards => "Three cards",
        SlideKind.Process => "Process",
        SlideKind.Statement => "Statement",
        SlideKind.Closing => "Closing",
        SlideKind.LocalAiSummary => "Local AI appendix",
        _ => kind.ToString()
    };

    private static string FormatSpan(TimeSpan span) =>
        span.TotalSeconds < 60 ? $"{Math.Max(1, (int)Math.Round(span.TotalSeconds / 5) * 5)} s"
        : $"{(int)span.TotalMinutes} min {span.Seconds / 10 * 10:00} s";

    private static string FormatClock(TimeSpan span) => $"{(int)span.TotalMinutes}:{span.Seconds:00}";

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpper(text[0], UK) + text[1..];
}
