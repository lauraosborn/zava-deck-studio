using System.Text.RegularExpressions;

namespace ZavaDeckStudio.Core.Deck;

public sealed class OutlineResult
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string OpeningNotes { get; set; } = "";
    public Dictionary<int, string> Parts { get; } = new();
    public Dictionary<int, (string Title, string KeyMessage)> Slides { get; } = new();
}

/// <summary>
/// Tolerant parser for the tagged-line replies of small local models. It accepts markdown noise,
/// different separators, numbering and missing pieces, and never throws.
/// </summary>
public static partial class ResponseParser
{
    [GeneratedRegex(@"^\s*(?:[-*•>]\s*|\d{1,2}[.)]\s+)?(?:\*\*|__)?\s*(?<key>DECK\s+TITLE|PRESENTATION\s+TITLE|SUBTITLE|PART\s*(?<pn>\d+)|SLIDE\s*(?<sn>\d+)|OPENING\s+NOTES|SPEAKER\s+NOTES|NOTES|TITLE|LEFT(?:\s+(?:HEADING|COLUMN))?|RIGHT(?:\s+(?:HEADING|COLUMN))?|STAT\s+LABEL|STAT|FIGURE|LABEL|CARD\s*\d*|STEP\s*\d*|STATEMENT|QUOTE|ATTRIBUTION|MESSAGE)\s*(?:\*\*|__)?\s*(?:[:：]|\s[-–—]\s)\s*(?:\*\*|__)?(?<value>.*)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex KeyLineRegex();

    [GeneratedRegex(@"^\s*(?:[-*•–—▪●]|\d{1,2}[.)])\s+(?<text>.+)$")]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"^\s*(?<n>\d{1,2})[.):]\s+(?<text>.+)$")]
    private static partial Regex NumberedRegex();

    [GeneratedRegex(@"[-+]?[£$€]?\d[\d.,]*\s*(?:%|x|×|k|m|bn|hrs?|h|min|s|/7|/365|\+)?", RegexOptions.IgnoreCase)]
    private static partial Regex FigureRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();

    private sealed record Line(string? Key, int Number, string Value, bool IsBullet);

    private static readonly string[] WeakEndings =
        { "and", "or", "to", "the", "with", "of", "for", "a", "an", "in", "on", "by", "that", "our", "your", "is", "are", "from", "into", "as", "at" };

    public static OutlineResult ParseOutline(string reply)
    {
        var result = new OutlineResult();
        string? notesKey = null;
        var notes = new List<string>();

        foreach (var line in Lines(reply))
        {
            if (line.Key is null)
            {
                var numbered = NumberedRegex().Match(line.Value);
                if (numbered.Success && line.Value.Contains('|') && notesKey is null)
                {
                    AddOutlineSlide(result, int.Parse(numbered.Groups["n"].Value), numbered.Groups["text"].Value);
                    continue;
                }
                if (notesKey is not null && !string.IsNullOrWhiteSpace(line.Value))
                    notes.Add(Clean(line.Value));
                continue;
            }

            notesKey = null;
            switch (line.Key)
            {
                case "DECKTITLE":
                case "PRESENTATIONTITLE":
                    result.Title = LimitWords(Clean(line.Value), 12);
                    break;
                case "TITLE" when string.IsNullOrEmpty(result.Title):
                    result.Title = LimitWords(Clean(line.Value), 12);
                    break;
                case "SUBTITLE":
                    result.Subtitle = LimitWords(Clean(line.Value), 20);
                    break;
                case "PART":
                    result.Parts[line.Number] = LimitWords(Clean(line.Value), 6);
                    break;
                case "SLIDE":
                    AddOutlineSlide(result, line.Number, line.Value);
                    break;
                case "OPENINGNOTES":
                case "NOTES":
                case "SPEAKERNOTES":
                    notesKey = line.Key;
                    if (!string.IsNullOrWhiteSpace(line.Value))
                        notes.Add(Clean(line.Value));
                    break;
            }
        }

        result.OpeningNotes = LimitWords(string.Join(" ", notes), 120);
        return result;
    }

    private static void AddOutlineSlide(OutlineResult result, int number, string raw)
    {
        var (title, message) = SplitPair(raw);
        title = LimitWords(StripTrailingStop(Clean(title)), 10);
        if (title.Length > 0 && !result.Slides.ContainsKey(number))
            result.Slides[number] = (title, Clean(message));
    }

    /// <summary>Parses a slide reply into <paramref name="slide"/>. Returns true when the reply was usable.</summary>
    public static bool ParseSlide(string reply, SlideContent slide, DetailSpec spec)
    {
        var bullets = new List<string>();
        var left = new List<string>();
        var right = new List<string>();
        var cards = new List<CardItem>();
        var notes = new List<string>();
        string? column = null;
        var inNotes = false;
        string? title = null, leftHeading = null, rightHeading = null, stat = null, label = null,
            statement = null, attribution = null, message = null;

        foreach (var line in Lines(reply))
        {
            if (line.Key is null)
            {
                if (inNotes)
                {
                    if (!string.IsNullOrWhiteSpace(line.Value))
                        notes.Add(Clean(line.Value));
                    continue;
                }
                if (!line.IsBullet)
                {
                    // A bare line straight after STATEMENT or MESSAGE often continues it.
                    if (statement is not null && slide.Kind == SlideKind.Statement && bullets.Count == 0)
                        statement = $"{statement} {Clean(line.Value)}".Trim();
                    continue;
                }

                var text = Clean(line.Value);
                if (text.Length == 0 || IsEcho(text))
                    continue;
                if (slide.Kind is SlideKind.ThreeCards or SlideKind.Process && text.Contains('|'))
                {
                    var (h, t) = SplitPair(text);
                    cards.Add(new CardItem(h, t));
                    continue;
                }
                switch (column)
                {
                    case "LEFT": left.Add(text); break;
                    case "RIGHT": right.Add(text); break;
                    default: bullets.Add(text); break;
                }
                continue;
            }

            inNotes = false;
            var value = Clean(line.Value);
            if (IsEcho(value))
                value = "";
            switch (line.Key)
            {
                case "TITLE":
                case "DECKTITLE":
                case "PRESENTATIONTITLE":
                    title ??= value;
                    break;
                case "LEFT":
                case "LEFTHEADING":
                case "LEFTCOLUMN":
                    column = "LEFT";
                    leftHeading = value;
                    break;
                case "RIGHT":
                case "RIGHTHEADING":
                case "RIGHTCOLUMN":
                    column = "RIGHT";
                    rightHeading = value;
                    break;
                case "STAT":
                case "FIGURE":
                    stat = value;
                    break;
                case "STATLABEL":
                case "LABEL":
                    label = value;
                    break;
                case "CARD":
                case "STEP":
                    if (value.Length > 0)
                    {
                        var (h, t) = SplitPair(value);
                        cards.Add(new CardItem(h, t));
                    }
                    break;
                case "STATEMENT":
                case "QUOTE":
                    statement = value;
                    break;
                case "ATTRIBUTION":
                    attribution = value;
                    break;
                case "MESSAGE":
                    message = value;
                    break;
                case "NOTES":
                case "SPEAKERNOTES":
                case "OPENINGNOTES":
                    inNotes = true;
                    if (value.Length > 0)
                        notes.Add(value);
                    break;
            }
        }

        if (!string.IsNullOrWhiteSpace(title))
            slide.Title = LimitWords(StripTrailingStop(title), 10);
        slide.Notes = LimitWords(string.Join(" ", notes.Where(n => n.Length > 0)), slide.Kind == SlideKind.Title ? 120 : 190);

        var bulletLimit = (int)Math.Ceiling(spec.BulletWords * 1.5) + 2;
        switch (slide.Kind)
        {
            case SlideKind.TwoColumn:
                slide.LeftHeading = LimitWords(StripTrailingStop(leftHeading ?? ""), 6);
                slide.RightHeading = LimitWords(StripTrailingStop(rightHeading ?? ""), 6);
                slide.LeftBullets = TidyBullets(left.Count > 0 ? left : bullets.Take(bullets.Count / 2), spec.ColumnBullets + 1, bulletLimit);
                slide.RightBullets = TidyBullets(right.Count > 0 ? right : bullets.Skip(bullets.Count / 2), spec.ColumnBullets + 1, bulletLimit);
                return slide.LeftBullets.Count > 0 && slide.RightBullets.Count > 0;

            case SlideKind.KeyStat:
                slide.Stat = TidyStat(stat ?? "");
                slide.StatLabel = LimitWords(StripTrailingStop(label ?? ""), 14);
                slide.Bullets = TidyBullets(bullets, spec.SupportBullets + 1, bulletLimit);
                return slide.Stat.Length > 0;

            case SlideKind.ThreeCards:
            case SlideKind.Process:
                var wanted = slide.Kind == SlideKind.Process ? 4 : 3;
                if (cards.Count < wanted)
                    cards.AddRange(bullets.Select(b => SplitPair(b)).Select(p => new CardItem(p.Item1, p.Item2)));
                slide.Cards = cards
                    .Where(c => !string.IsNullOrWhiteSpace(c.Heading))
                    .Take(wanted)
                    .Select(c => new CardItem(
                        LimitWords(StripTrailingStop(c.Heading), 6),
                        LimitWords(EnsureStop(c.Text), (int)Math.Ceiling(spec.CardWords * 1.5) + 2)))
                    .ToList();
                return slide.Cards.Count >= wanted - 1;

            case SlideKind.Statement:
                slide.Statement = LimitWords(statement ?? bullets.FirstOrDefault() ?? "", 34);
                slide.Attribution = LimitWords(attribution ?? "", 10);
                return slide.Statement.Length > 0;

            case SlideKind.Closing:
                slide.Message = LimitWords(EnsureStop(message ?? ""), 30);
                slide.Bullets = TidyBullets(bullets, 4, Math.Max(bulletLimit, 18));
                // Next steps are the point of a closing slide, so a reply without them is retried.
                return slide.Bullets.Count > 0;

            default:
                slide.Bullets = TidyBullets(bullets, spec.Bullets + 1, bulletLimit);
                return slide.Bullets.Count > 0;
        }
    }

    /// <summary>Best-effort title from a partial reply, for the live preview while tokens stream in.</summary>
    public static string PeekValue(string partial, string key)
    {
        foreach (var line in Lines(partial))
        {
            if (line.Key == key.Replace(" ", "").ToUpperInvariant())
                return Clean(line.Value);
        }
        return "";
    }

    /// <summary>Parses a notes-only reply. Text after NOTES: wins; with no NOTES: key, the whole reply is used.</summary>
    public static string ParseNotes(string reply)
    {
        var before = new List<string>();
        var after = new List<string>();
        var inNotes = false;
        var sawKey = false;
        foreach (var line in Lines(reply))
        {
            if (line.Key is "NOTES" or "SPEAKERNOTES" or "OPENINGNOTES")
            {
                inNotes = sawKey = true;
                var first = Clean(line.Value);
                if (first.Length > 0)
                    after.Add(first);
                continue;
            }
            if (line.Key is not null)
            {
                inNotes = false;
                continue;
            }
            var value = Clean(line.Value);
            if (value.Length == 0 || IsEcho(value))
                continue;
            (inNotes ? after : sawKey ? new List<string>() : before).Add(value);
        }
        return LimitWords(string.Join(" ", sawKey ? after : before), 190);
    }

    private static IEnumerable<Line> Lines(string reply)
    {
        if (string.IsNullOrEmpty(reply))
            yield break;
        foreach (var raw in reply.Replace("\r", "").Split('\n'))
        {
            var text = raw.Trim().Trim('`');
            if (text.Length == 0 || text.StartsWith("```", StringComparison.Ordinal))
                continue;
            text = text.TrimStart('#').Trim();
            var key = KeyLineRegex().Match(text);
            if (key.Success)
            {
                var name = SpaceRegex().Replace(key.Groups["key"].Value, "").ToUpperInvariant();
                var number = 0;
                if (key.Groups["pn"].Success) { number = int.Parse(key.Groups["pn"].Value); name = "PART"; }
                else if (key.Groups["sn"].Success) { number = int.Parse(key.Groups["sn"].Value); name = "SLIDE"; }
                else if (name.StartsWith("CARD", StringComparison.Ordinal)) name = "CARD";
                else if (name.StartsWith("STEP", StringComparison.Ordinal)) name = "STEP";
                yield return new Line(name, number, key.Groups["value"].Value, false);
                continue;
            }
            var bullet = BulletRegex().Match(text);
            if (bullet.Success)
                yield return new Line(null, 0, bullet.Groups["text"].Value, true);
            else
                yield return new Line(null, 0, text, false);
        }
    }

    public static string Clean(string text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var t = text.Replace("**", "").Replace("__", "").Replace("`", "");
        t = SpaceRegex().Replace(t, " ").Trim();
        t = t.Trim('"', '\'', '“', '”', '‘', '’', '*').Trim();
        return t;
    }

    private static bool IsEcho(string text) =>
        text.StartsWith('<') && text.EndsWith('>') ||
        text.Contains("at most", StringComparison.OrdinalIgnoreCase) && text.Contains('<');

    private static (string, string) SplitPair(string raw)
    {
        var text = Clean(raw);
        foreach (var separator in new[] { "|", " – ", " — ", " - ", ": " })
        {
            var at = text.IndexOf(separator, StringComparison.Ordinal);
            if (at > 0)
                return (Clean(text[..at]), Clean(text[(at + separator.Length)..]));
        }
        return (text, "");
    }

    private static List<string> TidyBullets(IEnumerable<string> bullets, int max, int maxWords) =>
        bullets
            .Select(Clean)
            .Where(b => b.Length > 1 && !IsEcho(b))
            .Select(b => LimitWords(b, maxWords))
            .Select(b => CountWords(b) <= 14 ? StripTrailingStop(b) : EnsureStop(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();

    private static string TidyStat(string stat)
    {
        stat = StripTrailingStop(Clean(stat));
        if (stat.Length <= 10)
            return stat;
        var figure = FigureRegex().Match(stat);
        if (figure.Success && figure.Value.Trim().Length >= 1)
            return figure.Value.Trim();
        return LimitWords(stat, 3);
    }

    public static int CountWords(string text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    public static string LimitWords(string text, int maxWords)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= maxWords)
            return text.Trim();
        var kept = words.Take(maxWords).ToList();
        while (kept.Count > 3 && WeakEndings.Contains(kept[^1].Trim(',', ';', ':').ToLowerInvariant()))
            kept.RemoveAt(kept.Count - 1);
        var result = string.Join(' ', kept).TrimEnd(',', ';', ':', '-', '–');
        // Close a cut-off sentence cleanly.
        return text.TrimEnd().EndsWith('.') && !result.EndsWith('.') ? result + "." : result;
    }

    public static string StripTrailingStop(string text)
    {
        text = text.Trim();
        while (text.EndsWith('.') && !text.EndsWith("...", StringComparison.Ordinal))
            text = text[..^1].TrimEnd();
        return text;
    }

    public static string EnsureStop(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?'))
            return text;
        return text + ".";
    }
}
