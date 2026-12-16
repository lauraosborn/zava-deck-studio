using System.Text.RegularExpressions;

namespace ZavaDeckStudio.Core.Deck;

/// <summary>
/// Composes slide text without the model, from the outline and the presenter's own brief. Used only when
/// a reply cannot be parsed after a retry, so a demo never ends with an empty slide. Such slides are flagged.
/// </summary>
public static partial class Fallback
{
    [GeneratedRegex(@"(?<=[.!?;])\s+|\n+")]
    private static partial Regex SentenceSplit();

    public static void Fill(SlideContent slide, DeckRequest request, int seed)
    {
        slide.IsFallback = true;
        var spec = DetailSpec.For(request.Detail);
        var facts = BriefPhrases(request, spec.BulletWords).ToList();
        string Fact(int i) => facts.Count == 0 ? slide.KeyMessage : facts[(seed + i) % facts.Count];

        if (string.IsNullOrWhiteSpace(slide.Title))
            slide.Title = slide.Role;

        switch (slide.Kind)
        {
            case SlideKind.TwoColumn:
                // Keep whichever column the model did write; only compose the missing one.
                slide.LeftHeading = Or(slide.LeftHeading, "Today");
                slide.RightHeading = Or(slide.RightHeading, "A better way");
                if (slide.LeftBullets.Count == 0)
                    slide.LeftBullets = Enumerable.Range(0, spec.ColumnBullets).Select(i => Fact(i)).Distinct().ToList();
                if (slide.RightBullets.Count == 0)
                    slide.RightBullets = Enumerable.Range(spec.ColumnBullets, spec.ColumnBullets).Select(i => Fact(i)).Distinct().ToList();
                break;
            case SlideKind.KeyStat:
                slide.Stat = Or(slide.Stat, "1");
                slide.StatLabel = Or(slide.StatLabel, ResponseParser.LimitWords(slide.KeyMessage, 10));
                if (slide.Bullets.Count == 0)
                    slide.Bullets = Enumerable.Range(0, spec.SupportBullets).Select(i => Fact(i)).Distinct().ToList();
                break;
            case SlideKind.ThreeCards:
            case SlideKind.Process:
                var wanted = slide.Kind == SlideKind.Process ? 4 : 3;
                var headings = slide.Kind == SlideKind.Process
                    ? new[] { "Discover", "Design", "Deliver", "Scale" }
                    : new[] { "People", "Process", "Technology" };
                while (slide.Cards.Count < wanted)
                {
                    var i = slide.Cards.Count;
                    slide.Cards.Add(new CardItem(headings[i], ResponseParser.EnsureStop(Fact(i))));
                }
                break;
            case SlideKind.Statement:
                slide.Statement = Or(slide.Statement, slide.KeyMessage);
                break;
            case SlideKind.Closing:
                slide.Message = Or(slide.Message, slide.KeyMessage);
                if (slide.Bullets.Count == 0)
                    slide.Bullets = request.Audience == Audience.External
                        ? new List<string> { "Explore the ideas together in a short workshop", "Arrange a dedicated session with your team", "Try it hands-on with Zava" }
                        : new List<string> { "Agree owners for each workstream", "Confirm timeline and milestones", "Review progress at the next team meeting" };
                break;
            default:
                if (slide.Bullets.Count == 0)
                    slide.Bullets = Enumerable.Range(0, spec.Bullets).Select(i => Fact(i)).Distinct().ToList();
                break;
        }

        if (string.IsNullOrWhiteSpace(slide.Notes))
            slide.Notes = string.IsNullOrWhiteSpace(slide.KeyMessage)
                ? $"Talk through {slide.Title.ToLowerInvariant()} and connect it to the audience's priorities."
                : $"{ResponseParser.EnsureStop(slide.KeyMessage)} Connect this point to the audience's priorities before moving on.";
    }

    private static string Or(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static IEnumerable<string> BriefPhrases(DeckRequest request, int maxWords)
    {
        var source = $"{request.Brief} {request.Topic}";
        foreach (var part in SentenceSplit().Split(source))
        {
            var text = ResponseParser.Clean(part).Trim(',', '.', ';');
            if (ResponseParser.CountWords(text) < 3)
                continue;
            yield return ResponseParser.LimitWords(text, maxWords + 2);
        }
    }
}
