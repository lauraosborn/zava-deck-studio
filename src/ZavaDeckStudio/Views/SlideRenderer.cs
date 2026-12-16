using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using ZavaDeckStudio.Core.Deck;
using ZavaDeckStudio.Core.Pptx;
using Windows.UI;

namespace ZavaDeckStudio.Views;

/// <summary>
/// Draws a 1280 x 720 approximation of a slide in the template's colours and fonts. It is used for the live
/// preview while the model writes, and as an instant filmstrip before PowerPoint renders the real thumbnails.
/// </summary>
public static class SlideRenderer
{
    public const double W = 1280;
    public const double H = 720;

    public static FrameworkElement Render(SlideContent slide, TemplateInfo template)
    {
        var style = template.PreviewFor(slide.Kind);
        var r = new Ctx(style, template);
        var canvas = new Canvas { Width = W, Height = H };
        canvas.Children.Add(Background(style));

        switch (slide.Kind)
        {
            case SlideKind.Title:
                r.Logo(canvas, 86, 84);
                r.Text(canvas, Upper(slide.Eyebrow), 86, 228, 1000, 18, r.Accent, FontWeights.SemiBold, spacing: 160);
                r.Text(canvas, Or(slide.Title, "Writing the deck title..."), 86, 256, 1000, 62, r.Title, FontWeights.Bold, r.Major, maxLines: 2);
                r.Text(canvas, slide.Subtitle, 86, 432, 980, 26, r.Body, maxLines: 2);
                r.Text(canvas, slide.Message, 86, 630, 900, 16, r.Muted);
                break;

            case SlideKind.Agenda:
                r.TitleBar(canvas, Or(slide.Title, "Agenda"));
                for (var i = 0; i < Math.Min(6, slide.Bullets.Count); i++)
                {
                    var y = 180 + i * 74;
                    r.Text(canvas, $"{i + 1:00}", 70, y, 80, 28, r.Accent, FontWeights.SemiBold, r.Major);
                    r.Text(canvas, slide.Bullets[i], 150, y + 2, 1000, 26, r.Body, maxLines: 1);
                    canvas.Children.Add(Line(70, y + 58, 1140, r.Muted, 0.25));
                }
                break;

            case SlideKind.Section:
                r.Text(canvas, Upper(slide.Eyebrow), 86, 190, 600, 18, r.Accent, FontWeights.SemiBold, spacing: 160);
                r.Text(canvas, slide.Subtitle, 80, 210, 600, 130, r.Accent, FontWeights.Bold, r.Major);
                r.Text(canvas, Or(slide.Title, "Section"), 86, 380, 1100, 56, r.Title, FontWeights.Bold, r.Major, maxLines: 2);
                r.Text(canvas, slide.Message, 86, 520, 1100, 20, r.Muted, maxLines: 2);
                break;

            case SlideKind.TwoColumn:
                r.TitleBar(canvas, Or(slide.Title, slide.Role));
                r.Panel(canvas, 70, 172, 555, 488, false);
                r.Panel(canvas, 655, 172, 555, 488, true);
                r.Text(canvas, slide.LeftHeading, 100, 200, 495, 26, r.Title, FontWeights.SemiBold, r.Major, maxLines: 1);
                r.Text(canvas, slide.RightHeading, 685, 200, 495, 26, r.Accent, FontWeights.SemiBold, r.Major, maxLines: 1);
                r.Bullets(canvas, slide.LeftBullets, 100, 258, 495, 21, 4);
                r.Bullets(canvas, slide.RightBullets, 685, 258, 495, 21, 4);
                break;

            case SlideKind.KeyStat:
                r.TitleBar(canvas, Or(slide.Title, slide.Role));
                r.Text(canvas, Or(slide.Stat, "..."), 64, 170, 600, 150, r.Accent, FontWeights.Bold, r.Major, maxLines: 1);
                r.Text(canvas, slide.StatLabel, 70, 380, 560, 26, r.Body, maxLines: 3);
                r.Panel(canvas, 680, 172, 530, 488, false);
                r.Bullets(canvas, slide.Bullets, 710, 210, 470, 22, 4);
                break;

            case SlideKind.ThreeCards:
                r.TitleBar(canvas, Or(slide.Title, slide.Role));
                for (var i = 0; i < 3; i++)
                {
                    var x = 70 + i * 390;
                    r.Panel(canvas, x, 180, 370, 470, false);
                    canvas.Children.Add(Box(x, 180, 370, 7, r.AccentN(i)));
                    var card = slide.Cards.ElementAtOrDefault(i);
                    r.Text(canvas, card?.Heading ?? "", x + 28, 218, 314, 26, r.Title, FontWeights.SemiBold, r.Major, maxLines: 2);
                    r.Text(canvas, card?.Text ?? "", x + 28, 300, 314, 19, r.Body, maxLines: 9);
                }
                break;

            case SlideKind.Process:
                r.TitleBar(canvas, Or(slide.Title, slide.Role));
                canvas.Children.Add(Line(110, 236, 1060, r.Accent, 0.5));
                for (var i = 0; i < 4; i++)
                {
                    var x = 70 + i * 292;
                    var dot = new Ellipse { Width = 64, Height = 64, Fill = new SolidColorBrush(r.AccentN(i)) };
                    Canvas.SetLeft(dot, x + 8);
                    Canvas.SetTop(dot, 204);
                    canvas.Children.Add(dot);
                    r.Text(canvas, (i + 1).ToString(), x + 8, 212, 64, 30, Colors.White, FontWeights.Bold, r.Major, center: true);
                    var step = slide.Cards.ElementAtOrDefault(i);
                    r.Text(canvas, step?.Heading ?? "", x, 300, 262, 24, r.Title, FontWeights.SemiBold, r.Major, maxLines: 2);
                    r.Text(canvas, step?.Text ?? "", x, 370, 262, 18, r.Body, maxLines: 8);
                }
                break;

            case SlideKind.Statement:
                r.Text(canvas, Upper(slide.Title), 120, 150, 1000, 18, r.Accent, FontWeights.SemiBold, spacing: 160);
                r.Text(canvas, Or(slide.Statement, "..."), 120, 200, 1040, 46, r.Title, FontWeights.Normal, r.Major, maxLines: 5, italic: true);
                r.Text(canvas, slide.Attribution, 120, 560, 1000, 20, r.Muted);
                break;

            case SlideKind.Closing:
                r.Logo(canvas, 86, 84);
                r.Text(canvas, Or(slide.Title, slide.Role), 86, 180, 1100, 56, r.Title, FontWeights.Bold, r.Major, maxLines: 2);
                r.Text(canvas, slide.Message, 86, 300, 1000, 26, r.Body, maxLines: 2);
                r.Bullets(canvas, slide.Bullets, 86, 410, 1000, 23, 3, "→");
                break;

            case SlideKind.LocalAiSummary:
                r.TitleBar(canvas, Or(slide.Title, "How this deck was built with Local AI"));
                for (var i = 0; i < Math.Min(4, slide.Metrics.Count); i++)
                {
                    var x = 70 + i * 290;
                    r.Panel(canvas, x, 172, 270, 150, false);
                    r.Text(canvas, slide.Metrics[i].Heading, x + 22, 188, 230, 38, r.AccentN(i), FontWeights.Bold, r.Major, maxLines: 1);
                    r.Text(canvas, slide.Metrics[i].Text, x + 22, 250, 230, 16, r.Body, maxLines: 2);
                }
                r.Bullets(canvas, slide.Bullets, 70, 360, 1140, 19, 5);
                break;

            default:
                r.TitleBar(canvas, Or(slide.Title, slide.Role));
                r.Bullets(canvas, slide.Bullets, 70, 180, 1140, 25, 6);
                break;
        }

        if (slide.IsReplay)
            canvas.Children.Add(Badge("REPLAY", Color.FromArgb(255, 0xF2, 0xB8, 0x4B), W - 170, 24));
        return canvas;
    }

    /// <summary>A slide preview scaled to fit any box.</summary>
    public static FrameworkElement Scaled(SlideContent slide, TemplateInfo template) =>
        new Viewbox { Stretch = Stretch.Uniform, Child = Render(slide, template) };

    private static UIElement Background(PreviewStyle style)
    {
        Brush fill = style.Background2 is { } second
            ? new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Hex(style.Background), Offset = 0 },
                    new GradientStop { Color = Hex(second), Offset = 1 }
                }
            }
            : new SolidColorBrush(Hex(style.Background));
        return new Rectangle { Width = W, Height = H, Fill = fill };
    }

    private static Rectangle Box(double x, double y, double w, double h, Color color)
    {
        var rect = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(color) };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    private static Rectangle Line(double x, double y, double w, Color color, double opacity)
    {
        var line = Box(x, y, w, 2, color);
        line.Opacity = opacity;
        return line;
    }

    private static Border Badge(string text, Color color, double x, double y)
    {
        var badge = new Border
        {
            Background = new SolidColorBrush(color),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 6, 16, 6),
            Child = new TextBlock { Text = text, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromArgb(255, 20, 16, 8)) }
        };
        Canvas.SetLeft(badge, x);
        Canvas.SetTop(badge, y);
        return badge;
    }

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static string Upper(string? value) => (value ?? "").ToUpperInvariant();

    public static Color Hex(string? hex)
    {
        try
        {
            hex = (hex ?? "000000").Trim().TrimStart('#');
            if (hex.Length == 6)
                hex = "FF" + hex;
            var v = Convert.ToUInt32(hex, 16);
            return Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        catch
        {
            return Colors.Gray;
        }
    }

    private sealed class Ctx
    {
        private readonly TemplateInfo _template;

        public Ctx(PreviewStyle style, TemplateInfo template)
        {
            _template = template;
            Title = Hex(style.Title);
            Body = Hex(style.Body);
            Muted = Hex(style.Muted);
            Accent = Hex(style.Accent);
            Card = Hex(style.Card);
            Major = new FontFamily(template.MajorFont);
            Minor = new FontFamily(template.MinorFont);
            var bg = Hex(style.Background);
            DarkBackground = bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114 < 128;
        }

        public Color Title { get; }
        public Color Body { get; }
        public Color Muted { get; }
        public Color Accent { get; }
        public Color Card { get; }
        public FontFamily Major { get; }
        public FontFamily Minor { get; }
        public bool DarkBackground { get; }

        public Color AccentN(int i) => Hex(_template.Accent(i % 6 + 1));

        public void Text(Canvas canvas, string? text, double x, double y, double width, double size, Color color,
            Windows.UI.Text.FontWeight? weight = null, FontFamily? font = null, int maxLines = 0, double spacing = 0,
            bool italic = false, bool center = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            var block = new TextBlock
            {
                Text = text,
                Width = width,
                FontSize = size,
                FontFamily = font ?? Minor,
                FontWeight = weight ?? FontWeights.Normal,
                FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                Foreground = new SolidColorBrush(color),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                CharacterSpacing = (int)spacing,
                LineHeight = size * 1.22,
                TextAlignment = center ? TextAlignment.Center : TextAlignment.Left
            };
            if (maxLines > 0)
                block.MaxLines = maxLines;
            Canvas.SetLeft(block, x);
            Canvas.SetTop(block, y);
            canvas.Children.Add(block);
        }

        public void TitleBar(Canvas canvas, string title)
        {
            Text(canvas, title, 70, 52, 1140, 40, Title, FontWeights.SemiBold, Major, maxLines: 2);
            canvas.Children.Add(Box(70, 140, 64, 5, Accent));
        }

        public void Panel(Canvas canvas, double x, double y, double w, double h, bool highlight)
        {
            var panel = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Card) { Opacity = DarkBackground ? 1 : 0.9 },
                BorderBrush = new SolidColorBrush(highlight ? Accent : Color.FromArgb(40, Muted.R, Muted.G, Muted.B)),
                BorderThickness = new Thickness(highlight ? 3 : 1)
            };
            Canvas.SetLeft(panel, x);
            Canvas.SetTop(panel, y);
            canvas.Children.Add(panel);
        }

        public void Bullets(Canvas canvas, IReadOnlyList<string> bullets, double x, double y, double width, double size, int max, string marker = "")
        {
            var top = y;
            foreach (var bullet in bullets.Take(max))
            {
                var dot = marker.Length > 0 ? null : new Ellipse { Width = size * 0.36, Height = size * 0.36, Fill = new SolidColorBrush(Accent) };
                if (dot is not null)
                {
                    Canvas.SetLeft(dot, x);
                    Canvas.SetTop(dot, top + size * 0.48);
                    canvas.Children.Add(dot);
                }
                else
                {
                    Text(canvas, marker, x, top, 40, size, Accent, FontWeights.SemiBold);
                }
                var lines = Math.Max(1, (int)Math.Ceiling(bullet.Length * size * 0.5 / (width - 34)));
                lines = Math.Min(lines, 3);
                Text(canvas, bullet, x + size * 1.2, top, width - size * 1.2, size, Body, maxLines: 3);
                top += lines * size * 1.22 + size * 0.85;
            }
        }

        public void Logo(Canvas canvas, double x, double y)
        {
            var mark = new Border
            {
                Width = 36,
                Height = 36,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Accent),
                Child = new TextBlock
                {
                    Text = "Z",
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(DarkBackground ? Color.FromArgb(255, 11, 15, 20) : Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Canvas.SetLeft(mark, x);
            Canvas.SetTop(mark, y);
            canvas.Children.Add(mark);
            Text(canvas, "ZAVA", x + 48, y + 4, 200, 20, Title, FontWeights.SemiBold, spacing: 300);
        }
    }
}
