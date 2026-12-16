using System.Text;

namespace ZavaDeckStudio.Core.Deck;

/// <summary>Word and item limits for each on-slide detail level.</summary>
public sealed record DetailSpec(int Bullets, int BulletWords, int ColumnBullets, int CardWords, int SupportBullets, string Description)
{
    public static DetailSpec For(DetailLevel level) => level switch
    {
        DetailLevel.Light => new DetailSpec(3, 7, 2, 10, 2, "sparse slides with very short phrases; the speaker notes carry the detail"),
        DetailLevel.Detailed => new DetailSpec(5, 20, 4, 24, 3, "rich slides where each bullet is a complete, specific thought"),
        _ => new DetailSpec(4, 12, 3, 16, 2, "balanced slides with crisp, specific bullets"),
    };
}

/// <summary>A single on-device inference call.</summary>
public sealed record EngineCall(string Key, string SystemPrompt, string UserPrompt, int MaxTokens, float Temperature, int ExpectedTokens);

/// <summary>Builds the prompts sent to the on-device model. Plain tagged-line formats are far more reliable than JSON for small models.</summary>
public static class PromptBuilder
{
    public const int MaxBriefCharacters = 1500;

    public static string SystemPrompt(DeckRequest request)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are the writing engine inside Zava Deck Studio. You run entirely on this device, with no internet access.");
        sb.AppendLine("You write presentation content in clear British English.");
        sb.AppendLine("Rules:");
        sb.AppendLine("- Follow the reply format exactly. Plain text only: no markdown, no asterisks, no emojis, no extra commentary.");
        sb.AppendLine("- Be specific to the topic and brief. Avoid filler, cliches and buzzwords.");
        sb.AppendLine("- Never invent statistics, customer names, quotes or facts. Use figures only if they appear in the brief; otherwise describe a goal or an illustrative example and say so.");
        if (request.Audience == Audience.External)
        {
            sb.AppendLine("- Audience: customers and partners outside Zava. Focus on their outcomes, use plain language and avoid internal jargon, internal metrics and confidential details.");
            sb.AppendLine("- Calls to action are soft and high-level, for example offering a workshop, a dedicated session or a hands-on experience.");
        }
        else
        {
            sb.AppendLine("- Audience: Zava colleagues. Be direct and practical about priorities, decisions, owners, risks and measures.");
            sb.AppendLine("- Calls to action are concrete next steps, each with an owner or timeframe.");
        }
        return sb.ToString().TrimEnd();
    }

    public static string Brief(DeckRequest request)
    {
        var brief = (request.Brief ?? "").Trim();
        if (brief.Length > MaxBriefCharacters)
            brief = brief[..MaxBriefCharacters] + "...";
        return string.IsNullOrWhiteSpace(brief) ? "(no extra brief: use the topic)" : brief;
    }

    public static EngineCall Outline(DeckRequest request, IReadOnlyList<SlideContent> slides)
    {
        var outline = slides.Where(s => s.NeedsModel).ToList();
        var sections = slides.Any(s => s.Kind == SlideKind.Section);
        var sb = new StringBuilder();
        sb.AppendLine($"Plan a {request.ClampedSlideCount}-slide presentation for a {request.AudienceLabel.ToLowerInvariant()} audience.");
        sb.AppendLine($"TOPIC: {request.Topic.Trim()}");
        sb.AppendLine($"BRIEF: {Brief(request)}");
        sb.AppendLine();
        sb.AppendLine("The deck follows this storyline. Write a title and a one-sentence key message for each numbered slide:");
        for (var i = 0; i < outline.Count; i++)
            sb.AppendLine($"{i + 1}. {outline[i].Role}: {outline[i].Guidance}");
        sb.AppendLine();
        sb.AppendLine("Reply in exactly this format:");
        sb.AppendLine("DECK TITLE: <compelling title, at most 8 words>");
        sb.AppendLine("SUBTITLE: <one line, at most 14 words>");
        if (sections)
        {
            sb.AppendLine("PART 1: <name for the opening part of the talk, at most 4 words>");
            sb.AppendLine("PART 2: <name for the middle part, at most 4 words>");
            sb.AppendLine("PART 3: <name for the final part, at most 4 words>");
        }
        for (var i = 0; i < outline.Count; i++)
            sb.AppendLine($"SLIDE {i + 1}: <title, at most 7 words> | <key message, one sentence>");
        sb.AppendLine("OPENING NOTES: <2 or 3 sentences the presenter says while the title slide is showing>");

        var expected = 70 + outline.Count * 30 + (sections ? 20 : 0);
        return new EngineCall("outline", SystemPrompt(request), sb.ToString().TrimEnd(), expected * 2 + 120, 0.4f, expected);
    }

    public static EngineCall Slide(DeckRequest request, DeckPlan plan, SlideContent slide, int slideNumber)
    {
        var spec = DetailSpec.For(request.Detail);
        var sb = new StringBuilder();
        sb.AppendLine($"You are writing slide {slideNumber} of {plan.Slides.Count} in the presentation \"{plan.Title}\".");
        sb.AppendLine($"TOPIC: {request.Topic.Trim()}");
        sb.AppendLine($"BRIEF: {Brief(request)}");
        sb.AppendLine("STORYLINE:");
        foreach (var s in plan.Slides.Where(s => s.NeedsModel))
            sb.AppendLine($"- {s.Title}{(ReferenceEquals(s, slide) ? "   <- this slide" : "")}");
        sb.AppendLine();
        sb.AppendLine($"THIS SLIDE: {slide.Role}. {slide.Guidance}");
        sb.AppendLine($"WORKING TITLE: {slide.Title}");
        if (!string.IsNullOrWhiteSpace(slide.KeyMessage))
            sb.AppendLine($"KEY MESSAGE: {slide.KeyMessage}");
        sb.AppendLine($"ON-SLIDE DETAIL: {spec.Description}.");
        sb.AppendLine($"SPEAKER NOTES: {NotesGuidance(request)}");
        sb.AppendLine();
        sb.AppendLine("Reply in exactly this format:");
        sb.Append(Format(slide.Kind, spec));
        sb.AppendLine($"NOTES: <{NotesLength(request)}>");

        var expected = ExpectedTokens(slide.Kind, request);
        return new EngineCall($"slide:{slideNumber}:{slide.Kind}", SystemPrompt(request), sb.ToString().TrimEnd(),
            expected * 2 + 160, 0.5f, expected);
    }

    /// <summary>Names exactly what was missing from a reply, so the retry fixes it instead of repeating it.</summary>
    public static string RetryHint(SlideContent attempt, DetailSpec spec) => attempt.Kind switch
    {
        SlideKind.TwoColumn when attempt.RightBullets.Count == 0 && attempt.LeftBullets.Count > 0 =>
            $"Your last reply had no points under RIGHT. Write {spec.ColumnBullets} lines starting with \"- \" under LEFT and {spec.ColumnBullets} lines starting with \"- \" under RIGHT.",
        SlideKind.TwoColumn =>
            $"Write a LEFT heading followed by {spec.ColumnBullets} lines starting with \"- \", then a RIGHT heading followed by {spec.ColumnBullets} lines starting with \"- \".",
        SlideKind.KeyStat => "Include a STAT: line with one short figure and a LABEL: line explaining it.",
        SlideKind.ThreeCards => "Write exactly 3 lines starting with CARD:, each as heading | explanation.",
        SlideKind.Process => "Write exactly 4 lines starting with STEP:, each as heading | explanation.",
        SlideKind.Statement => "Include a STATEMENT: line with one memorable sentence.",
        SlideKind.Closing => "Include a MESSAGE: line and 3 next steps on lines starting with \"- \".",
        _ => $"Write {spec.Bullets} bullet lines, each starting with \"- \"."
    };

    public static string NotesGuidance(DeckRequest request)
    {
        if (request.Notes == NotesStyle.FullScript)
            return "a natural spoken script of 5 to 7 sentences that adds context not shown on the slide and ends with a transition to the next slide";
        return request.Detail == DetailLevel.Light
            ? "4 or 5 short sentences of talking points that carry the detail the slide leaves out"
            : "3 or 4 short sentences of talking points that add context not shown on the slide";
    }

    private static string NotesLength(DeckRequest request) => request.Notes == NotesStyle.FullScript
        ? "5 to 7 spoken sentences, about 100 words, ending with a transition to the next slide"
        : request.Detail == DetailLevel.Light
            ? "4 or 5 sentences, about 70 words, carrying the detail the slide leaves out"
            : "3 or 4 sentences, about 60 words, adding context the slide does not show";

    /// <summary>Notes shorter than this get a follow-up, notes-only call.</summary>
    public static int NotesMinimumWords(DeckRequest request) => request.Notes == NotesStyle.FullScript ? 55 : 28;

    /// <summary>A follow-up call that writes fuller speaker notes for a slide whose reply had short or missing notes.</summary>
    public static EngineCall Notes(DeckRequest request, DeckPlan plan, SlideContent slide, int slideNumber)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Write the speaker notes for slide {slideNumber} of {plan.Slides.Count} in the presentation \"{plan.Title}\".");
        sb.AppendLine($"TOPIC: {request.Topic.Trim()}");
        sb.AppendLine($"BRIEF: {Brief(request)}");
        sb.AppendLine("THE SLIDE SAYS:");
        foreach (var line in SlideText(slide))
            sb.AppendLine(line);
        sb.AppendLine();
        sb.AppendLine($"SPEAKER NOTES: {NotesGuidance(request)}. Write what the presenter says out loud, using \"we\" for Zava. Do not read the slide word for word.");
        sb.AppendLine();
        sb.AppendLine("Reply in exactly this format:");
        sb.AppendLine($"NOTES: <{NotesLength(request)}>");
        var expected = request.Notes == NotesStyle.FullScript ? 150 : 100;
        return new EngineCall($"notes:{slideNumber}:{slide.Kind}", SystemPrompt(request), sb.ToString().TrimEnd(), expected * 2 + 80, 0.5f, expected);
    }

    private static IEnumerable<string> SlideText(SlideContent s)
    {
        yield return $"Title: {s.Title}";
        if (!string.IsNullOrWhiteSpace(s.KeyMessage))
            yield return $"Key message: {s.KeyMessage}";
        if (!string.IsNullOrWhiteSpace(s.Stat))
            yield return $"Key figure: {s.Stat} {s.StatLabel}".TrimEnd();
        if (!string.IsNullOrWhiteSpace(s.Statement))
            yield return $"Statement: {s.Statement}";
        if (!string.IsNullOrWhiteSpace(s.Message))
            yield return $"Message: {s.Message}";
        if (!string.IsNullOrWhiteSpace(s.LeftHeading))
            yield return $"{s.LeftHeading}: {string.Join("; ", s.LeftBullets)}";
        if (!string.IsNullOrWhiteSpace(s.RightHeading))
            yield return $"{s.RightHeading}: {string.Join("; ", s.RightBullets)}";
        foreach (var c in s.Cards)
            yield return $"- {c.Heading}: {c.Text}";
        foreach (var b in s.Bullets)
            yield return $"- {b}";
    }

    private static string Format(SlideKind kind, DetailSpec spec)
    {
        var sb = new StringBuilder();
        switch (kind)
        {
            case SlideKind.TwoColumn:
                sb.AppendLine("TITLE: <at most 7 words>");
                sb.AppendLine("LEFT: <left column heading, at most 4 words>");
                for (var i = 0; i < spec.ColumnBullets; i++)
                    sb.AppendLine($"- <point, at most {spec.BulletWords} words>");
                sb.AppendLine("RIGHT: <right column heading, at most 4 words>");
                for (var i = 0; i < spec.ColumnBullets; i++)
                    sb.AppendLine($"- <point, at most {spec.BulletWords} words>");
                break;
            case SlideKind.KeyStat:
                sb.AppendLine("TITLE: <at most 7 words>");
                sb.AppendLine("STAT: <one short figure such as 3x, 40% or 24/7, taken from the brief or clearly a goal>");
                sb.AppendLine("LABEL: <what the figure means, at most 10 words>");
                for (var i = 0; i < spec.SupportBullets; i++)
                    sb.AppendLine($"- <supporting point, at most {spec.BulletWords} words>");
                break;
            case SlideKind.ThreeCards:
                sb.AppendLine("TITLE: <at most 7 words>");
                for (var i = 0; i < 3; i++)
                    sb.AppendLine($"CARD: <heading, at most 4 words> | <explanation, at most {spec.CardWords} words>");
                break;
            case SlideKind.Process:
                sb.AppendLine("TITLE: <at most 7 words>");
                for (var i = 0; i < 4; i++)
                    sb.AppendLine($"STEP: <heading, at most 4 words> | <explanation, at most {spec.CardWords} words>");
                break;
            case SlideKind.Statement:
                sb.AppendLine("TITLE: <short label, at most 5 words>");
                sb.AppendLine("STATEMENT: <one memorable sentence, at most 20 words>");
                break;
            case SlideKind.Closing:
                sb.AppendLine("TITLE: <at most 6 words>");
                sb.AppendLine("MESSAGE: <one sentence that sums up the talk>");
                for (var i = 0; i < 3; i++)
                    sb.AppendLine($"- <next step, at most {Math.Min(spec.BulletWords, 14)} words>");
                break;
            default:
                sb.AppendLine("TITLE: <at most 7 words>");
                for (var i = 0; i < spec.Bullets; i++)
                    sb.AppendLine($"- <bullet, at most {spec.BulletWords} words>");
                break;
        }
        return sb.ToString();
    }

    public static int ExpectedTokens(SlideKind kind, DeckRequest request)
    {
        var spec = DetailSpec.For(request.Detail);
        var notes = request.Notes == NotesStyle.FullScript ? 150 : request.Detail == DetailLevel.Light ? 105 : 85;
        var body = kind switch
        {
            SlideKind.TwoColumn => 20 + spec.ColumnBullets * 2 * (spec.BulletWords + 4),
            SlideKind.KeyStat => 30 + spec.SupportBullets * (spec.BulletWords + 4),
            SlideKind.ThreeCards => 20 + 3 * (spec.CardWords + 10),
            SlideKind.Process => 20 + 4 * (spec.CardWords + 10),
            SlideKind.Statement => 45,
            SlideKind.Closing => 40 + 3 * 16,
            _ => 15 + spec.Bullets * (spec.BulletWords + 4),
        };
        return (int)((body + notes) * 1.25);
    }
}
