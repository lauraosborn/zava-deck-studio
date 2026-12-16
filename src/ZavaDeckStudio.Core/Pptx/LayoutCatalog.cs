using DocumentFormat.OpenXml.Packaging;
using ZavaDeckStudio.Core.Deck;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace ZavaDeckStudio.Core.Pptx;

/// <summary>A text placeholder on a layout, with the geometry and base font size it inherits.</summary>
internal sealed record PlaceholderRef(string? Type, uint? Index, long X, long Y, long Cx, long Cy, int BaseSize, string Name)
{
    public bool IsTitle => Type is "title" or "ctrTitle";
    public bool IsFooterLike => Type is "dt" or "ftr" or "sldNum" or "hdr";
    public bool IsText => !IsFooterLike && Type is null or "body" or "obj" or "subTitle" or "title" or "ctrTitle";
}

internal sealed record LayoutRef(SlideLayoutPart Part, string Name, string? Type, List<PlaceholderRef> Placeholders, string? CardFillXml)
{
    public PlaceholderRef? Title => Placeholders.FirstOrDefault(p => p.IsTitle);
    public PlaceholderRef? ByIndex(uint idx) => Placeholders.FirstOrDefault(p => p.Index == idx && !p.IsTitle);
    public bool HasPicture => Placeholders.Any(p => p.Type is "pic" or "clipArt" or "media");

    /// <summary>
    /// Text placeholders in reading order: column by column, top to bottom. Real templates number their
    /// placeholders in any order (for example both headings before both columns), so position is used.
    /// </summary>
    public List<PlaceholderRef> ContentPlaceholders
    {
        get
        {
            var columns = new List<List<PlaceholderRef>>();
            foreach (var p in Placeholders.Where(p => p.IsText && !p.IsTitle).OrderBy(p => p.X))
            {
                var column = columns.FirstOrDefault(c => Math.Abs(c[0].X - p.X) < Ox.In(0.9));
                if (column is null)
                    columns.Add(column = new List<PlaceholderRef>());
                column.Add(p);
            }
            return columns.SelectMany(c => c.OrderBy(p => p.Y)).ToList();
        }
    }
}

/// <summary>Reads the layouts of a template and chooses the best layout for each slide type.</summary>
internal sealed class LayoutCatalog
{
    public List<LayoutRef> Layouts { get; } = new();
    public SlideMasterPart Master { get; private set; } = null!;

    /// <summary>The fill of the template's own card artwork (a shape named "Card 1"), reused for drawn tiles.</summary>
    public string? CardFillXml => Layouts.Select(l => l.CardFillXml).FirstOrDefault(f => f is not null);

    private sealed record Preference(string[] Names, string[] Types, string[] StandardNames, string[] StandardTypes);

    private static readonly string[] ContentNames = { "Title and Content", "Content", "Title and Text", "Text" };
    private static readonly string[] ContentTypes = { "obj", "tx" };
    private static readonly string[] None = Array.Empty<string>();

    // Dedicated names include the common names used by Zava, Office and modern PowerPoint designer themes.
    private static readonly Dictionary<SlideKind, Preference> Preferences = new()
    {
        [SlideKind.Title] = new(new[] { "Title Slide", "Title", "Cover", "Title Page" }, new[] { "title" }, None, None),
        [SlideKind.Agenda] = new(new[] { "Agenda", "Contents", "Table of Contents", "Overview" }, None, ContentNames, ContentTypes),
        [SlideKind.Section] = new(new[] { "Section Header", "Section", "Section Title", "Section Break", "Divider" }, new[] { "secHead" }, None, None),
        [SlideKind.Bullets] = new(ContentNames, ContentTypes, None, None),
        [SlideKind.TwoColumn] = new(new[] { "Comparison", "Two Content", "Two Column", "Two Columns" }, new[] { "twoTxTwoObj", "twoObj" }, ContentNames, ContentTypes),
        [SlideKind.KeyStat] = new(new[] { "Key Stat", "Number Large", "Big Number", "Key Figure", "Number" }, None, ContentNames, ContentTypes),
        [SlideKind.ThreeCards] = new(new[] { "Three Cards", "Three Column", "Three Columns", "3 Column" }, None, ContentNames, ContentTypes),
        [SlideKind.Process] = new(new[] { "Process", "Timeline", "Steps" }, None, ContentNames, ContentTypes),
        [SlideKind.Statement] = new(new[] { "Statement", "Quote", "Big Statement" }, None, ContentNames, ContentTypes),
        [SlideKind.Closing] = new(new[] { "Closing", "Conclusion", "Thank You", "Summary", "End" }, None, ContentNames, ContentTypes),
        [SlideKind.LocalAiSummary] = new(new[] { "Title Only" }, new[] { "titleOnly" }, ContentNames, ContentTypes),
    };

    public static LayoutCatalog Read(PresentationPart pres)
    {
        var catalog = new LayoutCatalog();
        var master = pres.SlideMasterParts.First();
        catalog.Master = master;
        var masterPlaceholders = master.SlideMaster?.CommonSlideData?.ShapeTree?.Elements<P.Shape>()
            .Select(s => (Ph: s.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape, Shape: s))
            .Where(x => x.Ph is not null)
            .ToList() ?? new();
        var titleSize = master.SlideMaster?.TextStyles?.TitleStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>()?.FontSize?.Value ?? 4400;
        var bodySize = master.SlideMaster?.TextStyles?.BodyStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>()?.FontSize?.Value ?? 2800;

        // Respect the master's layout order (that is the order PowerPoint shows them in).
        var ordered = new List<SlideLayoutPart>();
        foreach (var id in master.SlideMaster?.SlideLayoutIdList?.Elements<P.SlideLayoutId>() ?? Enumerable.Empty<P.SlideLayoutId>())
        {
            if (id.RelationshipId?.Value is { } rid && master.GetPartById(rid) is SlideLayoutPart lp)
                ordered.Add(lp);
        }
        foreach (var lp in master.SlideLayoutParts)
            if (!ordered.Contains(lp))
                ordered.Add(lp);

        foreach (var layoutPart in ordered)
        {
            var layout = layoutPart.SlideLayout;
            if (layout is null)
                continue;
            var name = layout.CommonSlideData?.Name?.Value ?? "Layout";
            var type = layout.Type?.InnerText;
            var placeholders = new List<PlaceholderRef>();
            string? cardFill = null;
            foreach (var shape in layout.CommonSlideData?.ShapeTree?.Elements<P.Shape>() ?? Enumerable.Empty<P.Shape>())
            {
                var ph = shape.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape;
                if (ph is null)
                {
                    if (shape.NonVisualShapeProperties?.NonVisualDrawingProperties?.Name?.Value == "Card 1")
                        cardFill = shape.ShapeProperties?.GetFirstChild<A.SolidFill>()?.OuterXml;
                    continue;
                }
                var phType = ph.Type?.InnerText;
                var idx = ph.Index?.Value;
                var masterMatch = masterPlaceholders.FirstOrDefault(m => SameKind(m.Ph!.Type?.InnerText, phType));
                var xfrm = shape.ShapeProperties?.Transform2D ?? masterMatch.Shape?.ShapeProperties?.Transform2D;
                var off = xfrm?.Offset;
                var ext = xfrm?.Extents;
                var isTitle = phType is "title" or "ctrTitle";
                var baseSize = shape.TextBody?.ListStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>()?.FontSize?.Value
                               ?? masterMatch.Shape?.TextBody?.ListStyle?.Level1ParagraphProperties?.GetFirstChild<A.DefaultRunProperties>()?.FontSize?.Value
                               ?? (isTitle ? titleSize : phType == "subTitle" ? Math.Min(bodySize, 2400) : bodySize);
                placeholders.Add(new PlaceholderRef(phType, idx,
                    off?.X?.Value ?? 0, off?.Y?.Value ?? 0,
                    ext?.Cx?.Value ?? (long)(Ox.SlideWidth * 0.85), ext?.Cy?.Value ?? (long)(Ox.SlideHeight * 0.6),
                    baseSize, shape.NonVisualShapeProperties?.NonVisualDrawingProperties?.Name?.Value ?? ""));
            }
            catalog.Layouts.Add(new LayoutRef(layoutPart, name, type, placeholders, cardFill));
        }
        return catalog;
    }

    private static bool SameKind(string? masterType, string? layoutType)
    {
        static string Norm(string? t) => t switch
        {
            "ctrTitle" or "title" => "title",
            null or "obj" or "body" or "subTitle" => "body",
            _ => t
        };
        return Norm(masterType) == Norm(layoutType);
    }

    public LayoutRef? ForSlide(SlideContent slide, DetailLevel detail)
    {
        // Short bullet slides get a highlight panel with the key message, so they never look empty.
        if (slide.Kind == SlideKind.Bullets && detail != DetailLevel.Detailed && !string.IsNullOrWhiteSpace(slide.KeyMessage)
            && Layouts.FirstOrDefault(l => l.Name == "Content with Highlight") is { } highlight)
            return highlight;
        return For(slide.Kind);
    }

    public LayoutRef? For(SlideKind kind) => Match(kind).Layout;

    /// <summary>The layout for a slide type, and how good a fit it is.</summary>
    public (LayoutRef? Layout, LayoutFit Fit) Match(SlideKind kind)
    {
        if (Layouts.Count == 0)
            return (null, LayoutFit.Closest);
        var pref = Preferences[kind];
        if ((ByName(pref.Names) ?? ByType(pref.Types)) is { } dedicated)
            return (dedicated, LayoutFit.Dedicated);
        if ((ByName(pref.StandardNames) ?? ByType(pref.StandardTypes)) is { } standard)
            return (standard, LayoutFit.Standard);

        // Prefer a plain title-and-text layout over one built around a picture.
        var closest = Layouts.FirstOrDefault(l => l.Title is not null && !l.HasPicture && l.ContentPlaceholders.Any(p => p.Type is null or "body" or "obj"))
                      ?? Layouts.FirstOrDefault(l => l.Title is not null && l.ContentPlaceholders.Count > 0)
                      ?? Layouts.FirstOrDefault(l => l.Title is not null)
                      ?? Layouts[0];
        return (closest, LayoutFit.Closest);
    }

    private LayoutRef? ByName(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var match = Layouts.FirstOrDefault(l => string.Equals(l.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }
        return null;
    }

    private LayoutRef? ByType(IEnumerable<string> types)
    {
        foreach (var type in types)
        {
            var match = Layouts.FirstOrDefault(l => l.Type == type && l.Title is not null);
            if (match is not null)
                return match;
        }
        return null;
    }
}

/// <summary>How well a template layout suits a slide type.</summary>
public enum LayoutFit
{
    /// <summary>The template has a layout made for this slide type.</summary>
    Dedicated,

    /// <summary>A standard layout (for example Title and Content) is used and the content is placed as text.</summary>
    Standard,

    /// <summary>No suitable layout, so the closest one with a title and content area is used.</summary>
    Closest
}
