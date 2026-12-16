using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using ZavaDeckStudio.Core.Deck;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>Colours used to draw the live slide preview in the app while the model writes.</summary>
public sealed record PreviewStyle(string Background, string? Background2, string Title, string Body, string Muted, string Accent, string Accent2, string Card);

/// <summary>
/// Everything the app needs to know about a PowerPoint template (.pptx or .potx): its name, theme, layouts,
/// which layout serves each slide type, and preview colours. Reading is offline and read-only.
/// </summary>
public sealed class TemplateInfo
{
    public const string ZavaMasterName = "Zava Deck Studio";

    public string Path { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Tagline { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string BestFor { get; private set; } = "";
    public bool IsZavaFamily { get; private set; }
    public bool IsBuiltIn { get; set; }
    public bool IsEncrypted { get; private set; }
    public string? Error { get; private set; }
    public bool IsUsable => Error is null;

    public long SlideWidth { get; private set; } = Ox.SlideWidth;
    public long SlideHeight { get; private set; } = Ox.SlideHeight;
    public int SampleSlideCount { get; private set; }
    public string MajorFont { get; private set; } = "Calibri";
    public string MinorFont { get; private set; } = "Calibri";
    public Dictionary<string, string> ThemeColors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LayoutNames { get; } = new();
    public Dictionary<SlideKind, string> LayoutForKind { get; } = new();
    public Dictionary<SlideKind, LayoutFit> FitForKind { get; } = new();
    public Dictionary<SlideKind, PreviewStyle> Preview { get; } = new();
    public string? PreviewImagePath { get; private set; }
    public List<string> PreviewImages { get; } = new();

    public int MasterCount { get; private set; }

    /// <summary>Things worth knowing about how the template will be used (shown when you upload one).</summary>
    public List<string> Notes { get; } = new();

    public bool IsWidescreen => SlideHeight > 0 && Math.Abs(SlideWidth / (double)SlideHeight - 16.0 / 9.0) < 0.05;

    public string AspectLabel => SlideHeight <= 0 ? "" : Math.Abs(SlideWidth / (double)SlideHeight - 16.0 / 9.0) < 0.05 ? "16:9"
        : Math.Abs(SlideWidth / (double)SlideHeight - 4.0 / 3.0) < 0.05 ? "4:3"
        : Math.Abs(SlideWidth / (double)SlideHeight - 16.0 / 10.0) < 0.05 ? "16:10"
        : $"{SlideWidth / 914400.0:F1} x {SlideHeight / 914400.0:F1} in";

    public string Accent(int i) => ThemeColors.TryGetValue($"accent{i}", out var c) ? c : "3FCAA9";

    public PreviewStyle PreviewFor(SlideKind kind) =>
        Preview.TryGetValue(kind, out var style) ? style
        : Preview.TryGetValue(SlideKind.Bullets, out var body) ? body
        : new PreviewStyle("FFFFFF", null, "1F2328", "1F2328", "5B6068", Accent(1), Accent(2), "F2F2F2");

    public static TemplateInfo Load(string path)
    {
        var info = new TemplateInfo { Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path) };
        try
        {
            if (!File.Exists(path))
            {
                info.Error = "The template file was not found.";
                return info;
            }

            if (IsCompoundFile(path))
            {
                info.IsEncrypted = true;
                info.Error = "This template is encrypted (for example by a sensitivity label or password), so it can't be read offline. Use an unprotected copy.";
                return info;
            }
            if (!IsZipFile(path))
            {
                info.Error = "This file isn't a PowerPoint .pptx or .potx file. Older .ppt files need to be saved as .pptx in PowerPoint first.";
                return info;
            }

            using var doc = PresentationDocument.Open(path, false);
            var pres = doc.PresentationPart ?? throw new InvalidDataException("No presentation part.");
            var master = pres.SlideMasterParts.FirstOrDefault() ?? throw new InvalidDataException("The template has no slide master.");
            info.IsZavaFamily = master.SlideMaster?.CommonSlideData?.Name?.Value == ZavaMasterName;
            info.MasterCount = pres.SlideMasterParts.Count();

            // Zava templates carry their name and description in the file properties. Other files often have
            // leftover titles such as "PowerPoint Presentation", so their file name is used instead.
            var props = doc.PackageProperties;
            if (info.IsZavaFamily)
            {
                if (!string.IsNullOrWhiteSpace(props.Title))
                    info.Name = props.Title!;
                info.Tagline = props.Subject ?? "";
                info.Description = props.Description ?? "";
                info.BestFor = props.Category ?? "";
            }

            var size = pres.Presentation?.SlideSize;
            if (size?.Cx?.Value is { } cx && size.Cy?.Value is { } cy)
            {
                info.SlideWidth = cx;
                info.SlideHeight = cy;
            }
            info.SampleSlideCount = pres.Presentation?.SlideIdList?.Elements<P.SlideId>().Count() ?? 0;
            ReadTheme(master.ThemePart, info);

            var catalog = LayoutCatalog.Read(pres);
            info.LayoutNames.AddRange(catalog.Layouts.Select(l => l.Name));
            foreach (var kind in Enum.GetValues<SlideKind>())
            {
                var (layout, fit) = catalog.Match(kind);
                if (layout is null)
                    continue;
                info.LayoutForKind[kind] = layout.Name;
                info.FitForKind[kind] = fit;
                info.Preview[kind] = PreviewColors(layout.Part, master, info);
            }
            if (info.LayoutNames.Count == 0)
                info.Error = "The template has no slide layouts.";
            else if (catalog.Layouts.All(l => l.Title is null))
                info.Error = "None of the template's layouts has a title placeholder, so slides can't be filled. Add title placeholders in View, Slide Master.";
            else if (catalog.Layouts.All(l => l.ContentPlaceholders.Count == 0))
                info.Error = "None of the template's layouts has a text or content placeholder, so slide text can't be placed.";

            AddNotes(info, master);
            FindPreviewImages(info);
        }
        catch (Exception ex)
        {
            info.Error = $"The template could not be read: {ex.Message}";
        }
        return info;
    }

    private static bool IsCompoundFile(string path)
    {
        Span<byte> header = stackalloc byte[4];
        using var stream = File.OpenRead(path);
        return stream.Read(header) == 4 && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0;
    }

    private static bool IsZipFile(string path)
    {
        Span<byte> header = stackalloc byte[2];
        using var stream = File.OpenRead(path);
        return stream.Read(header) == 2 && header[0] == (byte)'P' && header[1] == (byte)'K';
    }

    private static void AddNotes(TemplateInfo info, SlideMasterPart master)
    {
        if (info.IsZavaFamily)
            return;
        if (info.MasterCount > 1)
            info.Notes.Add($"It has {info.MasterCount} slide masters; decks use the first one (\"{master.SlideMaster?.CommonSlideData?.Name?.Value ?? "Master 1"}\").");
        if (!info.IsWidescreen && info.AspectLabel.Length > 0)
            info.Notes.Add($"Its slides are {info.AspectLabel}. Text is sized to fit; the live preview in the app is drawn at 16:9.");
        if (info.SampleSlideCount > 0)
            info.Notes.Add($"Its {info.SampleSlideCount} existing slide{(info.SampleSlideCount == 1 ? " is" : "s are")} not copied into your decks; only the design is used.");
        var closest = info.FitForKind.Where(kv => kv.Value == LayoutFit.Closest).Select(kv => kv.Key).ToList();
        if (closest.Count > 0)
            info.Notes.Add($"{closest.Count} slide type{(closest.Count == 1 ? " has" : "s have")} no matching layout and use{(closest.Count == 1 ? "s" : "")} the closest one.");
    }

    private static void ReadTheme(ThemePart? themePart, TemplateInfo info)
    {
        var elements = themePart?.Theme?.ThemeElements;
        if (elements is null)
            return;
        var scheme = elements.ColorScheme;
        if (scheme is not null)
        {
            void Add(string name, OpenXmlCompositeElement? element)
            {
                var hex = element?.GetFirstChild<A.RgbColorModelHex>()?.Val?.Value
                          ?? element?.GetFirstChild<A.SystemColor>()?.LastColor?.Value;
                if (hex is not null)
                    info.ThemeColors[name] = hex;
            }
            Add("dk1", scheme.Dark1Color);
            Add("lt1", scheme.Light1Color);
            Add("dk2", scheme.Dark2Color);
            Add("lt2", scheme.Light2Color);
            Add("accent1", scheme.Accent1Color);
            Add("accent2", scheme.Accent2Color);
            Add("accent3", scheme.Accent3Color);
            Add("accent4", scheme.Accent4Color);
            Add("accent5", scheme.Accent5Color);
            Add("accent6", scheme.Accent6Color);
            Add("hlink", scheme.Hyperlink);
            Add("folHlink", scheme.FollowedHyperlinkColor);
        }
        info.MajorFont = elements.FontScheme?.MajorFont?.LatinFont?.Typeface?.Value ?? info.MajorFont;
        info.MinorFont = elements.FontScheme?.MinorFont?.LatinFont?.Typeface?.Value ?? info.MinorFont;
    }

    private static PreviewStyle PreviewColors(SlideLayoutPart layout, SlideMasterPart master, TemplateInfo info)
    {
        var map = ColorMap.For(layout, master);
        string Resolve(OpenXmlElement? colorParent, string fallback) => ColorMap.Resolve(colorParent, map, info.ThemeColors) ?? fallback;

        var bg = layout.SlideLayout?.CommonSlideData?.Background ?? master.SlideMaster?.CommonSlideData?.Background;
        string background = map.Resolve("bg1", info.ThemeColors) ?? "FFFFFF";
        string? background2 = null;
        if (bg?.BackgroundProperties is { } bgPr)
        {
            if (bgPr.GetFirstChild<A.SolidFill>() is { } solid)
                background = Resolve(solid, background);
            else if (bgPr.GetFirstChild<A.GradientFill>() is { } grad)
            {
                var stops = grad.GradientStopList?.Elements<A.GradientStop>().ToList() ?? new();
                if (stops.Count > 0)
                {
                    background = Resolve(stops[0], background);
                    background2 = Resolve(stops[^1], background);
                }
            }
        }
        else if (bg?.BackgroundStyleReference is { } bgRef)
        {
            background = Resolve(bgRef, background);
        }

        var titleStyle = master.SlideMaster?.TextStyles?.TitleStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>();
        var bodyStyle = master.SlideMaster?.TextStyles?.BodyStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>();
        var title = Resolve(titleStyle?.GetFirstChild<A.SolidFill>(), map.Resolve("tx1", info.ThemeColors) ?? "000000");
        var body = Resolve(bodyStyle?.GetFirstChild<A.SolidFill>(), map.Resolve("tx1", info.ThemeColors) ?? "000000");

        // Zava layouts colour their title placeholders explicitly; prefer that when present.
        var layoutTitle = layout.SlideLayout?.CommonSlideData?.ShapeTree?.Elements<P.Shape>()
            .FirstOrDefault(s => s.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape?.Type?.Value is P.PlaceholderValues t
                                 && (t == P.PlaceholderValues.Title || t == P.PlaceholderValues.CenteredTitle));
        var layoutTitleFill = layoutTitle?.TextBody?.ListStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>()?.GetFirstChild<A.SolidFill>();
        if (layoutTitleFill is not null)
            title = Resolve(layoutTitleFill, title);

        var muted = map.Resolve("tx2", info.ThemeColors) ?? body;
        var card = map.Resolve("bg2", info.ThemeColors) ?? background;
        return new PreviewStyle(background, background2, title, body, muted, info.Accent(1), info.Accent(2), card);
    }

    private static void FindPreviewImages(TemplateInfo info)
    {
        var folder = System.IO.Path.GetDirectoryName(info.Path) ?? "";
        var stem = System.IO.Path.GetFileNameWithoutExtension(info.Path);
        var previews = System.IO.Path.Combine(folder, "Previews");
        if (Directory.Exists(previews))
        {
            info.PreviewImages.AddRange(Directory.EnumerateFiles(previews, $"{stem}-*.png").OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            var cover = System.IO.Path.Combine(previews, $"{stem}.png");
            info.PreviewImagePath = File.Exists(cover) ? cover : info.PreviewImages.FirstOrDefault();
        }
    }
}

/// <summary>Resolves scheme colours through a layout's (or master's) colour map.</summary>
internal sealed class ColorMap
{
    private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);

    public static ColorMap For(SlideLayoutPart? layout, SlideMasterPart master)
    {
        var result = new ColorMap();
        var cm = master.SlideMaster?.ColorMap;
        void Set(string key, EnumValue<A.ColorSchemeIndexValues>? value)
        {
            if (value?.InnerText is { Length: > 0 } text)
                result._map[key] = text;
        }
        if (cm is not null)
        {
            Set("bg1", cm.Background1); Set("tx1", cm.Text1); Set("bg2", cm.Background2); Set("tx2", cm.Text2);
            Set("accent1", cm.Accent1); Set("accent2", cm.Accent2); Set("accent3", cm.Accent3);
            Set("accent4", cm.Accent4); Set("accent5", cm.Accent5); Set("accent6", cm.Accent6);
            Set("hlink", cm.Hyperlink); Set("folHlink", cm.FollowedHyperlink);
        }
        var over = layout?.SlideLayout?.ColorMapOverride?.OverrideColorMapping;
        if (over is not null)
        {
            Set("bg1", over.Background1); Set("tx1", over.Text1); Set("bg2", over.Background2); Set("tx2", over.Text2);
        }
        return result;
    }

    public string? Resolve(string scheme, IReadOnlyDictionary<string, string> theme)
    {
        var key = _map.TryGetValue(scheme, out var mapped) ? mapped : scheme;
        key = key switch { "lt1" or "light1" => "lt1", "dk1" or "dark1" => "dk1", "lt2" or "light2" => "lt2", "dk2" or "dark2" => "dk2", _ => key };
        return theme.TryGetValue(key, out var hex) ? hex : null;
    }

    /// <summary>Resolves the first colour child (srgbClr, schemeClr or sysClr) of an element.</summary>
    public static string? Resolve(OpenXmlElement? parent, ColorMap map, IReadOnlyDictionary<string, string> theme)
    {
        if (parent is null)
            return null;
        foreach (var child in parent.ChildElements)
        {
            switch (child)
            {
                case A.RgbColorModelHex rgb when rgb.Val?.Value is { } hex:
                    return hex;
                case A.SchemeColor scheme when scheme.Val?.InnerText is { } name:
                    return map.Resolve(name, theme);
                case A.SystemColor sys when sys.LastColor?.Value is { } last:
                    return last;
            }
        }
        return null;
    }
}
